# Goldfish drift-check 8.4 (итерация 030, база 397ecc7)

Вердикт: **0 blocker / 0 major, 4 minor, 1 nit**. Все пункты плана раунда 4 по коду, тестам, схеме v6, событиям, SimHarness и 50 ч реализованы без скрытых правок; дрейф только в документации и деливераблах. Временных dev-хуков в `src/` нет, ссылок на игру в `GlobalWar.Core` нет, лимиты 7.x и схема v6 не тронуты, числа в `docs/Tech_Economy.md:128`, `docs/Tech_Sim.md:253`, `audit.md:200-206` совпадают с `D:\Temp\gw_sim_50h_030.json` (`f6297aaf7ec78e8f`, income `88531.09`, loss `206203.1`).

## Таблица находок

| ID | severity | план / path:line | дрейф или пропуск | минимальный фикс |
|---|---|---|---|---|
| D1 | minor | план:183, требования:47; `specs/020-stage8/8.4-player-company/game-evidence.md` (нет) | файл игровых улик не создан: сценарий и смоук описаны только в `audit.md:185-213`, `D:\Temp\gw84_company.png` нет (`audit.md:197`), есть `D:\Temp\gw84_final_smoke.png` | создать `game-evidence.md` со ссылками на `D:\Temp\gw84_company.log`, `D:\Temp\gw84_final_smoke.log`/`.png` и честной пометкой об отсутствии скриншота самого сценария |
| D2 | minor | план:183, требования:47; `AGENTS.md:17` (60 строк, файл не менялся) | источник истины не обновлён под 8.4: в текущем состоянии последний пункт заканчивается 8.3, итерации 030/компании игрока нет | дописать компактный итог 8.4 в конец пункта про этап 8, уложившись в 60 строк за счёт сжатия ранних строк |
| D3 | minor | план:183 (`breakdown.md` 8.4 `[x]` + статус); `specs/020-stage8/breakdown.md:131-148` | все 7 шагов помечены `[x]`, но нет строки «Статус 8.4 на 01.01.2027» с числами (по образцу `:127` для 8.3), DoD `:148` не отмечен закрытым | добавить статус 8.4: 705/705 тестов, `f6297aaf7ec78e8f`, income `88531.09`, loss `206203.1`, смоук 30/0, хук удалён |
| D4 | minor | план:152, 183; `docs/Tech_Convoys.md:75,80` | `:75` «`Stage84Tests` (23 кейса)» при фактических 25 `[Fact]` (запуск: 25/25); `:80` по-прежнему относит «Компания игрока (О-6)» к будущему «8.4» | `:75` заменить на «25 [Fact]»; `:80` убрать компанию из будущего, оставив «торговый экран/лимиты - 9/12» |
| D5 | nit | план:149; `mod/strings/ru.rules:140` | `EventConvoyArrived` = «Конвой компании доставил груз ({0}, тик {1})» вместо дословно указанного в плане «Конвой компании прибыл ({0}, тик {1})» (EN `:140` совпадает с планом); паритет и слоп не нарушены (`StringsParityTests` 3/3) | привести RU-строку к формулировке плана или зафиксировать замену в плане |

## Чеклист плана раунда 4 против рабочего дерева

| Пункт плана | Статус | Улика (path:line) |
|---|---|---|
| Раунд 2, `ReturnAbortedCargo` (M1): возврат минус Q75 overflow, конвой компании не вызывает | done | `StrategySim.cs:809-838`, `:737-740`; `Stage84Tests.cs:1183` |
| Раунд 2, `TryOrderConvoys`/`ConvertToPirates`/`StrategicAI`/`SimHarness` исключают компанию | done | `ConvoyCycle.cs:47`; `WarState.cs:435`; `StrategicAI.cs` не считает конвои; `Program.cs:1092`; `StrategySim.cs:540-545` |
| Раунд 2, `RetargetStationReferences` пропускает From/To компании, чистит Route | done | `StrategySim.cs:1979-1984`, `:2012-2025` |
| Раунд 2, учёт `ConvoysLost` один раз в точке удаления; `ShipsLost`/`ShipLostValue` | done | `StrategySim.cs:231,549,2604-2620,1380-1400`; `CompanyCycle.cs:28-47` |
| Раунд 2, `EmitRaidEventOnce(ConvoyRecord)` -> `ConvoyRobbed`, `ConvoyArrived` прямой `AddEventAt` | done | `ConvoyRaidRules.cs:186-216`; `CompanyCycle.cs:170`; `StrategySim.cs:234,563,2609` |
| Раунд 2, алерты A-патрулям при враждебном контакте компании | done | `StrategySim.cs:1403-1410`, `:2431-2438`, `:2462-2471` |
| Раунд 2, кламп денег до early return, `SyncProfileFromGame`/`_cachedMoney` в `finally` | done | `StrategyRuntime.cs:181-183`; `GlobalWarModeManager.cs:375-387,475-482` |
| Раунд 2, схема v6 без bump: `CreateNew`, `NormalizeStage8(..., isMain)`, `KindSuffix` | done | `GlobalWarState.cs:102-105,1119-1128,1159,1221-1226`; `StrategyEventText.cs:24-35`; `CurrentSchemaVersion=6` `:1479` |
| G-M1/I1, фабрика `CreateConvoyRecord(..., factionId, blueprintIds)` и `CreateShipRecord` | done | `ConvoyRules.cs:58-136`; `CompanyRules.cs:210-213` (rngSeed через `ConvoyRules.Roll`, детерминизм сохранён) |
| I2, команда вне `Update`: дельта сразу + `_liveRevision` | done | `StrategyRuntime.cs:288-345`, `_companyMoneyBaseline` `:319`; `CompanyMoneyRules.cs:42-47` |
| I3, `CompanyAutoTick` в обоих циклах `--determinism` | done | `Program.cs:201-204,359-381`; `CompanyRules.cs:291-369` |
| G-M3, `EventCapacity=256`, инкрементальные `companyEventsArrived/Robbed` | done | `StrategySim.cs:101,2649`; `Program.cs:174-175,228-243` |
| I4, порядок `LoadCompanyCargo` -> `ConsumeTripSupplies` | done | `StrategySim.cs:631-651` |
| G-m1, единый список 17 кодов ошибок | done | `CompanyRules.cs:92-202`; `CompanyTrade.cs:24-189`; `CompanyCommandRunner.cs:13-14`; `CompanyTypes.cs:34-61` |
| G-m3, авто-игрок выбирает товары/To от `NextConvoyId`, пустой `Cargo` | done | `CompanyRules.cs:328,342,359-366`; `CompanyCycle.cs:84-85` |
| G-m4, non-Main `Company.Money == 0` в `ValidateState` и v5-миграции | done | `GlobalWarState.cs:182-188,1121-1127`; `StrategyRuntime.cs:248-254` |
| I7, порядок денег при >1 тике за кадр, `Bind` в конструкторах | done | `StrategyRuntime.cs:525,591-597,932`; `GlobalWarModeManager.cs:59,107,323` |
| I6, сигнатуры `GetShipCost`, `ResolveRealBattle` 13-арг, приватный `ReturnAbortedCargo` | done | `StationEconomy.cs:295`; `StrategySim.cs:2428-2438,809`; чертежи через `CreateShipRecord` (`ConvoyRules.cs:58-89`), расхождение с `PickForRole` зафиксировано в `Tech_Economy.md:116` |
| G-m2, in-game Main-сценарий, хук удалён | done (скриншот сценария не сохранился, D1) | `audit.md:185-198`; `D:\Temp\gw84_company.log` (`COMPANY op=assemble/sell/buy/status`, `ConvoyRobbed` tick=74, `ConvoyArrived` tick=104); `src/` без `CompanyScenario`/`gw-company`/`COMPANY dev`; DLL 0 вхождений |
| Шаг 1, типы/тюнинг/состояние/Core | done | `Company/CompanyTypes.cs:6-61`; `StrategyRecords.cs:75-79,185-187,255`; `StrategyTuning.cs:99-104`; `StrategyInitializer.cs:391-392`; `GlobalWarState.cs:102-105` |
| Шаг 2, доступные станции и предикаты маршрутов | done | `CompanyRules.cs:22-39`; `ConvoyRoutes.cs:46-54,161-190,218-270,306-320`; `StrategySim.cs:540-545,575,599,663-664,687,755-768,1982`; `Tech_Convoys.md:74` (угрозы Q81 без изменений) |
| Шаг 3, `TryAssembleConvoy` атомарно, цены/стоимость/`AutoCargo` | done | `CompanyRules.cs:86-231,237-266` (цены `PriceTable.Build` `:177`, `GetShipCost` `:178-179`, `TakeStock` после всех проверок `:217-225`) |
| Шаг 4, цикл компании: загрузка/продажа Q75/возврат/Q81 | done | `CompanyCycle.cs:64-98,137-172`; `StrategySim.cs:631-651,712-720,737-742`; `ConvoyRoutes.cs:218-320` |
| Шаг 5, убытки/грабежи/B/алерты/патрули | done | `CompanyCycle.cs:19-47`; `ConvoyRaidRules.cs:62,73-76,136-139,155`; `StrategySim.cs:1380-1418,2431-2438,2462-2471,2597-2620`; `WarState.cs:435` |
| Шаг 6, ручная продажа/покупка + `CompanyMoneyRules` | done | `CompanyTrade.cs:18-197`; `CompanyMoneyRules.cs:11-47` |
| Шаг 7, деньги/профиль/минимальный адаптер без UI | done | `StrategyRuntime.cs:181-345,401-433,440,525,594-597,932`; `GlobalWarModeManager.cs:323,357-361,438-450,475-482`; `CompanyCommandRunner.cs:16-68`; GUI не добавлялся |
| Шаг 8, схема/валидация/клон/`SimHarness.Validate` | done | `GlobalWarState.cs:182-188,216,315-328,495-516,909-913,1119-1128,1159,1221-1226`; `StrategyRecords.cs:282-283,350-351,545-562,633-638`; `Program.cs:1269-1290,1389` |
| Шаг 9, авто-игрок и отчёт 50 ч | done | `CompanyRules.cs:291-369`; `Program.cs:138-142,201-204,242-243,344-358,478-492`; `D:\Temp\gw_sim_50h_030.json` |
| Шаг 10, события/строки/WarMapGui | done (D5: RU-формулировка) | `StrategyEventText.cs:34-35,75-77`; `mod/strings/{ru,en}.rules:140`; `WarMapGui.cs:1544-1547`; `StringsParityTests` 3/3 |
| Шаг 11, `Stage84Tests` (~15) | done | `tests/GlobalWar.Tests/Stage84Tests.cs:123-1300`, 25 `[Fact]`, запуск `dotnet test --filter Stage84Tests`: 25/25 |
| Шаг 12, `build.ps1` + 50 ч DoD | done | `D:\Temp\gw84_build.log`: 705/705; `D:\Temp\gw_sim_50h_030.json`: `DETERMINISM ok f6297aaf7ec78e8f`, `invariants=0 negative=0 nan=0 outside=0`, `per1000AvgMs=0.4884`, `per1000P99Ms=1.1438`, `companyIncome=88531.09`, `companyLoss=206203.1`, `companyEventsArrived=419`, `companyEventsRobbed=1`, 12/12 ресурсов |
| Шаг 12, смоук `.test-run` и удаление хука | done | `audit.md:208-213`; `D:\Temp\gw84_final_smoke.log` (`PATCHES applied=30 failed=0`, `v5->v6`, `schemaVersion=6 ... money=0`, `adopt tagged=83 stale=0`); DLL `441344`/`388096` Б без `gw-company`/`COMPANY dev`/`CompanyScenario` |
| Шаг 12, G2-обоснование (без перемера) | done | `audit.md:215-217`: Harmony-патчей не добавлено, лимиты `MaxPendingPairs=16`/`MaxPendingShips=300`/`RealShipBudget=200`/`StationSlotBudget=16` не тронуты (`StrategySim.cs:87-98`) |
| Шаг 12, пост-багхант + `reviewer` + drift-check | done | `reports/INDEX.md:13-17`, `reports/reviewer-final.md:3` (0 blocker/major), настоящий отчёт |
| Шаг 12, доки `Tech_Economy.md` §12, `Tech_Convoys.md` §9, `Tech_Sim.md` §23, `README.md`, `breakdown.md`, `AGENTS.md`, `game-evidence.md` | partly (D1, D2, D3, D4) | `docs/Tech_Economy.md:114-128` (числа совпадают с JSON), `docs/Tech_Sim.md:247-253` (совпадает), `README.md:17`, `specs/020-stage8/breakdown.md:140-146`; нет `AGENTS.md` 8.4, `game-evidence.md`, статуса 8.4, в `Tech_Convoys.md:75,80` устаревшие числа/граница |
| Шаг 12, `install-mod.ps1`, коммит/push, `memory_store`, отчёт владельцу | not done (по порядку ворот, после drift-check) | `git status --short`: 21 изменённый файл + 3 неотслеживаемых, коммит не создан; установка/память в этой роли не запускались |
| Запрет dev-хуков в `src/` | done | поиск `CompanyScenario|gw-company|COMPANY dev|_companyScenario` по `src/`: 0; поиск в `build/mod/*.dll` (ASCII+UTF-16): 0 |
| `GlobalWar.Core` без игровых ссылок | done | `src/GlobalWar.Core/GlobalWar.Core.csproj:1-12` без Reference; `using Cosmoteer/Halfling` в Core: 0 (только комментарии `WorldGenerator.cs:14`, `CombatRules.cs:8`) |
| Схема остаётся v6, 7.x лимиты не тронуты | done | `GlobalWarState.cs:1479` (`CurrentSchemaVersion = 6`); `git diff` не затрагивает `Limits.cs`, `StrategyMaterializationPlanner.cs`, `StationLod.cs`, `StrategyRuntime.cs` в части лимитов; `StrategySim.cs:87-98` |

## Что проверено и что не проверено

- Прочитаны: `plan.md`, `requirements.md`, `audit.md`, `reports/INDEX.md`, `reports/reviewer-final.md`, `breakdown.md:125-150`, `AGENTS.md`, `README.md`, `docs/Tech_Economy.md:108-128`, `docs/Tech_Convoys.md:66-80`, `docs/Tech_Sim.md:243-253`, `mod/strings/{ru,en}.rules:137-141`, весь `git diff` против `397ecc7`, все 6 файлов `src/GlobalWar.Core/Company/`, `Stage84Tests.cs` (по именам всех 25 тестов и тексту первых 280 строк), `StrategyEventText.cs`, `StrategyRuntime.cs` diff, `GlobalWarState.cs` diff, `GlobalWarModeManager.cs` diff, `StrategySim.cs` diff, `Program.cs` diff.
- Запущено: `dotnet test ... --no-build --filter FullyQualifiedName~Stage84Tests` (25/25), `dotnet test ... --no-build --filter FullyQualifiedName~StringsParityTests` (3/3), проверка строк в DLL, сверка чисел `docs/Tech_Economy.md:128`, `docs/Tech_Sim.md:253`, `audit.md:200-206` с `D:\Temp\gw_sim_50h_030.json`, логов `D:\Temp\gw84_company.log`, `D:\Temp\gw84_final_smoke.log`, `D:\Temp\gw84_build.log` (705/705).
- Не запускались: 50 ч `SimHarness` (по заданию), `build.ps1` (пишет в `build/`), полный прогон `dotnet test` без фильтра; `install-mod.ps1`, `git commit`/`push`, `memory_store` (вне роли ревьюера и после ворот).
