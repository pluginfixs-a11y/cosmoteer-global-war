# 015 i2 save/codec bug hunt (iceman)

Scope: `GlobalWarState.cs`, `GlobalWarModeManager.cs`, `GlobalWarStateTests.cs`, `Iteration015Tests.cs` (save tests) at `HEAD 1a3651c` (working tree). Read-only.

## Checks
- v3/v4 compat: v3->v4 step registered (`GlobalWarStateMigrations.Steps[3]`), `MigrateV3ToV4` removes null props + `NormalizeStage6` + reserialize; deserialize migrates `<4` to current. v3 pending-pair prune covered by tests; v4 unknown pending pair rejected. OK.
- Pre-migration validation false rejects: seed/radius presence+radius range checked before migration (`Deserialize` 918-932) with `TryGetULong/TryGetFloat` (accepts JSON integer/double). Existing legacy-radius acceptance (`1_000_000f`) and invalid-legacy rejection tests pass by contract. No false-reject path found.
- Prune gate: `PruneUnknownPendingPairs` runs only when `state.Strategy != null && version < 4` (original version). v4+ corrupt unknown pair falls through to `ValidateStrategy` -> rejected. OK.
- Migration exception wrapping: `GlobalWarStateMigrator.Migrate` wraps every step exception as `InvalidDataException` with `"version->version+1"` context (`GlobalWarState.cs:634-643`); v2->v3/v3->v4 also wrap world/strategy parse errors. OK.
- Explicit null handling: v3 migration `RemoveNullProperties` deep-drops nulls before STJ deserialize; v4 explicit-null summary rejected by validation (`Iteration015Tests.Deserialize_ExplicitNullSummary_Rejected`). OK.
- CloneForSave fidelity: copies all `StrategyState`/fleet/convoy/station/sector/event/ship/tuning/war/news/faction fields (spot-checked against record properties; `CloneForSave_EqualHash_AndIsolated` asserts hash equality + isolation). OK.
- Async save/WriteTo: `PrepareStrategySaveCache` invalidates hash cache and calls `PrepareSaveAsync` (main thread: flush jobs, boost snapshots, refresh live summaries, clone, start `Task.Run` serialize). `WriteTo` takes background-thread path only via `EnsureSaveJson()` which awaits task, stores cached json, rethrows on failure; no-task fallback returns last cached json. OK.

## Findings

- **[major] `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:452-468` — integrity-hash cache key omits `Difficulty`.** `GetIntegrityHash` reuses cached value when key matches, but key contains seed/playMode/radius/worldSpawned/worldStaticHash/strategy tick+lastEventId+`_strategy.LiveRevision` and omits `State.Difficulty`, while `GlobalWarStateCodec.IntegrityHash` mixes difficulty (`GlobalWarState.cs:973`). A difficulty mutation (or any state where difficulty differs but key fields match) returns a stale integrity hash. Risk: MP/desync integrity check can miss a difficulty mismatch. Fix: include `(int)State.Difficulty` in the cache key (and consider including schema version only if it can vary, currently constant).

- **[minor] `src/CosmoteerGlobalWar/GlobalWarState.cs:418-446` — prune comment/code mismatch for malformed legacy pairs.** Comment states "only unknown units are pruned", but `PruneUnknownPendingPairs` removes any pair whose side fails `ValidPendingUnit` (format-invalid side also returns false), so a pre-v4 malformed side like `F1:XYZ` would be silently pruned, not rejected. v4 still rejects via `ValidateStrategy`. Risk: masks corruption in old saves; behavior is more permissive than documented/tested. Fix: either narrow prune to "known-format but unknown-id" only, or update comment/tests to state "invalid/unknown unit refs pruned for pre-v4".

## Notes / not-a-bug
- `EnsureSaveJson()` no-task fallback returns previous `_cachedStateJson` (stale if `PrepareSaveAsync` never ran) — same contract as before; save path is guarded by `PrepareStrategySaveCache` throwing on prep failure.
- `GetIntegrityHash` still computes `WorldGenerator.StaticHash` on every call to build key (optimization targets StrategyHash only) — cost/behavior tradeoff, not correctness.
