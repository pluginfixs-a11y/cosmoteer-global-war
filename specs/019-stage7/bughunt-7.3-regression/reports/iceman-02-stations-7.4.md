# Bughunt 7.4 stations/LOD (iceman-02)

Scope: `StationLod.cs` (Core+mod), `StrategyAdapter.cs` station methods, `StrategyRuntime.cs` station integration, `RadarRuntime.cs` IsStationShip, `StrategyRecords.cs`/`StrategySim.cs` station paths, `StationLodTests.cs`. Read `specs/019-stage7/7.4-stations/audit.md` and `specs/019-stage7/bughunt-7.1-7.3/audit.md` first.
Already fixed/deferred (not reported): 7.4 audit round 1/2 fixes (sync snapshot removal, async load/FlushJobs/DrainAbandoned, owner resync, HP NaN, junk tag strip, over-budget adopt, planner validation) and deferred minors (adopt order beyond budget, `HasStationTag` ToString alloc, `Ship.Load` thread-pool risk). 7.1-7.3 fixes/deferred per its audit.

## Findings

[major] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:251-270] — station destruction mark is after irreversible unbind/tag-strip and failure is swallowed → if `MarkStationDestroyedByShip` throws (territory/event invariant), record stays `DestroyedAtTick==0` with live health while wreck is untagged/unbound; planner can materialize a duplicate station next to wreck and destruction event/stats are lost (save/load or live destruction). → Minimal fix: mark destroyed before strip/unbind, or on catch force `record.Health=0f; if (record.DestroyedAtTick<=0) record.DestroyedAtTick=Math.Max(1,strategy.Tick);` and log; keep event path best-effort. → Risk: low, but changes destruction ordering/idempotent fallback semantics. → Check: code inspection (hypothesis: throw path not reproduced).

[major] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:290-295] — same pattern for zero-health live ship → `Unbind(..., removeShip:true, ...)` then `MarkStationDestroyedByShip` with no catch; exception goes to outer catch (298-300), leaving ship removed but record not marked destroyed (zombie/respawn duplicate). → Minimal fix: wrap mark in try/catch with same forced-destroy fallback as above. → Risk: low. → Check: code inspection (hypothesis).

[minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:236-241] — external `Health<=0 && DestroyedAtTick==0` despawns ship but does not mark record destroyed → record becomes zombie (not materialized, not destroy-evented); planner skips by Health<=0 but state stays inconsistent and can interact badly with future code. → Minimal fix: when `DestroyedAtTick==0` call `MarkStationDestroyedByShip` (or force DestroyedAtTick) before/around unbind. → Risk: low. → Check: code inspection.

[minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:139-150] — junk-wreck adopt path swallows mark-destroy failure then strips station tag anyway → same duplicate-respawn window as first finding on load (`record` alive, tag removed, wreck remains). → Minimal fix: same forced-destroy fallback on catch before/after strip. → Risk: low. → Check: code inspection (hypothesis).

[minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:278-289] — NaN `record.Health` cannot self-heal: `ApplyStationHealth` coerces NaN to full ship health (Adapter.cs:120) but comparisons `record.Health - binding.LastHealth` / `shipHealth - record.Health` are false when NaN, so record stays NaN and may serialize badly. → Minimal fix: treat non-finite record health as `1f` (or 0f by policy) before sync. → Risk: very low, corrupted-save edge. → Check: code inspection (hypothesis).

## Checked, no confirmed bug

- Two-phase async spawn/FlushJobs/DrainAbandoned/abandon disposal: one job at a time, timeout moves to abandoned list, completed abandoned loads disposed on main thread (`StationLod.cs:393-459,556-564`).
- SyncLive snapshot iteration prevents binding-dict mutation crash (`StationLod.cs:229-233`); owner resync and NaN HP guards present (`272-289`, `Adapter.cs:106-112,144-167`).
- Planner 30/35km/budget/eviction/busy/dead validation covered by tests (`Core/StationLod.cs`, `StationLodTests.cs`).
- Save/load: `IsMaterialized` `[JsonIgnore]` and not cloned; Reset/Bind clears bindings and resets flag (`StrategyRecords.cs:118-120,295-309`, `StationLod.cs:65-84`, `StrategyRuntime.cs:139-141`).
- Radar duplicate: ship entities skip `IsStationShip` (`RadarRuntime.cs:825-827,1234`); static station sources are separate.
- Abstract siege suppression and destroy idempotency: `TickStationSieges` skips `IsMaterialized` (`StrategySim.cs:902-905`), `MarkStationDestroyedByShip` idempotent (`1061-1071`).
- Station tag parsing strict (`StationTagRules.TryParse` digits-only, positive). No confirmed duplicate-adopt/stale-binding issue beyond known deferred adopt-order minor.

Self-check: not run (no nested reviewer spawned); findings are direct code reads above.
