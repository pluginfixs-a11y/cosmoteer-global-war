severity | path:line | issue | fix
---|---|---|---
major | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:268-309,474-480,562-598,829-838 | Fleet/convoy Position is not synced from live materialized ships (only set on dematerialize from first encoded ship). Planner/prune/retention distances use stale record/unit Position while ships drift. | Before RunPass/Prune, or on a timer, set unit+ship record Position from lead live ship (or mean) when materialized; on dematerialize use live positions.
major | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:397-491,520-606 | Partial materialize/dematerialize on registry desync: existing-in-map ships are skipped (no IsPinned/StateBytes/Position normalization) and missing-from-map ships are skipped on demat, so a record can become half-live/half-snapshot. | Preflight: compute expected/live counts per record; if mismatch, repair deterministically (adopt/clear stale map entries) or abort whole-record op; never mutate subset.
minor | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:223-227,326-333 | `decode returned null` is transient (not in permanent list) -> infinite retry every 5s + log spam for corrupt StateBytes. | Treat `decode returned null` as permanent (or cap retries then mark permanent) and keep record on summary/blueprint fallback path explicit.
minor | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:520-548 | Encode error during dematerialize logs once and returns, but no cooldown/failure record; pass retries every 0.25s. | Record transient demat failure with backoff (or separate failedDemat map) to avoid hot-loop/log pressure.
minor | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:326-333,393-396 | `record missing` is treated transient and retried forever if ever planned (should not happen, but leaves stale failed key). | Mark `record missing` permanent or drop failed key when record absent.
minor | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:608-682 | AdoptExisting sets IsPinned but leaves StateBytes/StateBytesVersion and record Position stale for adopted live ships; save keeps duplicated ship bytes and prune uses stale distance. | On adopt: `record.StateBytes=null; record.StateBytesVersion=0; record.Position=ship.WorldCenter;` (and CaptureSummary optional).
minor | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:641-659 | A tagged ship whose record is already adopted (`_shipsByRecordId.ContainsKey`) falls into stale-cleanup and is disposed as duplicate. | Distinguish "already adopted by same live ship" vs real duplicate; never delete a live ship that is the registered instance.
info | src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:185-204,124-141 | 009 major "RebuildCache throw breaks save" is partially fixed: PrepareStrategySaveCache catches and keeps previous snapshot (throws only if no previous cache). Bind/OnGameStarting still propagate RebuildCache throw. | Keep catch; consider non-fatal handling on load/init paths with explicit error state.
not verified | RadarGui/RadarRuntime (out of scope) | Deferred 007c item "remap selection to neighbor ship by RecordKey" is not in stage5 runtime files; not audited here. | Audit in 007d radar/runtime pass.

## Недоделанные механики
- MP strategy sync is contract-only (`StrategyNetwork.cs:40-52` logs `STRAT mp contract only`; runtime disabled in MP). No snapshot/delta apply path.
- Materialization is one record per pass and whole-record only; no partial/progressive fleet materialization (noted by owner, plan keeps whole-record).
- No runtime tests for real save/load materialized ships, adopt/stale, demat encode failure, or partial-registry desync (audit noted absence).

## Quick wins
- `StrategyRuntime.cs:223-227`: add `decode returned null` to permanent-fail condition (1 line).
- `StrategyRuntime.cs:326-333`: treat `record missing` as permanent or `continue`+remove key (1-3 lines).
- `StrategyRuntime.cs:649-653`: on adopt also clear `record.StateBytes/Version` and sync `record.Position` (3 lines).
- `StrategyRuntime.cs:641-659`: skip cleanup when map already contains that shipRecordId and points to an existing ship (2-4 lines).

Checked OK/no bug seen: rewind resets _tickAccumulator (150-155), pause uses LogicalTime, MP guarded (135-138,95-104), SyncRegistry sorts dead ids (706), empty records rejected (397-400)/dropped by StrategySim, planner radii 30k/35k budget 200 (constants) not tied to 300k/600k world presets, PruneStateBytes O(records*ships). Not verified: real in-game save/load with materialized ships, demat encode failure path, 300k/600k runtime perf.
