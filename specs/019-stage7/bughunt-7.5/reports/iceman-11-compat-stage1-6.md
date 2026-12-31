# Bughunt 7.5 compat (stage 1-6 regression audit)

Base: 6a4b4be -> 6d87cbb (HEAD 14f94f2). Read-only audit. No code changed.

Checked (source + diff):
- diffs 6a4b4be..HEAD: RadarGui.cs, WarMapGui.cs, DamageAttribution.cs, BoostManager.cs, BoostMath.cs, GlobalWarState.cs, WarState.cs, StrategySim.cs, StationLod.cs, StrategyRuntime.cs (Q113 section), StrategicAI.cs, tests (BoostMathTests, GlobalWarStateTests, Iteration015Tests, StrategyTests, StrategicAITests, Stage75Tests present).
- prewave: specs/019-stage7/bughunt-7.5-prewave/audit.md + reports/INDEX.md (no duplicates).
- code read: StrategyRuntime.cs:980-1235 (IssueMoveForPinnedUnit/HasHostileNearby), StrategySim.cs:870-960,1005-1215,1365-1425,1487-1605,1868-1916, StationLod.cs:300-340,805-840,900-970, StrategyAdapter.cs:200-240, RealBattleTracker refs, GlobalWarModeManager.cs schema/serialize refs.
- commands: `git log --oneline -5`, `git diff --name-only 6a4b4be..HEAD`, `git show --name-only 6d87cbb`, targeted `git diff` per file.

Findings (blockers/majors first):

[minor] [src/GlobalWar.Core/War/WarState.cs:405] - ConvertToPirates retargets non-pinned pirate fleet/convoy endpoints only when `station.FactionId != convoy/fleet.FactionId`; it does not treat destroyed pirate stations (`DestroyedAtTick>0 || Health<=0`) as invalid. -> Scenario: a living pirate station S was a home/endpoint, S is later destroyed, then loser capitulates and a non-pinned loser fleet/convoy is converted to Pirates with home/endpoint=S (now pirate-owned but dead); fromValid/toValid stays true, no retarget, convoy/fleet can stall on dead station (the prewave freeze case remains for destroyed-home). -> Minimal fix: validity check also require `DestroyedAtTick == 0 && Health > 0f` for from/to/home station (same predicate used when building pirateStations). -> Risk: small behavior change in rare capitulation+destroyed-home case. -> Check: code review; add Core test capitulation where pirate endpoint station is destroyed then loser converts (hypothesis: not covered by Stage75Tests).

[minor] [src/GlobalWar.Core/AI/StrategicAI.cs:127] - StrategicAI now orders pinned/materialized fleets (`InPendingPair` filter replaces `IsPinned`) and keeps current order for pinned non-attacker sieges. -> Scenario: a materialized fleet near player (not in pending pair) can be reassigned by defense/threat/attack passes; StrategyRuntime then issues Move/Attack commands to its live ships. This is intentional 7.5 behavior (comment + test update) but differs from pre-7.5 invariant "pinned fleet not steered by StrategicAI" (`tests/GlobalWar.Tests/StrategicAITests.cs:188` adjusted). -> Minimal fix: none if intended; if not, restore IsPinned skip for non-AI-controlled materialized records. -> Risk: changing this breaks 7.5 fleet AI. -> Check: code/test evidence (StrategicAITests updated, Stage75Tests added); confirm no player-adopted ship gets unintended commands (hypothesis, not proven by runtime smoke here).

Prewave fixes confirmed present (no re-report): RadarGui.cs:333 card click consumed; WarMapGui.cs:1149 `_inspectorUrgent` on selection clear; BoostManager.cs:686/720/734 AiStarted/IsHumanPlayerShip guards + modeAllowsBoost; StrategyRuntime.cs:1097 HasHostileNearby+pending inCombat; StrategySim.cs:1206 PatrolCenter retarget, 1018-1043 pending-pair siege guard, 1541 BaseHostile for ResolveRealBattle; GlobalWarState.cs:226 health<=1, 902-905 Serialize no-mutate schema check, S pending-pair validation/prune.

No blocker/major regressions found in reviewed 7.5-touched paths.
