# Bughunt 7.5 prewave - 01 Strategic AI / orders

Scope: `src/GlobalWar.Core/AI/StrategicAI.cs`, `src/GlobalWar.Core/Strategy/StrategySim.cs` (AI/ticks/orders), `src/GlobalWar.Core/Strategy/StrategyLifecycleRules.cs`, `docs/Tech_War.md`. Base `6a4b4be`. Read first (already known/deferred, not repeated): `specs/019-stage7/7.4-stations/audit.md`, `specs/019-stage7/bughunt-7.1-7.3/audit.md`, `specs/019-stage7/bughunt-7.3-regression/audit.md`, `specs/018-final-bughunt/audit.md` (7.4 known: materialized station keeps attacker Attack order).

Checked: AI decision/defense/attack/pirate/hunt-player paths; TickFleets order transitions (retreat/attack/hunt/patrol/enroute, pinned move, resupply); TickContacts pending/real-battle gating; TickStationSieges; ResolveRealBattle/NotifyShipLost; capitulation ApplyCapitulation/ConvertToPirates; determinism (sorted ids/tie-breaks). No code changed. No tests/SimHarness run.

[major] [src/GlobalWar.Core/Strategy/StrategySim.cs:1231] — `ResolveRealBattle` rejects a pair when `!WarSystem.IsHostile(a,b)`, but capitulation keeps a pinned loser fleet as loser faction (orders reset only) (`src/GlobalWar.Core/War/WarState.cs:351-361`) while `WarSystem.IsHostile` becomes false for A/B (`WarState.cs:103-113`). Same tick/next tick `TickContacts` also drops the pinned-pending pair because keep condition requires hostile (`StrategySim.cs:819-826`).
-> Scenario: pinned loser fleet and pinned winner fleet are in real battle (pending pair exists). Capitulation triggers before resolution; pair is silently dropped and runtime cannot close it via stage-7 contract (`ResolveRealBattle` returns false). Real ships may remain physically engaged with no strategy-side resolution.
-> Minimal fix: allow `ResolveRealBattle` (and/or pinned-pending keep) for already-pending coalition pair when one side is capitulated/pinned-loser real-battle residue, or normalize both sides to a resolvable hostile relation on capitulation before pair cleanup; keep existing A/B non-hostile rule otherwise.
-> Risk: touches stage-7 real-battle contract and capitulation semantics; must not re-enable abstract A/B war after O-8.
-> Check: code fact (`StrategySim.cs:1231-1234,819-826`, `WarState.cs:103-113,351-361`); runtime repro not run (hypothesis on live timing).

[minor] [src/GlobalWar.Core/War/WarState.cs:327] — `ConvertToPirates` excludes pinned-home stations from conversion (F41) but does not retarget non-pinned loser fleets that share that home; it converts those fleets to pirates (`:363-373`) while home station remains loser faction.
-> Scenario: loser has pinned fleet on home station S (S kept as loser) and also a non-pinned loser fleet with `HomeStationId==S`. After capitulation non-pinned fleet becomes pirate but S stays loser, so `TickFleets` treats home as invalid (`StrategySim.cs:265-270`) and the fleet cannot resupply, retreats/loops around PatrolCenter.
-> Minimal fix: when converting a non-pinned loser fleet, if its home station is in `pinnedHomes` (or faction-mismatched), retarget home via nearest living pirate/own-valid station (or call retarget helper) before/after faction flip.
-> Risk: changes post-capitulation remnant movement/supply; needs determinism check.
-> Check: code fact (`WarState.cs:327-343,363-373`, `StrategySim.cs:265-276,381-387`); scenario not simulated.

[minor] [src/GlobalWar.Core/AI/StrategicAI.cs:117] — defense "intercept" assigns `State=EnRoute` to attacker snapshot position (`TargetPosition=attacker.Position`, `TargetStationId=0`) and no persistence. `TickFleets` moves to point then drops to `Patrol` on arrival (`StrategySim.cs:334-347`); order is not a station-attack/siege and can be displaced by O-10 (player-threat prefers non-sieging, and EnRoute is non-sieging: `StrategicAI.cs:252-258`).
-> Scenario: hostile fleet sieges station; defender is sent to attacker snapshot, attacker moves or defender arrives late, defender becomes Patrol; station remains under siege until next 300-tick decision. Under player-threat pressure defender may be reassigned to hunt instead.
-> Minimal fix: keep defense as explicit tracked order (e.g. defend-target station/fleet field or refresh on decision) and exempt active defender from O-10 fallback; alternatively re-evaluate defender target each decision from current attacker.
-> Risk: behavior change in AI balance/perf; needs SimHarness/AI tests.
-> Check: code fact (`StrategicAI.cs:105-124,252-275`, `StrategySim.cs:334-347`); balance impact hypothesis.

[minor] [src/GlobalWar.Core/AI/StrategicAI.cs:208] — `StationUnderThreat` counts any hostile non-retreat fleet in radius as threat, including `HuntPlayer` fleets (`Attack` with `TargetStationId==0`).
-> Scenario: player-hunting fleet passes within 40 km of own station but is not attacking station; AI dispatches a defender and burns assignment/changes orders unnecessarily.
-> Minimal fix: ignore `fleet.HuntPlayer` (or require explicit station-attack / hostile intent toward stations) unless product wants proximity-defense against hunters.
-> Risk: small AI behavior change.
-> Check: code fact (`StrategicAI.cs:203-233`).

Not found in this scope: null deref in checked paths (`PlayerAssets` defaulted, war initialized before AI), order clear on invalid station target (present), pinned movement/arrival guards (present), determinism tie-breaks for nearest fleet/station/units (present), cooldown shared A/B same-tick dispatch (as commented), already-known materialized-station attack-order persistence (7.4 audit #31).