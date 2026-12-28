# 016 iceman-11: save v4 / migration / validation / real battle contract

Scope (read-only): `GlobalWarState.cs`, `GlobalWarModeManager.cs`, `StrategyRuntime.cs`, `StrategyAdapter.cs`, `RealBattleTracker.cs`, `StrategyLifecycleRules.cs`, `StrategyRuntimeRules.cs`, `StrategyHash.cs`, `StrategySim.cs` (Resolve/Notify/PairKey/Pending), `StrategyMaterializationPlanner.cs`, `StrategyRecords.cs`, `GlobalWarStateTests.cs`, `Iteration015Tests.cs`, `StrategyLifecycleTests.cs`, `WarTests.cs`, `SimHarness/Program.cs`, docs `Tech_Sim.md` §5/8/12-16, `Tech_War.md` §8/15, `Tech_Mode.md` §11-12. Build/tests not run.

## Findings

- minor | `src/GlobalWar.Core/Strategy/RealBattleTracker.cs:196-204`
  - Scenario: one materialized unit is in 2+ active pending pairs and is wiped in the same frame. `CloseForWipedUnits` sorts battles by pair key, resolves the first, adds unit to `resolvedWiped`, then for the next battle removes it from `_battles` but `continue`s without resolution and without touching `state.PendingPairs`.
  - Risk: surviving side of the second pair loses `ResolveRealBattle` effects (cooldown, `RealBattleResolved` event, territory/war update). Pair is orphaned in tracker/state until `NotifyShipsLost` empties the wiped unit (`StrategySim.cs:1326-1346`) which is the normal runtime order (`StrategyRuntime.cs:2592-2594`), so persistent invalid state is unlikely; accounting is lost.
  - Fix sketch: when skipping a duplicate wiped unit, still emit a no-winner cleanup (or explicitly remove only the pair from state via a dedicated path) and decide policy for the surviving side; add test "one wiped unit, two pending pairs".
  - Risk of fix: can double-count losses/winner if not keyed by unit; needs deterministic rule.

- minor | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2629-2643`
  - Scenario: `ApplyRealBattleResolutions` ignores `ResolveRealBattle(...) == false`. If resolve rejects (hostility/args/state changed between tracker decision and apply), tracker has already dropped the battle (`Sync`/`CloseForWipedUnits`) but state keeps pending pair with no cooldown/event/territory update.
  - Risk: stuck pending pair can be reopened by `Sync` while both sides remain materialized/hostile; silent lost resolution.
  - Fix sketch: log once with pair/reason and remove/mark pair as failed-safe; or assert invariant in debug. Keep before `NotifyShipsLost`.
  - Risk of fix: deleting pair may hide real logic bug; logging-only is safer.

- quickwin | `tests/GlobalWar.Tests/GlobalWarStateTests.cs:500-628`
  - Scenario: covered cases include v3 pending-pair prune (`schemaVersion 3`, unknown units pruned) and v3->v4 backfill. Missing explicit named cases from 015 checklist: v4 unknown pending pair rejected-not-pruned, explicit JSON null summary/blueprint/collection rejected, `MaxStateBytesVersion` reject on decode path contract.
  - Risk: regression guard gap only (runtime code appears to enforce: deserialize prunes only when `version < 4`, `ValidateStrategy` rejects unknown pending units / null summary/blueprint / bad StateBytesVersion).
  - Fix sketch: add 3-4 deserialize/validate tests; no prod behavior change.
  - Risk of fix: low.

- nit | `tests/GlobalWar.SimHarness/Program.cs:504-523`
  - Scenario: stage7-loop calls `ResolveRealBattle` on wipe then notifies loss even if resolve returns false, but still clears `engagedLoserKey` only on success. Harness-only.
  - Risk: false-negative/loop confusion in `--stage7-loop` on unexpected resolve failure.
  - Fix sketch: on resolve false, log and break/mark invariant.
  - Risk of fix: none for game.

## Verified (source)

- v4 migration/validation: `Deserialize` pre-checks seed/radius, migrates 1->2->3->4, then required fields + prune unknown pending pairs only for original `version < 4`, then `ValidateState` (`GlobalWarState.cs:899-964`). `MigrateV3ToV4` removes null props, backfills stage 6 via `NormalizeStage6`, reserializes canonical strategy (`GlobalWarState.cs:659-693`).
- Pending-pair validation is strict: format/order/dup/existing F/C units only; StateBytes base64/version rules; `StateBytesVersion>Max` rejected (`GlobalWarState.cs:281-316,382-391`).
- Real-battle contract: `ResolveRealBattle` validates units/hostility/winner/tick/losses, removes pair, sets cooldown, emits `RealBattleResolved`, applies territory/war/retreat; does not delete ships (`StrategySim.cs:1150-1227`). Runtime resolves before `NotifyShipsLost` in `SyncRegistry` (`StrategyRuntime.cs:2588-2594`). `TryParsePairKey/PairKeyFor` canonical F/C only (`StrategySim.cs:1081-1147`).
- Hash/roundtrip: canonical JSON options and FNV-1a stable hash (`StrategyHash.cs:10-45`); `CloneForSave` deep-copies strategy incl. pending pairs/tuning/war/events (`StrategyRecords.cs:205-452`).
- Stage7-loop: deterministic synthetic pinned A/B contact, planner contour, tracker sync, wipe resolve before notify, hash roundtrip check every 60 ticks (`Program.cs:70-547`).

Self-check: not run (no nested read-only reviewer spawned); findings cross-checked by source reads only.