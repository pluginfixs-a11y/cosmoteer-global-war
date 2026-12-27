# I1: Core AI / Territory / War / World Start (Stage 7 readiness)

## Scope

Read-only bug-hunt for stage 7 readiness (`real battles and fleets near player, reaction to player power, pirate raids, station sieges, capitulation`).

Reviewed files (HEAD `c558c7b`, clean):
- `src/GlobalWar.Core/AI/StrategicAI.cs`
- `src/GlobalWar.Core/Territory/TerritoryState.cs`
- `src/GlobalWar.Core/War/WarState.cs`
- `src/GlobalWar.Core/Strategy/StrategyInitializer.cs`
- `src/GlobalWar.Core/Strategy/StrategyRecords.cs`
- `src/GlobalWar.Core/Strategy/StrategyTuning.cs`
- `src/GlobalWar.Core/Factions/FactionModel.cs`

Context checked for behavior claims: `src/GlobalWar.Core/Strategy/StrategySim.cs` (Tick order, fleet movement, sieges, contacts, pinned semantics, retreat).

## Findings

### [major] HuntPlayer fleets never clear on arrival and chase a stale snapshot position
- `src/GlobalWar.Core/AI/StrategicAI.cs:122-166` sets `State=Attack`, `HuntPlayer=true`, `TargetStationId=0`, `TargetPosition=strongest player asset snapshot`, and only dispatches when cooldown is ready (`PlayerThreatCooldownTicks`, default 1800, `StrategyTuning.cs:39-40`).
- `src/GlobalWar.Core/Strategy/StrategySim.cs:243-249` moves a hunting fleet toward `TargetPosition` but ignores `MoveToward`'s arrival result and never clears `HuntPlayer`/state/target.
- `src/GlobalWar.Core/AI/StrategicAI.cs:97` excludes `HuntPlayer` fleets from normal attack assignment; `StrategicAI.cs:209` excludes them from defense selection (`allowHuntingPlayer: false`).
- Risk (stage 7): a dispatched hunter parks at the old player position forever until supplies force retreat (`StrategySim.cs:310-317`). It does not actually pursue the player, and it is removed from defense/siege duty. Repeated dispatches (both coalitions can dispatch on the same cooldown tick, `StrategicAI.cs:145-149`) can accumulate stuck hunters.
- Fix: on arrival clear hunt (return to Patrol/idle) or refresh target while hunting; also define an explicit disengage condition (timeout/cooldown/hostility/power drop) so HuntPlayer is not permanent.

### [major] Pinned loser fleets can keep hunting after capitulation
- `src/GlobalWar.Core/War/WarState.cs:305-323` `ConvertToPirates` skips any pinned fleet entirely (`IsPinned` => `continue`), so it preserves old faction and does not clear orders/TargetStationId/HuntPlayer.
- `src/GlobalWar.Core/Strategy/StrategySim.cs:226-235` resets attack-station orders when target is invalid/non-hostile (`WarSystem.IsHostile` becomes false for coalition-vs-coalition after capitulation, `WarState.cs:103-113`), but the HuntPlayer branch `StrategySim.cs:243-249` has no hostility/capitulation check and no reset.
- Risk (stage 7): materialized (pinned) NPC fleets near the player that belonged to the losing coalition can continue `HuntPlayer` movement after war end/capitulation, violating O-8 "loser stops fighting" and creating ghost post-war aggression.
- Fix: during capitulation clear combat orders (`HuntPlayer`, attack target, retreat-sensitive state) for pinned loser-faction fleets while preserving player-adopted ownership/progress; alternatively clear HuntPlayer in sim when coalition owner is capitulated or no longer hostile to player.

### [major] Defense/player-threat dispatch can steal active station-siege fleets
- `src/GlobalWar.Core/AI/StrategicAI.cs:198-221` `FindNearestFleet` excludes only empty/pinned/retreat/assigned fleets and (optionally) `HuntPlayer`; it does not exclude fleets already in `State.Attack` with `TargetStationId != 0`.
- Defense assigns such a fleet to `EnRoute` and clears `TargetStationId` (`StrategicAI.cs:76-87`). Player-threat dispatch reassigns it to `HuntPlayer` (`StrategicAI.cs:152-165`).
- `src/GlobalWar.Core/Strategy/StrategySim.cs:743-822` station sieges require `State==Attack`, valid `TargetStationId`, not `HuntPlayer`, in range.
- Risk (stage 7): station sieges become unstable; defenders/hunters are pulled off mid-siege, so pirate raids/sieges/capture pressure becomes non-deterministic in effect and weaker than intended.
- Fix: make siege fleets ineligible for defense/player-threat reuse, or add an explicit priority rule that only reassigns when no non-siege fleet exists and records the interruption.

### [minor] RetreatIfBroken leaves stale order flags
- `src/GlobalWar.Core/Strategy/StrategySim.cs:717-741` sets fleet to `Retreat` and sets `TargetPosition=home` but does not clear `TargetStationId`, `HuntPlayer`, or `LastOrderTick`.
- `src/GlobalWar.Core/Strategy/StrategySim.cs:212-225` clears `TargetStationId/HuntPlayer` on the next retreat tick, so this self-heals.
- Risk: one-tick inconsistent state; any same-tick/next-decision logic that inspects flags can misclassify the fleet. Fix: clear hunt/siege flags when forcing retreat.

### [minor] Capitulation pinned-fleet skip is broader than "player-adopted ships"
- `src/GlobalWar.Core/War/WarState.cs:305-349` skips conversion for any pinned fleet/convoy and for whole pinned records (`IsPinned` = any pinned ship, `StrategySim.cs:1025-1035`).
- Risk: a mixed pinned record (player-adopted plus NPC ships) keeps loser faction/orders for NPC members; pinned loser NPC fleets also keep old coalition faction while their former home stations are converted to Pirates (`WarState.cs:296-303`), leaving stale references (masked while pinned because `TickFleets` skips pinned records, `StrategySim.cs:199-202`).
- Fix: narrow the preservation rule to player-adopted/owned ships, or demote only NPC members/orders.

### [minor] Defense response is passive (movement only)
- `src/GlobalWar.Core/AI/StrategicAI.cs:69-87` sends a defender to the threatened station as `EnRoute` with `TargetStationId=0`; it does not target the attacker and does not keep an attack order.
- Risk (stage 7): defense may arrive and then return to Patrol on arrival (`StrategySim.cs:265-274`) unless contact happens by coincidence, making station defense weak against real raids/sieges.
- Fix: assign an explicit intercept/defend order (target attacker or hold/guard radius around station).

## Confirmed / no bug found in reviewed scope

- Deterministic ordering present in AI decisions (`own/enemy stations sorted by Id`, fleets iterated in list order with id tie-breakers) and in territory resettlement (`SectorState` sorted by Q,R, `TerritoryState.cs:291-296`).
- Division/NaN guards: `StrategyInitializer` skips mining convoys when no asteroid fields (`StrategyInitializer.cs:213-234`), clamps positions (`ClampToDisk`), player power sanitizes NaN/Inf/negative (`StrategicAI.cs:132-140`).
- Capitulation logic evaluates both coalitions before applying (`WarState.cs:232-255`) and uses effective share with mother-ship penalty (`WarState.cs:146-162`); post-capitulation coalition hostility disabled (`WarState.cs:95-113`).
- Station siege/capture/destroy rules retarget home/convoy references and refresh territory (`StrategySim.cs:824-923`, `TerritoryState.cs:201-239`).

## Not verified

- No build/tests/SimHarness run (per task).
- Did not audit `StrategySim` contact/battle resolution, materialization planner, or real-battle integration beyond lines needed to confirm the findings above.
- Did not verify stage 7 code (not present in this repo snapshot) or runtime balance/tuning values beyond static defaults.

## Recommended recheck before stage 7

1. Add/extend sim tests for HuntPlayer arrival/timeout and post-capitulation pinned-hunter cleanup.
2. Add a test: defense/player-threat does not steal an active siege fleet unless intended.
3. Add a capitulation test with a pinned (materialized) loser fleet near player anchors.
