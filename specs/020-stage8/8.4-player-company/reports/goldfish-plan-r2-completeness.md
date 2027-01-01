# Goldfish плана 8.4, раунд 2 (полнота / швы / тестируемость)

Вердикт: **1 blocker / 2 major / 6 minor**. Все blocker/major раунда 1 (D1, D2-D8, I1-I3, I4-I7, M1-M3, m1-m4, n1-n3) сведены в заголовок раунда 3 и шаги плана; новые дефекты внесены самими поправками раунда 3 (G-m4, D-tests). База `397ecc7`, `git status --short` = только `?? specs/020-stage8/8.4-player-company/`, кода нет.

## Blocker
- **blocker `plan.md:58,129`; `GlobalWarState.cs:99-101`** — `StrategyInitializer` всегда ставит `Company.Money=100000`, а новая проверка `ValidateState` требует `Company.Money==0` для non-Main; `CreateNew(..., Observer/DevShow)` упадёт с `ArgumentException("Invalid new game state")` (и тесты `Iteration016Tests.cs:399,442`, `GlobalWarStateTests.cs:62,195`). Фикс: в `CreateNew` до `ValidateState` ставить `Company.Money = playMode == Main ? DefaultStartingMoney : 0` (или передать `playMode` в `StrategyInitializer.Create`).

## Major
- **major `plan.md:131`; `GlobalWarState.cs:1032,1062,1091`** — `NormalizeStage8(StrategyState, WorldModel)` не знает `PlayMode`; бэкфилл `CompanyStartMoney` при v5->v6 миграции канонического Observer-сейва даст `Company.Money=100000` и `ValidateState` отклонит загрузку (смоук `.test-run` не пройдёт). Фикс: в `MigrateV5ToV6` после `NormalizeStage8` выставить `Company.Money` по `root["playMode"]` (или добавить опциональный `playMode` в `NormalizeStage8`).
- **major `plan.md:171-174`; `GlobalWar.Tests.csproj:15-22`** — тесты 18 (команда вне `Update`, 60 тиков за `Update`) и 20 (MP-гейт) неисполнимы: проект тестов линкует только 4 файла мода и не имеет `GameRoot`/`StrategyRuntime`, а логика применена прямо в `StrategyRuntime.cs:119,123`. Фикс: вынести дельту команды и multi-tick baseline в game-free `CompanyMoneyRules` (int) и тестировать её; MP-гейт оставить кодовой/игровой проверкой.

## Minor
- **minor `plan.md:38` vs `plan.md:86`** — в §4 `UnloadCompanyCargo` нет guard `ctx.CompanyActive`, поэтому в Observer/DevShow начислит `Money`/`Income`/`ConvoysArrived` после обнуления; добавить guard как в шаге 4.
- **minor `plan.md:41`; `audit.md:64` vs `plan.md:118`** — противоречие источника денег: «`Company.Money = State.Profile.Money` при `Bind`/`OnGameStarting`» и «адопция в `Bind`» против `PlayerState.Money` в `OnGameStarting`/`Update` (D9); привести текст к шагу 7.
- **minor `plan.md:19,123`** — `SyncCompanyMoneyFromPlayer` не существует в коде; реальные точки — `GlobalWarModeManager.SyncProfileFromGame` (`GlobalWarModeManager.cs:426`) и адопция в `StrategyRuntime.Update`.
- **minor `plan.md:179` vs `plan.md:21`** — «(или счётчики `ConvoysArrived/Lost/Robbed`)» ослабляет жёсткий гейт DoD из заголовка раунда 3; заменить «или» на «и» для счётчиков, инкрементальные события оставить в отчёте.
- **minor `plan.md:89,93`** — невычищенный черновик (`fraction?..`, `world/цены`, отвергнутый вариант Q75 для убытка) противоречит итоговому решению `BasePrice`; удалить черновик, оставить итоговую формулу.
- **minor `plan.md:170` vs `plan.md:98`** — тест 17 утверждает равенство `companyEventsRobbed` и `Company.ConvoysRobbed`, но при гибели конвоя от B событие `ConvoyRobbed` эмитится без `ConvoysRobbed++`; в тесте исключить гибель либо проверять счётчики раздельно.

## Тесты и проверки
- Не хватает исполнимых проверок money-синхронизации вне `Update` / 60 тиков / MP-гейта (major выше); `--determinism` с `CompanyAutoTick` прикрыт гейтом 50 ч (`plan.md:179`), а не юнит-тестом.
- Запускал только чтение исходников, `git status`, `git log -1` (`397ecc7`); сборку, тесты и 50 ч не запускал (read-only ревью плана, код не менялся).
