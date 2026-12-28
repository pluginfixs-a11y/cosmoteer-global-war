# 016 iceman-09: Stage 6 factions/reputation/relations (read-only)

Scope: `src/GlobalWar.Core/Factions/FactionModel.cs`, `Strategy/StrategyFactions.cs`, `War/WarState.cs`, `Strategy/StrategySim.cs` (RecordPlayerAction), `Strategy/StrategyRecords.cs`, `AI/StrategicAI.cs`, `Territory/TerritoryState.cs`, `mod/strings/{ru,en}.rules`, `tests/GlobalWar.Tests/{FactionTests,WarTests,StrategicAITests}.cs`, docs O-5/7/8/9/10 and Tech_Factions/Tech_War.

Checked (source): faction/playerIndex mapping and hostility matrix; reputation clamp/tier/actions; capitulation hold/min-tick/mother-ship/tie-break; pirate conversion (pinned vs non-pinned); player action -> reputation + sector control + events/news; AI hunt/defense/pirate orders; territory control/owner/resettle/siege; v4 validation/migration fields for factions/war/tuning/sectors; ru/en key parity for Faction4/5 and stage-6 events.

Self-check: no nested reviewer run (read-only analysis only).

## Findings

1. [major] `src/CosmoteerGlobalWar/GlobalWarState.cs:329-334` - sector owner validation accepts factions 2..5 but never checks consistency for them.
- Scenario: corrupted/future save sets `SectorState.OwnerFactionId=2` (pirates) while `ControlA/ControlB` give coalition control (or any values). `ValidateStrategy` rejects unknown/non-neutral ids, then enforces `ComputeOwner` match only when owner is -1/0/1 (`sector.OwnerFactionId != Neutral && !IsKnown(...)` passes for 2..5; owner-consistency `if` is limited to -1/0/1).
- Risk: invalid state passes load/validation. `MapSelectionInfo.BuildSectorInfo`/`StrategyControl` treats owner 2..5 as fully controlled (`src/GlobalWar.Core/World/MapSelectionInfo.cs:221-233,280-306`), while producers (`TerritoryState.Initialize/RefreshOwner/ComputeOwner`, `src/GlobalWar.Core/Territory/TerritoryState.cs:41-45,145-177`) can only produce -1/0/1. Territory/war math and UI can disagree.
- Fix sketch: reject `OwnerFactionId` outside `{-1,0,1}` (current model) OR define explicit rule for 2..5 and validate `ComputeOwner`/control accordingly. Add `ValidateStrategy_RejectsNonCoalitionSectorOwner`.
- Fix risk: low now (no producer writes 2..5); would block hypothetical future pirate-owned-sector feature unless rule is defined.

2. [minor] `src/GlobalWar.Core/Strategy/StrategySim.cs:1068-1080` - `RecordPlayerAction` writes non-finite positions into strategy state.
- Scenario: caller passes `pos` with NaN/Infinity (or out-of-world). Method applies reputation/control, then adds `StrategyEvent` and `WarNews` with that position and uses it for sector lookup (`TerritoryState.FindSector` -> hex conversion). No finite/radius guard before mutation.
- Risk: state becomes invalid later (`ValidateStrategy` rejects non-finite/outside event/news positions, `GlobalWarState.cs:575-582,610-618`), so save becomes fail-closed because of one bad action.
- Fix sketch: validate `pos` (finite and within world/event radius contract) before applying changes; throw `ArgumentOutOfRangeException`. Add test for NaN position.
- Fix risk: low; only rejects already-invalid input.

3. [minor] `src/GlobalWar.Core/War/WarState.cs:119-145` - capitulation tie when no coalition control points exist picks Coalition A.
- Scenario: `ownedA+ownedB == 0` (all coalition sectors/stations lost/neutralized in corrupted edge state) => `ControlShare` returns 0 for both. Both qualify as below 40% after hold; tie-break uses `effectiveA <= effectiveB` and capitulates A (`:233-253`).
- Risk: arbitrary loser on degenerate state; hard to reproduce in normal sim but possible via malformed save/manual state.
- Fix sketch: treat total==0 as "no capitulation data" (return 1.0/skip) or require at least one control point before applying hold. Add degenerate-state test.
- Fix risk: small behavior change only for corrupted/impossible states.

4. [nit] `src/GlobalWar.Core/Factions/FactionModel.cs:212-243` - negative playerIndex handling is asymmetric.
- Scenario: `AreEnemiesByPlayerIndex` returns false for -3/-4, then returns true for Barbarian (-2) vs any other index including unknown negative ids except -3/-4; unknown negative ids otherwise fall through to team logic where `TeamForPlayerIndex` returns raw id (`:184-196`).
- Risk: hypothetical unknown negative player index (not vanilla -3/-4/-2) can be treated as pirate-enemy or self-team oddity. Current game paths use known ids.
- Fix sketch: early-return false/neutral for unknown negative ids except known sentinels, or whitelist known vanilla range.
- Fix risk: negligible (unreachable ids).

## Quickwin
- [quickwin] `src/CosmoteerGlobalWar/GlobalWarState.cs:332-334` + tests - tighten sector owner validation to `{-1,0,1}` now; closes finding 1 with 1 condition and one unit test.

## Not defects (checked)
- O-5/O-8/O-10 wiring present: shared `FactionState` reputation in `StrategyState`; `ConvertToPirates` keeps pinned loser records (drops war orders) and converts non-pinned remnants (`WarState.cs:294-367`); AI player threat uses `PlayerAssets` power threshold/cooldown (`StrategicAI.cs:124-168`) and runtime fills `PlayerAssets`/records attacked faction (`StrategyRuntime.cs:547-607,2555` per grep).
- O-7 capitulation: min tick, hold ticks, mother-ship penalty, control points = owned sectors + living stations (`WarState.cs:119-162,224-273`); simultaneous qualification tie-break covered by tests (`WarTests.cs:381-431`).
- Radar/runtime stage-6 mapping: `RadarFactionMapping` maps 100/101/400/401/500/501 and observer-local ship (`RadarFactions.cs:10-38`); real-sim hostility uses dynamic `WarSystem.IsHostile` for A/B (`GlobalWarSimModeManager.cs:35-55`).
- Ru/en parity: `Faction4/Faction5` and all stage-6 `Event*` keys present in both `mod/strings/ru.rules` and `mod/strings/en.rules` (spot-checked lines 85-146).
- Existing limitations already documented (not re-reported): post-capitulation sector ownership not normalized; pinned loser fleet may lose home supply; stage-7/8/12/13 scope items.