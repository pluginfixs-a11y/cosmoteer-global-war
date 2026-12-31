# 7.5 bughunt (iceman-08) - DoD/tests/docs

Read: `specs/019-stage7/7.5-fleets/{requirements.md,plan.md,audit.md}`, `specs/019-stage7/breakdown.md`, `docs/{Tech_Combat,Tech_Sim,Tech_War,Tech_Radar}.md`, `docs/plans/roadmap.md`, `AGENTS.md`, prewave `specs/019-stage7/bughunt-7.5-prewave/{audit.md,reports/INDEX.md}`, tests `Stage75Tests.cs`, `GlobalWarStateTests.cs`, `BoostMathTests.cs`, `Iteration015Tests.cs`, `StrategicAITests.cs`, `StrategyTests.cs`, `SimHarness/Program.cs`; code spots `StrategySim.cs`, `BoostManager.cs`, `StrategyRuntime.cs`, `StationLod.cs`, `GlobalWarState.cs`. Logs/json checked via `Select-String`: `D:\Temp\gw_sim_50h_75.json`, `D:\Temp\gw75_smoke_combat.log`, `D:\Temp\gw75_smoke_final.log`. Build hashes checked (`Get-FileHash`).

## Findings

[minor] [specs/019-stage7/7.5-fleets/audit.md:33] - final smoke S20048/S20080 materialize ms/loadMs do not match log -> evidence in audit is wrong (misleads later perf/size comparison). Fix: replace with actual values from `D:\Temp\gw75_smoke_final.log` (`S20048 ms=10.2 loadMs=112`, `S20080 ms=4.4 loadMs=91`). Risk: none. Check: `Select-String -Path D:\Temp\gw75_smoke_final.log -Pattern 'S20048|S20080'`.

[minor] [src/CosmoteerGlobalWar/BoostManager.cs:685] - prewave 7.5 majors (player-ship AI boost start, AiStarted-only cancel) fixed in code, but no automated test covers these runtime guards -> regression can slip silently. Core policy is covered (`tests/GlobalWar.Tests/BoostMathTests.cs:122`). Fix: extract small pure guard/helper or add seam test for `AiStarted`/human-ship decisions. Risk: medium (game-side seam). Check: new unit tests for extracted helper.

[minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:237] - `OnRecordMutated` bumps `LiveRevision` on HP/position change (prewave stale-hash major), but no automated test; audit admits smoke/review only -> cache-staleness regression undetected by CI. Fix: injectable revision counter/callback test in StationLod seam. Risk: medium (needs test seam). Check: unit test asserting revision increments on real HP/position mutation and not on no-op.

[minor] [specs/019-stage7/7.5-fleets/audit.md:20] - DoD evidence is partial for two bullets: pirate materialization/raid near player not shown in smoke (only xUnit + 50h), and coalition capture of materialized station in live smoke not shown (station destroyed first). Audit documents honestly, but "DoD bullet has real code+test evidence" is incomplete for live path. Fix: add manual/dev-hook smoke scenario and log lines to audit. Risk: low. Check: smoke log with `StationCaptured` from materialized pending pair and pirate raid materialization.

[nit] [specs/019-stage7/breakdown.md:172] - 7.5 section contains em dash characters in changed doc text (slop rule disallows long dash in changed docs). Not player-visible UI string. Fix: replace `—` with `-`/`:` in touched lines. Risk: none. Check: `Select-String` for U+2014.

## No-findings checks (confirmed)

- AGENTS.md length: 53 lines (`Measure-Object -Line`) <= 60.
- Claimed 50h numbers match `D:\Temp\gw_sim_50h_75.json` (hash/DETERMINISM fields, battles/events/losses/stations/caps/fronts/tick avg/p99 all match audit).
- Claimed smoke markers exist in logs: `PATCHES applied=30 failed=0`, `STRAT fleet ai ok=Normal`, `station blueprints ok=16 missing=0 ai=1/1`, `adopt tagged=13 stale=0`, F233 attack/RealBattleResolved/StationDestroyed lines present; no `DEV75` in `GlobalWar.dll`.
- Build hashes/sizes match audit exactly (`GlobalWar.dll` 388096, `A_GlobalWarCore.dll` 282624, `mod.rules` 11551).
- No `DEV75`/TODO/FIXME/HACK leftover markers in `src/**`.
- DoD code/test mapping mostly present: station S-key/pending/capture/destroy/resolve covered by `Stage75Tests.cs` (23 [Fact/Theory] decls incl. 4-radius theory), schema/health covered by `GlobalWarStateTests.cs:841`, Q113 policy by `BoostMathTests.cs:122`, clone roundtrip exists (`Iteration015Tests.cs:334`).
- Requirements deferred items documented in audit "Вне объёма и отложенное" and plan/roadmap (MP/кооп 13, экономика 8, mother-ship 11, 7.6/7.7/7.8, prewave deferred list).

## Residual risk / not checked

- Did not run tests/build (`build.ps1`) to avoid long side effects; relied on audit + source + existing logs.
- Did not verify in-game capture path manually (only log evidence / unit tests).
- Runtime-only behavior (HasHostileNearby scan cost, AttackCommand snapshot size in real demat) not measured here.
