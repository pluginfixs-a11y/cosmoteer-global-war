# 8.6a boost x7 / tunnel-super-engine impact (iceman-06)

Scope: code inspection only (no tests/build run). Changed files reviewed: `src/CosmoteerGlobalWar/BoostConfig.cs`, `BoostPatches.cs`, `GlobalWarModeManager.cs`, `TunnelManager.cs`, `src/GlobalWar.Core/Tunnels/TunnelRules.cs`, `tests/GlobalWar.Tests/BoostMathTests.cs`, `GlobalWarConfigTests.cs`, `Stage86Tests.cs`, plus `TunnelScenario.cs` (untracked).

## Findings

- [major] `src/CosmoteerGlobalWar/BoostConfig.cs:232-239` + `:91` - v3->v4 migration rewrites old default pair `(MaxMultiplier=10, BonusPerSuperEngine=1.0)` to `(7,0.4)` but does not guard `BaseMultiplier <= 7.0`. Scenario: v0-v3 config with custom `BaseMultiplier` > 7 (e.g. 8) and old-default max/bonus becomes `BaseMultiplier=8, MaxMultiplier=7, BonusPerSuperEngine=0.4`; `BoostTuning.Validate()` fails (`Boost.MaxMultiplier must be in [BaseMultiplier, 1000]`, line 91) and `LoadInternal()` throws `InvalidDataException` (245-246), blocking config load/boot path. Fix: migrate pair only when old pair matches AND `BaseMultiplier <= 7.0` (or skip with explicit rule); add regression test for `BaseMultiplier>7 + old default pair`. Risk: low code risk, needs decision for out-of-range custom base.

- [minor] `docs/Tech_Base.md:28,36-37,82,155-157` - stale current-behavior boost-cap claims after B+C: formula/clamp still `..., 1, 10)`, table `BonusPerSuperEngine 1.0 / MaxMultiplier 10`, "Потолок x10", and 7.8 section states `plannedM=10/m=10` as fact. Actual code: `BoostConfig.cs:69-70` (`0.4`, `7.0`), migration to v4 `:232-238`. Fix: update current numbers to x7/0.4 and mark 7.8 log evidence as pre-B+C historical if kept.

- [minor] `docs/Tech_Combat.md:149,155,166,170`, `README.md:7,36`, `docs/Tech_Mode.md:104` - same stale x10/x5-x10 user-facing/current docs claims (`max=10` sample, "до x10", MVP/AI boost described as x10). Fix: align wording with cap x7; keep historical spike numbers only where explicitly labeled.

- [minor] `src/CosmoteerGlobalWar/TunnelScenario.cs:25-35` (dev hook, marked "Removed before the final build") - comment/step naming still says "boost x10" while boost cap is now x7 (`BoostConfig.cs:69-70`). Fix: rename/update scenario label/comment when reusing hook.

## Checked (no confirmed regression)

- Super-engine tunnel activation: `BoostPatches.IsSuperEngineInactive` (`src/CosmoteerGlobalWar/BoostPatches.cs:121-144`) activates super engines in active tunnel only when not boost-active and not in Recovery; `TunnelRules.SuperEnginePropulsionActive` (`src/GlobalWar.Core/Tunnels/TunnelRules.cs:214-225`) matches and is covered by `tests/GlobalWar.Tests/Stage86Tests.cs:199-208`. Boost Charging/Active still active; Recovery suppresses thrust even in tunnel (also `ThrusterApplyForcePrefix` suppresses all thruster force in Recovery, `BoostPatches.cs:162-188`).
- MP/live disable/exit corridor: `TunnelManager.Tick` forces tunnel off and clears factors/state in MP (`src/CosmoteerGlobalWar/TunnelManager.cs:165-171`); `TryGetTunnelDrag/IsInActiveTunnel/SuppressAutoCancel` fail closed on MP/null (`:101-147`); disable clears factor/state (`:56-85`); corridor exit clears factor/state (`:315-324`).
- Save snapshot/demat interaction: boost snapshot still cancels to Idle (`src/CosmoteerGlobalWar/BoostManager.cs:742-782`); no tunnel-state serialization added. No weapon/shield/energy path changed by this diff; weapon/shield gates remain boost-state based (`BoostPatches.cs:190-212`).
- BoostNetRules/signature/GUI ranges: signature includes `BonusPerSuperEngine/MaxMultiplier` (`src/CosmoteerGlobalWar/BoostNetRules.cs:107-121`) so retuned peers mismatch by design; GUI allows max 1..100 (`src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:47-50`) and config validation enforces `MaxMultiplier >= BaseMultiplier` (`BoostConfig.cs:91`).
- Convoys/8.3/8.5: no code refs to boost cap x10 found; convoy super-engine speed remains separate `StrategyTuning.ConvoySuperEngineSpeedMultiplier` (default 2.0, `src/GlobalWar.Core/Strategy/StrategyTuning.cs:113`, validated in `GlobalWarState.cs`/tests).
- Changed docs false claims: no docs changed in git diff; stale claims are in unchanged docs listed above.

## Not verified

- No build/tests run; no in-game/manual tunnel+boost save/load scenario executed.
- Hypothesis (not confirmed): brief stale tunnel cache before first `TunnelManager.Tick` in an SP->MP transition could make `IsInActiveTunnel` true for one frame if reset ordering is missed; current Reset calls exist (`GlobalWarModeManager.cs:297,546`) but transition ordering was not runtime-traced.
