# 7.7 G2 и тюнинг бюджета (итерация 025): аудит

Дата: 31.12.2026. База: `5fa9a8f`. Требования: `requirements.md` (дословно из `breakdown.md` §7.7). План: `plan.md` (Goldfish 2 линзы + повторный проход: `reports/goldfish-plan-{completeness,codetruth,repeat}.md`).

## Реализация

- **Core:** `StrategyConstants.MaxPendingPairs = 16`, `MaxPendingShips = RealShipBudget + CriticalOverBudgetShips = 300`; `TickContacts` (fleet-fleet и station-fleet) не открывает новые pending-пары сверх лимитов (дедуп разных кораблей юнита; отброшенный контакт не уходит в автобой; одиночная/обе pinned стороны не запираются капом); `StrategyMaterializationPlanner` материализует все записи pending-пар всегда (анти-deadlock при любом `shipBudget`, non-pending в пределах бюджета); обломки вне бюджета планера (комментарий + `Tech_Perf.md`); `PerfMetrics` (fpsAvg/fpsMin/fpsP5=1000/p95/frameMsMax); `StrategyRuntimeRules` (`BreakingDematMaxAttempts`, `NextDematFailureCount`, `ShouldFailClosedBreakingDemat`, `CommandIssueBudgetMs = 4.0`).
- **Мод:** `WorldPerfProbe` (буфер кадров, `End/Cancel/ResetAll/CompletedCount`, `BeginLong`, `BeginBattle` minFrames 120 / timeout 1200 с по учтённому активному времени (поднят с 720 с после замера: бой 15v15 завершился ~на 730-й с; hard-stop сцены 1300 с), пауза/suspend не в семпле и не в таймауте, один зонд, `IsOtherStickyActive`); battle-зонд стартует в `SyncRegistry` -> `UpdateBattleProbe` только после `_matJob == null` (обе стороны полностью материализованы), `End("resolved")` в `ApplyRealBattleResolutions`, `End("closed")` при закрытии пары, latch против перевзвода; `STRAT tick t=... ms= msAvg= msP99=` (замер всего `Update` каждый кадр, лог по тикам); `RadarRuntime.FlushPerf` -> `RADAR scene ms avg=... p99=... max=... n=...` (окно 8192 сэмпла); `G2Scenario` (временный хук `gw-scene.json`, сцены `normal|heavy|stasis100|battle15|battle25|battle50|observer`, сброс сцены `ResetForScenario` с откатом in-flight `_matJob` и нейтральным состоянием Factions/War/Tuning/Sectors, baseline-набор оригинальных кораблей, `ForceSpawnsNear`, `ValidateState` -> `SCENE validate errors=`, `SCENE done` с `probesClosed/stateJsonChars/stateBytes/protectedBytes`, без файла — полная тишина); `CommandIssueBudget` (бюджет 4 мс на выдачу команд в `RunPass`, round-robin курсор по юнитам, `_commandProgress` для partial, boost-политика для всех кораблей); `CommitDematerializeJob` (сначала `Sim.Ships.Remove`, потом мутация записи, per-ship try/catch); `StationLod.RecordStationDematFailure` (снятие живого HP перед fail-closed `Unbind`, общие правила порога).
- **Доки:** `Tech_Perf.md` §1 (бюджет 7.7), §5 (лестница Q143 C->A->B->D), §7 (методика G2, сцены, `gw-scene.json`, запуск, лимиты); `Tech_Sim.md` §19.1 (7.7), §19/16 методов Stage76; `Tech_Mode.md` §7.7; `Tech_Combat.md`; `breakdown.md` §7.7; `AGENTS.md`.

## Багханты и ревью

- **Багхант 7.6 (тесты + стыки 7.6 с 7.5/7.2-7.4):** 12 агентов `iceman-contributor-free` (у каждого вложенный reviewer), 62 находки: 47 fixed, 12 deferred, 3 false; 14/15 major fixed, 1 deferred (`CombatPatches` runtime без xUnit-стенда). Отчёты: `specs/019-stage7/bughunt-7.6-tests/reports/INDEX.md`, аудит: `bughunt-7.6-tests/audit.md`.
- **Багхант 7.7-prep:** 6 агентов `iceman-contributor-free` по 7.7-коду и неуверенным местам, 34 находки (0 blocker, 10 major, 17 minor, 6 quickwin, 1 nit). `hy4-flash#high` сверил каждую с исходником и починил: 34/34 fixed; отчёт `bughunt-7.7-prep/fix-report.md`, индекс `bughunt-7.7-prep/reports/INDEX.md`.
- **Вложенный reviewer `hy4-flash`:** 1 major (partial-прогресс команд), 1 minor, 1 nit + повторный minor — починены.
- **Финальный `reviewer` (`hy4-flash#high`):** `bughunt-7.7-prep/reports/reviewer-final.md` — 1 major (`TimeoutMs` включал паузу до сэмплирования), 2 minor (очистка биндинга в catch `CommitDematerializeJob`; запирание контакта >`MaxPendingShips` при pinned), 2 nit (доки) — все 5 починены `hy4-flash#high`, сборка зелёная.

## Ворота

- `pwsh -File scripts\build.ps1`: **632/632** теста, `Ошибок: 0`, 3 гейта SimHarness (`--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`, `--observer-zones --hours 0.1 --determinism`) зелёные.
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_77fix.json`): `stateHash=39921e73e217bc60` (не изменился), `DETERMINISM ok`, `invariants=0`, `battles=508`, `pending=0`, `tickAvgMs=0.1060`, `tickP99Ms=0.2510`.
- `--records 1000 --hours 1 --determinism`: `stateHash=b5c9c2a1c9710993`, `DETERMINISM ok`, `invariants=0`, `tickAvgMs=0.2505`, `tickP99Ms=0.8202`. `--stage7-loop --hours 1 --determinism`: `stateHash=2cf9105f9cdf17bc`, `realBattles=1`, `invariants=0`, `DETERMINISM ok`.
- DLL: `GlobalWar.dll` 421888 Б SHA256 `6A56FF2DFBD39E2CC9C8166EBC1522695ACDFF2E555F73AD6E22F18B2C02BD53`; `A_GlobalWarCore.dll` 294400 Б SHA256 `A0FAE13BB10BCE85CDC934544A20A5DAC75EB85B45E0C16753B35F64D1EED7B2`.
- Финальный смоук `.test-run` без `gw-scene.json` (`D:\Temp\gw77_final_smoke.log`): строк `SCENE` в логе 0, `PATCHES applied=30 failed=0`, `BOOT ok: all required patches applied`, `MODE loaded: schemaVersion=5 ... playMode=Observer`, `STRAT blueprints ok=44 missing=0`, `STRAT adopt tagged=83 stale=0`, `RADAR reset`, `DEV77`/`Dev77` в DLL 0. Сценарный хук `G2Scenario` остаётся в DLL до приёмки 7.8 (без `gw-scene.json` тихий).

## Замеры G2 (финальная сборка, 3 повтора на сцену, канонический сейв)

Сводка и таблица — `docs/Tech_Perf.md` §7.4 (логи `D:\Temp\gw77_<scene>.log`). Все сцены: `SCENE validate errors=0`, `probesClosed=1`, бои `end=resolved`, observer `end=closed` + `autobattle=1`.

- `fpsAvg` (худший повтор): normal 80.4, heavy 164.5, stasis100 159.0, battle15 160.4, battle25 157.8, battle50 133.2, observer 159.4 — цели по `fpsAvg>=60` выполнены.
- `stasis100` `fpsMin=49.0` (>=30 OK), 100 кораблей, `maxDistM=700` внутри 2500/3750.
- `battle50`: `fpsP5=62.0` (>=60), `frameMsP95=14.3-16.1 мс`, но `fpsMin=1.7-11.4` (<30, одиночные кадры 87/91/605 мс) - формальный порог `fpsMin>=30` не выполнен.
- `observer`: `fpsAvg=159.4-161.5`, `fpsP5=106.7-109.5`, `fpsMin=7.7-15.4` (<30; 65-129 мс, часть - кодирование `StateBytes` при демате/внешние всплески); первый бой у камеры с потерей, уход на +45 км, `dematerialize` -> `pending break` -> `BattleResolved`.
- `heavy` worst repeat `fpsMin=17.5` (57.2 мс), два других повтора 60.8/49.5; `normal` `fpsAvg=80.4>=60`.
- **Решение владельца 31.12.2026 (вариант 1):** G2 принят по sustained-метрикам (`fpsAvg`/`fpsP5`: `battle50` avg 133-143 / p5 62; `normal`/`heavy`/`stasis100`/бои 15/25 - средние в норме), одиночные пики `fpsMin` (`battle50` 1.7-11.4, `observer` 7.7-15.4 из-за демата/GC, `heavy` 17.5 в 1 из 3) зафиксированы как известный фон/аномалии одиночных кадров. Шаги Q143 A/B/D не применяются. **7.7 и G2 закрыты 31.12.2026.**
