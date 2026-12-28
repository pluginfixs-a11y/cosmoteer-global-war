# 016 iceman-05 — Stage 5 Core (StrategySim/Planner/AutoBattle/Hash/Lifecycle)

Scope: read-only review of `src/GlobalWar.Core/Strategy/{StrategyRecords,StrategyInitializer,StrategySim,AutoBattle,StrategyMaterializationPlanner,StrategyLifecycleRules,StrategyRuntimeRules,RealBattleTracker,StrategyHash,StrategyTuning}.cs`, `tests/GlobalWar.Tests/{StrategyTests,StrategyLifecycleTests,Iteration015Tests}.cs`, `tests/GlobalWar.SimHarness/Program.cs`, plus `docs/Tech_Sim.md`, `docs/Tech_Perf.md`, `docs/plans/roadmap.md` (stage 5), `specs/012-stage6/audit.md`, `specs/015-fix-all-bughunts/plan.md`, `docs/Owner_Feedback_2026-12-26.md`. No build/tests/game run. Nested self-review not launched.

## Findings

- **minor** `src/GlobalWar.Core/Strategy/StrategySim.cs:1492-1516` — `PendingUnitExists` parses with `NumberStyles.Integer` and does not require `id > 0`; canonical parser `TryParseUnitKey` uses `NumberStyles.None` and requires `id > 0` (`StrategySim.cs:1126-1147`). Initial prune in `TickContacts` (`StrategySim.cs:643`) can keep non-canonical malformed pending keys (e.g. leading sign/format accepted by Integer) if unit ids exist; they are later dropped by `IntersectWith(nearPairs)`/`TryParsePairKey` path, so impact is low (transient stale key, inconsistent validation).
  Fix: make `PendingUnitExists` delegate to `TryParseUnitKey`/same rules (`NumberStyles.None`, `id > 0`) or compare via canonical parse. Risk: low; only rejects malformed keys that are already invalid.

- **quickwin** `src/GlobalWar.Core/Strategy/StrategySim.cs:34-45,650-658` — H4-m1 grid scratch reuse is defeated. `ResetScratch()` clears each bucket then clears `GridScratch`; `TickContacts` clears `GridScratch` again and allocates `new List<int>()` for every occupied cell (`bucket = new List<int>(); grid[key] = bucket;`). Hot path (every tick, O(units) cells) allocates lists contrary to 015 T1/H4-m1 intent.
  Fix: keep dictionary entries/buckets; `ResetScratch`/tick should clear bucket contents and reuse lists (or keep a small pool). Risk: low if clear-only; verify no stale indices remain.

- **quickwin** `src/GlobalWar.Core/Strategy/StrategySim.cs:606-676,151-179` — per-tick allocations remain: `units`, `resolved`, `destroyedFleets`, `destroyedConvoys` are `new List<...>()` each tick. Not a correctness defect, but easy to move into `StrategyTickContext` scratch (matches existing 015 scratch pattern) to reduce GC on long campaigns.
  Fix: add cleared scratch lists in `StrategyTickContext`. Risk: low; must clear before use.

- **nit** `src/GlobalWar.Core/Strategy/StrategyMaterializationPlanner.cs:70-88` — duplicate records are deduped by first input-order occurrence (`seenKeys` before sort) while comment says "deterministic winner among duplicates"; winner depends on caller input order, not canonical kind/id. Duplicates should not exist (`SimHarness`/validator enforce ids), so no runtime evidence of breakage.
  Fix: either document "first in input order" precisely or pick canonical smallest `(Kind,Id)`/last after sort. Risk: very low.

- **nit** `src/GlobalWar.Core/Strategy/StrategySim.cs:1403-1441` — `MoveToward`/`ClampToDisk` propagate NaN positions (NaN comparisons fall through; `MathF.Sqrt(NaN)` / `maxRadius/NaN` produce NaN next position). SimHarness validates NaN/outside (`tests/GlobalWar.SimHarness/Program.cs:684+` marks `nan/outside`), so corruption is detected in harness, but core sim does not defensively sanitize bad input.
  Fix: guard non-finite pos/target in `MoveToward`/`ClampToDisk` (return current clamped-safe value or target unchanged) and/or assert in validator path. Risk: low; only affects already-corrupted state.

## Checked (no defect found)

- Determinism/order: fleet/convoy/station processing uses sorted scratch lists (`StrategySim.cs:187-247,387-390,878-881`); contacts sort units by id then kind (`StrategySim.cs:621-627`); pending pairs canonicalized/sorted (`PairKeyFor`/`TryParsePairKey`, final `pending.OrderBy` at `StrategySim.cs:822`); event ids monotonic (`AddEventAt`).
- Cooldown/pending: autobattle sets `NextBattleTick` for both sides (`StrategySim.cs:770-776`), checks cooldown before resolving (`759-765`), removes resolved pair from pending (`741`); pinned/near-player contacts create `BattlePendingReal` once (`733-739`) and do not autobattle; H2-m3 keeps pinned-pinned pairs within `PinnedPendingKeepMeters` (`790-820`).
- Real-battle seam: `ResolveRealBattle` validates ids/factions/hostility/winner, applies cooldown, removes pair, records `RealBattleResolved`, territory/war/retreat (`StrategySim.cs:1154-1231`). `RealBattleTracker` closes on wipe/separation with deterministic winner (`RealBattleTracker.cs:95-205`, `StrategyRuntimeRules.DecideWinnerOnWipe`).
- Notify/loss: `NotifyShipsLost` batches by index, removes dead pending units, emits ShipLost + FleetDestroyed/ConvoyRaided once per emptied record (`StrategySim.cs:1275-1350`); no double-remove for duplicate loss id (index removed on first hit).
- Planner: whole-record materialize/dematerialize, hysteresis 30/35 km, budget reserve for busy keys, critical/pending not evicted, deterministic candidate order (`StrategyMaterializationPlanner.cs:41-249`).
- Hash/roundtrip: `StrategyHash` canonical JSON + FNV-1a stable over same state (`StrategyHash.cs:10-47`); `CloneForSave` deep-copies mutable collections (`StrategyRecords.cs:177+`).
- AutoBattle/NaN: raw strength sanitizes non-finite health/supplies and clamps (`AutoBattle.cs:48-76,83-86`), damage clamps health (`133-143`), deterministic jitter from seed/tick/ids (`64-69`).

No blocker/major Core defect found in accepted stage-5 behavior from this source pass. Main actionable quickwin is restoring real grid-scratch reuse in `TickContacts`.
