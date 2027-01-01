# Goldfish план 8.5, раунд 2: сверка с исходником

Вердикт: **no blocker/major**. Пять проверенных blocker/major разобраны в правках раунда 2 и исполняемы против исходника.

## Проверено
- G1/F2 (`plan.md:6,103,121,156`): `WarState.cs:448-454` при конверсии в пиратов сбрасывает `HasSuperEngine=false; TripStartTick=0`; `ValidateStrategy` (`GlobalWarState.cs:336-338`) допускает флаг только для коалиций 0/1 и компании; pinned-конвой (`WarState.cs:437-446`) сохраняет FactionId 0/1, поэтому валидация сейва после капитуляции не ломается.
- G2/F1 (`plan.md:7,102`; `requirements.md:72`): `ConvoyRules.cs:30` `Chance(seed,tick,a,b,salt,probability)` = 6 аргументов; вызов `ConvoyCycle.cs:221` совпадает.
- G3/F3 (`plan.md:9,129,133`): `StrategyRuntime.cs:527` `AdoptCompanyMoneyBeforeTick` и `:270-283` `ApplyCompanyMoneyToPlayer`; ввод денег `TrySetMainMoneyForDev` до 527 с `_companyMoneyBaseline = amount` убирает повторный доход 100000, а сценарий проверяет `COMPANY op=... amount=/owned=/superEngine=`, не абсолютный кошелёк (`ApplyPlayerMoneyFromEconomy`, `StrategyRuntime.cs:178-236`, меняет его каждый тик).
- F4 (`plan.md:8,35,78,82`): `[1, 10_000_000]` в `ValidateTuning`, finite-проверки `cost`/`revenue`/`SuperEngineSpend`/`Income` до мутаций; `StationMarket.cs:277-302,344-363` реализует то же.
- G7 (`plan.md:10,115`): жёсткие пороги 50 ч совпадают с `requirements.md:93`; 8.3/8.4-метрики фиксируются числами и сверяются с 8.4-прогоном, не подгоняются под x2.
- Сигнатуры/вызовы шагов 1-10: `ConvoyRoutes.IsLiveStation` (`ConvoyRoutes.cs:41`), `CompanyRules.FindStation/IsAllowedStation/FindConvoy` (`:36-61`), `CompanyAutoTick` (`:291-369`), `TryExecuteCompanyCommand` (`StrategyRuntime.cs:290`) с `COMPANY op=` (`:338-342`) и отдельной `COMPANY market` (`:344-347`), 3 сайта `ConsumeTripSupplies` (`StrategySim.cs:642,646,877`) и 4 скорости (`:694,734,880,914`), `StrategyHash.Compute` (`StrategyHash.cs:35`), `SimHarness/Program.cs:354-430,1322-1450` (MARKET/Validate/DETERMINISM/report), `Tech_Convoys.md:77` (§10 занят, 8.5 = §11). Противоречий с планом нет.

## Minor/nit
- minor `plan.md:73-74,157` / `StationMarket.cs:236-245`: для мёртвой станции goods получают `not-allowed`, а `super_engine` — `no-station` из `SellsSuperEngine` (`StationMarket.cs:155-159`), при этом G8 и тест 17 требуют `not-allowed` у всех офферов. Фикс: в `Build` при `!usable` перезаписывать `Reason = "not-allowed"` или уточнить ожидание теста 17.
- nit: `reports/goldfish-plan-integration.md` и `goldfish-plan-correctness.md` отсутствуют на диске; сверка шла по триажу `audit.md:40-67` и исходнику.

Не проверено: сборка и тесты не запускались (по заданию).
