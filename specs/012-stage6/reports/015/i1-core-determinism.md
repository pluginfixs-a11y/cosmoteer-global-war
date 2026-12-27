# Iteration 015 - i1 core determinism (Strategy/AI/War/World)

Scope: `git diff HEAD 1a3651c` (core Strategy/AI/War/World) + untracked `RealBattleTracker.cs`, `StrategyRuntimeRules.cs`, `Iteration015Tests.cs`. Read-only; no code edits.

## Findings

- **[major] `src/GlobalWar.Core/Strategy/RealBattleTracker.cs:81-112`** - `Sync` closes a battle when a side is missing from `materializedUnitKeys` and resolves it as `separated` with `wipedA:false, wipedB:false` before losses are recorded. Runtime calls `Sync` before `RecordLoss`/`CloseForWipedUnits` (`src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2267-2308`) and builds `materializedKeys` excluding dead ships, so a fully wiped side is absent. Result: wipe can be misclassified as clean separation (line 107 drops when no recorded losses and no strength damage) => no `RealBattleResolved`, pending pair cleanup only as side effect of ship removal; or if not dropped, winner/reason/loss counters are wrong (`lostA/lostB` still 0 at Sync time). Fix: do not close-on-missing-materialized for wipe candidates; let `CloseForWipedUnits` own wipe closure (or move wipe closure before Sync and pass wipe info), and only use Sync's "side not materialized" path for true dematerialization (unit still exists with ships in strategy).

- **[minor] `tests/GlobalWar.Tests/Iteration015Tests.cs:251-295` (coverage gap)** - tests cover Sync+CloseForWipedUnits as separate calls but not the runtime ordering (`Sync` with wiped side missing from materialized, then wipe close). Add a test that reproduces: active battle, all ships of one side dead (side absent from materializedKeys), Sync called before RecordLoss/CloseForWipedUnits -> currently drops/steals resolution.

## Checked (no issue found)

- Determinism: `StationUnderThreat` now order-independent (explicit-attack priority, then lowest fleet id) (`StrategicAI.cs:171-201`); station/fleet/convoy ticks sort by id; pending pairs rebuilt sorted; `RealBattleTracker` sorts close keys; HashSet iteration only feeds sorted/intersected sets.
- `NotifyShipsLost` batch preserves sequential semantics (input-order losses, per-loss events, first-indexed ship wins) (`StrategySim.cs:1260-1345`).
- `MoveTowardPinned` leaves position unchanged and gates on arrival threshold; pinned retreat/logistics behavior matches new tests.
- `CloneForSave` deep-copies mutable collections/SortedDictionaries; `StateBytes` is immutable string reference (safe). Minor edge: if `Factions.Reputation` were null it would NRE, but current state constructors always initialize it.
- War/World diff: pinned-loser convoy reset, radar-source precompute, non-coalition sector control share - consistent with added tests.

Evidence: code read of diff + full new Core files; no build/tests run (read-only hunt).
