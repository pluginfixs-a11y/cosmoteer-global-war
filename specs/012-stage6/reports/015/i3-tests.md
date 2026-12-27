# Iteration 015 — tests / SimHarness bug hunt (iceman)

Scope: `git diff` (working tree vs HEAD 1a3651c) for `tests/GlobalWar.Tests/*.cs`, `tests/GlobalWar.SimHarness/Program.cs`.

## Findings

- **Major** `tests/GlobalWar.SimHarness/Program.cs:488-491` — stage7 reports fake materialization metrics. `Materializations` is hardcoded to `2` (setup pins) and `Dematerializations` is never set (defaults 0). Console/JSON claim these as loop results, so readiness output can assert "materializations/dematerializations happened" without observing them. Fix: count real pin/unpin transitions during the loop, or drop/rename the fields to reflect setup.

- **Major** `tests/GlobalWar.SimHarness/Program.cs:72`, `329-367` — stage7 `perfSmoke` is derived from `recordsLimit > 0` but stage7 does no perf sampling and no record trimming (`RunStage7Once` has no timing). JSON/console emit `perfSmoke=1`/flagged run with zero perf evidence. Risk: perf gate can be marked satisfied by a non-perf run. Fix: separate `--perf-smoke` flag (or actually measure ticks in stage7) and only report perfSmoke when measured.

- **Minor** `tests/GlobalWar.SimHarness/Program.cs:338-345` — stage7 determinism check compares only `Hash/RealBattles/Ticks/!second.Invariants`. It ignores `second.Negative`, `second.Nan`, `second.Outside`, `PendingAtEnd`, `PendingEvents`. A second-run numeric/outside corruption (or pending divergence) can pass as `ok`. Fix: apply the same failure predicate to both runs and compare key counters.

- **Minor** `tests/GlobalWar.SimHarness/Program.cs:477` — `pendingEvents` increments when the *last* event is `BattlePendingReal` per tick, not the number of pending events. Metric name is misleading for readiness reports. Fix: rename to `pendingRealTicks` or count actual pending events.

- **Minor** `tests/GlobalWar.SimHarness/Program.cs:243-246` — `SIM1000` output format changed (`perf-smoke=1` token inserted). Downstream parsers expecting the previous token layout will break silently/parse wrong fields. Fix: keep backward-compatible format or version the line.

- **Minor** `tests/GlobalWar.Tests/StrategicAITests.cs:203-225` (diff replaced `AI_PinnedFleetNearStation_IsNotAThreat`) — lost coverage for the old case: pinned enemy fleet near station but *not* actively sieging/targeting the station. New test covers "pinned sieging fleet is a threat" only. Fix: keep/add a regression for the non-sieging pinned-near-station case if that behavior is still required.

## Checks (no issue)

- Stage7 loop has real `Validate(...)` call (`Program.cs:485`) and breaks on negative/nan/outside/invariants (`486`); roundtrip hash checked every 60 ticks on a copy (`478-484`); real battle required (`345`, `439`, `469`).
- New tests are deterministic (fixed seed, no sleeps/time/Random.Shared), and assertions match claimed behavior (LOD budget/batch/lead/seed/fallback, boost AI/cancel/force-idle, config v1->v2 migration + v2 false respected, radar maxSignal4/grid/RWR/budget/faction mapping, map control shares, legacy pending-pair prune pre-v4).
- No `balance-contract` comments found in scoped test/harness files.

## Coverage note

- Diff is test/harness-only; no source deletions observed. Only behavior-coverage gap noted above (pinned non-sieging near-station case).
