# Bughunt 7.3 regression: hot paths (iceman-03)

Base: `365d4bb`. Scope: only hot-path files named in task. Read audit.md + INDEX.md; 7.7 deferred items (static map cache from camera, InNebula cache, radar index/GUI batching, TickContacts/RebuildCache/AdoptExisting index, SettingsGui JSON cache, BoostGui params, RunPass scratch) treated as deferred/out of scope.

## Findings

[minor] [src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:42,189-197,480-520] — `Reset()` clears scan/mode/key caches but never drains `_invalidations` (`ConcurrentQueue<Ship>`). -> Scenario: damage hook enqueues ship refs (189) then runtime is reset before next `Update()` drains (343); stale `Ship` refs are retained until a later drain, then removed as harmless no-ops against already-cleared caches (extra queue walk / GC retention across reset). -> Minimal fix: drain/clear queue in `Reset()` (e.g. `while (_invalidations.TryDequeue(out _)) { }`) and optionally in config-apply reset path. -> Risk: low. -> Check: code.

[quickwin] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2638-2642] — `CollectBytesRecords()` allocates `new HashSet<long>()` every call, then passes it to `BuildPendingKeySet()` which clears/fills it; meanwhile `_pendingKeyScratch` already exists and is reused by `CommandPinnedShips()` (849-850, 2707-2713). -> Scenario: 1 small HashSet allocation per `PruneStateBytes()` pass (1s cadence, 826-829) after the 7.1-7.3 long-key migration. -> Minimal fix: reuse a scratch HashSet field (same `_pendingKeyScratch` is safe because `PruneStateBytes()` runs after `CommandPinnedShips()` in `RunPass()`, or use a dedicated scratch). -> Risk: low (clear-before-fill). -> Check: code.

## Checked, no confirmed regression (code)

- [WarMapGui.cs:105-111,793-808,816-849,2567-2635] hover throttle uses `Environment.TickCount64` long ms (100ms, 10 Hz) with immediate recompute on camera change and hover clear when not over map; `FindPlayerShip()` has 150ms positive/negative cache (`_playerShipScanned`) and validates cached ship (`IsDisposed`/`ExistsInSim`). No long-ms/camera/negative-cache regression found.
- [MapHitTest.cs:112-295] `Hit()` builds one `Dictionary<long, HexSectorState>` per call via `SectorKey((q<<32)|uint r)`; lookups replace prior O(points/tunnels x sectors) scan. Index keying/correctness looks consistent; per-call allocation is the intended post-fix tradeoff (camera-static cache deferred 7.7).
- [RadarScanBudget.cs:18-116] `PriorityTtlSeconds=2f`, `FallbackTtlSeconds=5f`; immediate scan when no cache/invalidated/part-changed/priority+TTL elapsed; round-robin fallback selection. Matches audit.
- [RadarRuntime.cs:42,185-208,336-343,820-875,1219-1232] invalidation uses `ConcurrentQueue` enqueue (static hook) + main-thread `DrainInvalidations()` at `Update()` start before scans; `InvalidateScanCore` only touches dictionaries on main thread and does no `_shipKeyCache` growth. No thread-safety/drain-order bug found.
- [RadarShipScanner.cs:21-75] `ConditionalWeakTable<PartRules,ControlRoomFlag>` caches control-room test; `ID.ToString()` only on cache miss. No per-part ToString hot-loop regression found.
- [StrategyRuntime.cs:81-85,568-591,2245-2254,2707-2736] `MaterializedUnitKey` cached in binding; `_materializedKeys` reused/cleared; `LogTick` early-exits when `LastEventId <= _lastLoggedEventId` then logs only newer IDs. No event-id regression found.
- [RealBattleTracker.cs:67-92] `_materializedScratch`/`_pendingScratch` cleared and refilled on `Sync()` entry; no state leak observed on normal path (next call clears). `CloseForWipedUnits` new HashSets remain deferred per audit.
- [StrategyRuntime.cs:849-903,2640-2676,2709-2736] long-key pending parsing (`F`/`C` + int) used in CommandPinnedShips/CollectBytesRecords; NotifyAiCombatForPendingPairs still uses `TryParsePairKey` string parse (not in migration claim, minor inconsistency only). No key-collision bug found.

## Not checked / hypothesis

- No runtime/profiling run in this audit (read-only). No hypothesis of gameplay-visible breakage beyond the two minor items above.
- `RunPass` scratch (`records`/`pinned`/`busyKeys`/`CollectPendingKeys` old parse at 716) is listed deferred in audit/7.7; not reported as regression.
- Self-check: not run (nested reviewer not required; no ambiguous code-level contradiction found).

Counts: blocker 0, major 0, minor 1, quickwin 1, nit 0.
