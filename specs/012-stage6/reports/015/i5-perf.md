# 015 i5 perf (read-only)

Scope: `git diff` working tree vs `HEAD 1a3651c` (unstaged). Focus: RadarSystem.Step, RadarRuntime scan/caches, WarMapGui cache/throttle, StrategyRuntime Update/frame sync, CommandPinnedShips/boost calls, AsteroidFieldLod.

## Findings

- **medium** `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:231-234` — `Update()` calls `SyncLivePositions()` and bumps `_liveRevision++` every frame, even when no ship moved / no tick ran. This marks strategy as mutated at frame rate and can defeat revision-based consumers/caches; also does per-ship `StrategyAdapter.SyncOwner` work every frame. Fix: bump revision only when a position/summary/membership actually changed (or only on tick/pass mutations); skip SyncOwner when pos/owner unchanged.
- **medium** `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:293-338` — candidate gathering does `IsBlockedByShip(sim, ...)` per rock spec inside lead radius; `IsBlockedByShip` scans all `sim.Ships` (`:447-477`). Per 0.25s tick this is O(candidate_rocks * total_ships) and grows with field size/ship count. Fix: build one non-asteroid ship list per tick (or spatial bucket), early-reject by distance to anchors/field before ship scan.
- **medium** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1577-1605,1703+` — static/dynamic cache keys include camera center/zoom (`CacheKey`/`DynamicGeometryKey`), so pan/zoom invalidates and rebuilds caches every frame. Rebuild allocates many `new List<Quad>()`/label lists (`RebuildStaticCache`/`RebuildDynamicCache`). Fix: quantize camera key (screen-cell rounding) or keep reusable buffers/lists; separate view transform from baked geometry where possible.
- **low** `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:718-721` — `CommandPinnedShips()` allocates `new HashSet<string>(strategy.PendingPairs)` and `new Dictionary<long, string>()` on every pass (0.25s). Fix: keep cached collections as fields and `Clear()` per pass.
- **low** `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:216-223` — `InvalidateScan(Ship)` is a static weak-hook (damage path) mutating `_scanCache` (`Dictionary`) with no synchronization. If BoostPatches damage hook can run off the sim/main thread, this is a lock-free race with radar Step reads/writes. Fix: confirm call thread; if non-main, marshal to main-thread queue or guard with a lock.
- **low** `src/GlobalWar.Core/Radar/RadarSystem.cs:410-427` — record->ship migration falls back to linear entity scan by `RecordKey` when a lost record contact is detected (O(contacts*entities) in that case). Rare, but easy to cap. Fix: build temporary RecordKey->entity index only when migration candidates exist.

## Notes
- RadarSystem.Step reuses buffers/grid/dicts (`_lit/_migrations/_candidates/_entityByKey/_nebula`) — no obvious per-step heap growth in the changed path.
- RadarRuntime reuses entity/scan caches and round-robin scan budget; FarRecords reuse objects by key.
- Not verified by build/run (read-only audit).
