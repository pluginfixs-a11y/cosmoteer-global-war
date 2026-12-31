# Goldfish drift-check 1fcd754 (база 5fa9a8f) против плана/требований 7.7-g2 и Tech_Perf §1/§5/§7

Вердикт: blocker/major нет; 4 minor, 2 nit (документационный дрейф). Код, логи и счётчики сходятся.

Чек-лист пройден по сути: шаги 0-8 реализованы (G2 открыт до решения владельца из-за `fpsMin`; Q143 A/B/D не применены: `RealShipBudget=200`, `MaxPendingShips=300`, Medium в боях); `PerfMetrics` + 12 методов `Stage77Tests` (анти-deadlock budget=100, капы pending, дедуп, equality); `MaxPendingPairs=16`/`MaxPendingShips=300` и planner pending всегда; `WorldPerfProbe` End/Cancel/BeginLong/BeginBattle 1200 с активного времени, minFrames 120, suspend/pause, `STRAT tick ms/msAvg/msP99`, `RADAR scene`; 7 сцен `G2Scenario`, observer-поток, тишина без `gw-scene.json`; хук остаётся до 7.8, `DEV77` в DLL 0; `PATCHES applied=30 failed=0` и `SCENE` 0 в финальном смоуке; 632 теста.

minor | `specs/019-stage7/7.7-g2/plan.md:44-52` | все 8 шагов остались `[ ]`, хотя реализованы и проверены (в планах 7.5/7.6 отмечены `[x]`); фикс: проставить `[x]`, на шаге 6 пометить «G2 открыт до решения владельца».

minor | `docs/Tech_Perf.md:154` | «msAvg окон 0.006-0.04 мс» опровергнуто логами: окна материализации дают msAvg до 27.264 (`gw77_stasis100.log:100` 24.311, `gw77_battle50.log:644` 21.295); фикс: указать 0.001-27.3 мс либо «вне материализации 0.006-0.04».

minor | `specs/019-stage7/breakdown.md:256` | «тесты `Stage77Tests` (10 методов)» против 12 `[Fact]` в `Stage77Tests.cs:21-313` и «12 методов» в `Tech_Sim.md:214`; фикс: 12.

minor | `specs/019-stage7/bughunt-7.7-prep/fix-report.md:19,28,43,76` | строки про 720 с / hard-stop 800 с указывают на текущие файлы (`Tech_Perf.md:105`, `plan.md:29`, `WorldPerfProbe.cs`), где уже 1200/1300 с; фикс: дописать «до подъёма таймаута в финальной сборке» (как в :86), аналогично `reports/INDEX.md:12,33,35` и `reports/reviewer-final.md:3`.

nit | `specs/019-stage7/7.7-g2/plan.md:49-50` | пути `gw77_<scene>_r<k>.log` и `gw_sim_50h_77.json` не совпадают с фактическими `gw77_<scene>.log` / `gw_sim_50h_77fix2.json` (`Tech_Perf.md:145`, `audit.md:21`); фикс: привести к фактическим.

nit | `specs/019-stage7/7.7-g2/plan.md:57` | требует `STRAT realbattle` в observer-логе; observer закрывается разрывом зоны (`STRAT event kind=BattleResolved`, `SCENE observer autobattle=1`, `gw77_observer.log:176-177`), `STRAT realbattle` отсутствует; фикс: заменить на `BattleResolved`/`autobattle=1` (как `Tech_Perf.md:144`).

Сверка `D:\Temp\gw77_*.log` с `Tech_Perf.md` §7.4 и `audit.md`: fpsAvg normal 80.4, heavy 164.5, stasis100 159.0, battle15 160.4, battle25 157.8, battle50 133.2, observer 159.4; `fpsMin` failures battle50 1.7-11.4, observer 7.7-15.4, heavy worst 17.5; stasis100 `fpsMin=49.0`, `live=100 stasis=0 maxDistM=700`; `SCENE validate errors=0`, `probesClosed=1`, максимумы `STRAT tick ms/msP99`, `stateJsonChars`/`stateBytes`/`protectedBytes` совпадают.

Сверка отчётов: 7.6-tests 62 = 47 fixed / 12 deferred / 3 false (`INDEX.md`/`audit.md` сходятся); 7.7-prep 34 = 34 fixed (`INDEX.md`/`fix-report.md` сходятся), финальный reviewer 5 fixed; `fix-report.md:88` и `reviewer-final.md:9` честно указывают непроверенные игровые замеры на момент код-ревью.

Не запускал: игру, сборку, xUnit и SimHarness (по заданию). 632 теста проверены статически (496 `[Fact]` + 136 `[InlineData]`); `DEV77`=0 и наличие `G2Scenario` в DLL проверены поиском по байтам, SHA256 DLL совпадают с `audit.md:23`.
