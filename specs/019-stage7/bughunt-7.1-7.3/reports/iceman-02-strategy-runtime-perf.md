# Bughunt 019 7.1-7.3: strategy runtime / world spawn perf (iceman-02)

Scope: `StrategyRuntime.cs`, `StrategyAdapter.cs`, `MPStrategyInputV1.cs`, `WorldSpawner.cs`, `GlobalWarModeManager.cs`, `GlobalWarState.cs`, `GlobalWarSimModeManager.cs`, Core `StrategySim.cs`, `StrategyInitializer.cs`, `RealBattleTracker.cs`, `AutoBattle.cs`, `StrategyMaterializationPlanner.cs`, `StrategyRuntimeRules.cs`. Also checked `docs/Tech_Perf.md`, `docs/Tech_Sim.md`, `D:\Temp\gw73_smoke_final4.txt`. No code changed. Not duplicated with `specs/019-stage7/bughunt-7.1-7.2/audit.md` or `specs/019-stage7/reports/INDEX.md` (those cover combat/sun/blueprint/asteroid-field, not strategy runtime scans).

## Findings

- [major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2210] — Per-frame alloc + O(bindings) string build in `SyncRegistry` when pending pairs/active battles exist. Every frame it builds `new List<string>()` and allocates `RealBattleTracker.UnitKey()` per binding (`:2234-2238`), then `RealBattleTracker.Sync` copies into `new HashSet<string>(materializedUnitKeys)` and copies `state.PendingPairs` into another HashSet (`src/GlobalWar.Core/Strategy/RealBattleTracker.cs:79-81`). → GC churn every frame during war/pending battles (scales with materialized ships, budget up to 200). → Minimal fix: reuse scratch key set/list; rebuild only when `_liveRevision`/pending set changes; prefer long unit keys over strings. → Risk: medium (real-battle resolution correctness). → Verification: code read + `RealBattleTracker.Sync` signature; perf evidence indirect only (smoke shows normal fps, no battle-stress log) = partial/hypothesis on visible FPS impact.

- [major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:878] — `CommandPinnedShips` + `IsUnitInPending` is O(pinned units * pending pairs) with string allocs every 0.25s pass. It builds `new HashSet<string>(strategy.PendingPairs)` (`:826`) but `IsUnitInPending` linearly iterates the set and does `Substring` twice per pair (`:2675-2693`), called per pinned fleet/convoy (`:878`, `:925`) and also from prune (`:2615`, `:2623`). → CPU/GC spikes during large wars with many pinned units and pending pairs. → Minimal fix: use `CollectPendingKeys()` long-key set (already exists) / prebuilt unit-key set; drop substring scan. → Risk: low. → Verification: code read.

- [minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2629] — `NotifyAiCombatForPendingPairs` scans fleets/convoys linearly per pending side each pass. For each pair side `NotifyAiCombatForUnit` loops all fleets or convoys to find ships (`:2652-2661`), called every 0.25s pass (`:802`). → O(pendingPairs * (fleets+convoys)) per pass. → Minimal fix: index units by (kind,id) once per pass or reuse `FindRecordShips` map. → Risk: low. → Verification: code read.

- [minor] [src/GlobalWar.Core/Strategy/StrategySim.cs:610] — `TickContacts` allocates per sim tick (`List<UnitRef>`, two `HashSet<int>`, resolved list) and rebuilds pending list via LINQ `pending.OrderBy(...).ToList()` (`:826`); `RemoveAll` lambda captures sets (`:645`). → GC churn per tick; multiplied by catchup (up to 60 ticks/frame, `StrategyRuntime.cs:294-301`). → Minimal fix: reuse scratch collections in `StrategyTickContext` (grid/bucket scratch already reused per `:652` comment); replace OrderBy with sort into reusable list. → Risk: low/medium (deterministic order must stay identical). → Verification: code read.

- [minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:348] — `RebuildCache` does synchronous full-state JSON serialize on main thread (`GlobalWarStateCodec.Serialize(state)` at `:358`, called from startup/load paths `:206/:221`). → Load/start hitch. Evidence: `D:\Temp\gw73_smoke_final4.txt` shows `STRAT cache bytes=1738513 ms=67.87` and `1738517 ms=17.25` on startup (`19:20:56.218`, `19:21:03.218`). Save path is already async (`PrepareSaveAsync` uses `Task.Run`, `:415`). → Minimal fix: async/deferred rebuild after load (keep last valid cache until ready). → Risk: medium (cache freshness / save-abort contract). → Verification: code + log.

- [quickwin] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2605] — `PruneStateBytes` rebuilds pending `HashSet<string>` and uses linear `IsUnitInPending` substring scan for every fleet/convoy once per sim second (`:2607-2624`). → Avoidable alloc/scan on large worlds. → Minimal fix: use long-key pending set. → Risk: low. → Verification: code read.

- [minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1951] — `AdoptExisting` copies all sim ships to `List` and does linear `FindShipRecord`/`TryFindOwnerKey` per tagged ship (`:2001`, `:2062`) on load/adopt. → O(tagged * records) startup/load cost. → Minimal fix: build shipRecordId->record index once before loop. → Risk: low. → Verification: code read.

## Checked / no finding

- `ValidateState` is not per-frame: only in migration/load/serialize checks (`GlobalWarState.cs:99/898/987`). `GetIntegrityHash` is cached by key (`GlobalWarModeManager.cs:467+`).
- Save serialization is off main thread (`PrepareSaveAsync` -> `Task.Run`, `StrategyRuntime.cs:415`); demat/materialize are budgeted jobs (`8ms`/`6ms`, `Tech_Perf.md`).
- `SyncLivePositions` is per-frame but only O(materialized bindings) with dictionary lookups (`StrategyRuntime.cs:1630`); no obvious allocation hotspot seen.
- `WorldSpawner.Spawn` is one-time world creation with rollback; not a runtime per-frame cost (`WorldSpawner.cs:65+`).

## Self-check

- Nested reviewer (`subagent reviewer`, model `opencode-go/iceman-contributor-free`, same model, session `ses_d37bc5052ffeljXPwmY9ZDmwWg`) подтвердил пункты 1-8 по исходнику/логу. Расхождение: номер строки HashSet в `CommandPinnedShips` исправлен на `:826` (было `:1008`).
- Hypotheses: FPS impact magnitude on brother's PC is not measured by a dedicated strategy-stress profile here; smoke logs show no combat-stress run.
