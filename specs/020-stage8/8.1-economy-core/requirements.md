# 8.1. Экономическая модель и станции игрока (итерация 027): требования

Дата: 31.12.2026. База: коммит `6b2d6d8` (разбивка этапа 8; этап 7 закрыт, 635/635 тестов, схема v5, 50 ч `39921e73e217bc60`).

## Запрос владельца (дословно)

- `specs/020-stage8/breakdown.md:64-82` (8.1): «Core-фундамент экономики: станции-склады, ресурсы, производство/переработка, ремонт, цены, месторождения; связь со стратегическими записями `StationRecord`.»
- Задача 1 (`docs/plans/roadmap.md:192`): «Реальные станции у игрока (ядро в `src/GlobalWar.Core/Economy/Station*.cs`, записи; физика/UI — по границе выше): склады, производство/переработка, ремонт, цены, ресурсы; связь со стратегическими записями. Рудные астероиды-месторождения (владелец 26.12.2026): твёрдые тела в разы крупнее обычных с залежами руды, добыча/истощение/возобновление (спавн-прототип в 7.6, экономика и добыча здесь).»
- Задача 2 (`docs/plans/roadmap.md:193`, часть): «цены простые, меняются от событий (Q75)»; «50 ч в `SimHarness` без NaN/отрицательных (кроме оговорённого долга)».
- Q68 (`docs/Cosmoteer_Global_War_Vision_v1.md:147`): «**Груз:** все категории (ресурсы, товары, боеприпасы и топливо), разные типы конвоев (вопрос 68, дефолт D). Экономика простая: «ценный груз», влияющий на фракцию.»
- Q75 (`docs/Cosmoteer_Global_War_Vision_v1.md:35`, `:155`): «Полноценной экономики «спрос и предложение»: цены простые, меняются от событий (вопрос 75, дефолт B).» / «**Цены:** простые, чуть меняются от событий (вопрос 75, дефолт B).»
- Границы (`specs/020-stage8/breakdown.md:72-78`): «физика/UI станций - этапы 9/12; Core-экономика - здесь»; «абстракция верфи без физической детали (11b) - зафиксировать границу; цены не должны ломать старые сейвы (миграция); UI/команды покупки/продажи - этап 9/12; физические склады - 8.7».

## Что уже есть (проверено по исходникам)

- `StationRecord` (`src/GlobalWar.Core/Strategy/StrategyRecords.cs:105-125`): `Id`, `StrategicPointId`, `Kind`, `FactionId`, `Position`, `RadiusMeters`, `Health`, `Inventory` (`SortedDictionary<string,float>`), `LastProductionTick`, `Defense`, `DestroyedAtTick`, `CaptureImmuneUntilTick`, `IsMaterialized`.
- Стартовый склад: `StrategyInitializer.NewStationInventory()` — `StationStock` (`supplies/ammo/fuel/iron/copper/carbon`) по 1000 и остальные `Goods` (`gold/tritanium/sulfur/uranium/hyperium`) по 200. `Goods` — 8 товаров; `AsteroidFieldLayout.Ores` — те же 8. Ключ `ore` — руда в трюме Miner-конвоя.
- `StrategySim.cs`: `ProduceStation` (`:241-256`: `supplies/ammo/fuel` `StationProductionPerTick=0.02`, прочие `0.01`, кап `StationCap=5000`, не опускает выше капа); `TickMiningConvoy` (`:489-564`: `MinerRatePerTransport=0.5`, `MinerCapacityPerTransport=200`, `MiningMaxTicks=240`, разгрузка переводит `ore` в `iron` на станции с капом `StationCap*4=20000`); `LoadCargo`/`LoadGood`/`UnloadCargo` (`:566-612`); `ResupplyAndRepairInternal` (`:2141-2155`: `RepairPerTick=0.01` без расхода склада); `TickStations`/`TickConvoys`/`Tick` (`:123-200`); `StrategyTuning` (переопределения в state); `StrategyConstants` (`:58-102`).
- Мир: `AsteroidFieldRecord` (`WorldModel.cs`: `Id`, `Position`, `RadiusMeters`, `DepositsHint`, `FactionId`) — 34 поля; `WorldGenerator` — 3 пары туннелей-данных, 120 стратегических точек.
- Схема: `GlobalWarStateCodec.CurrentSchemaVersion = 5` (`src/CosmoteerGlobalWar/GlobalWarState.cs:971`), миграции `MigrateV1ToV2..V4ToV5` (`:718-721`), шаблон `MigrateV3ToV4` + `NormalizeStage6` (`:745-895`); `ValidateState`/`ValidateStrategy` (`:117-350`), `ValidCargo` (finite/>=0); `GlobalWarModeManager.cs:84-109` (логи `STATE migrated`, `MODE loaded`).
- `SimHarness` (`tests/GlobalWar.SimHarness/Program.cs`): `--hours/--seed/--radius/--determinism/--report`, `Validate`, отчёт-словарь (без секции ресурсов); `build.ps1` гоняет xUnit + `--quick --determinism` + `--stage7-loop 0.1ч` + `--observer-zones 0.1ч`.
- Полноценной экономики нет: нет `src/GlobalWar.Core/Economy/`, цен, денег в экономике станций, истощения месторождений, производства/переработки/верфи, ремонта с расходом склада.

## Объём 8.1 (что делаем)

1. `src/GlobalWar.Core/Economy/`: каталог ресурсов (все категории Q68 на существующих ключах), склад с лимитами/округлением, производственные цепочки/рецепты, переработка (salvage), ремонт (стоимость/время/HP), верфь-абстракция (заказ/стоимость/время постройки корабля), месторождения (запасы/истощение/возобновление).
2. `PriceTable`: простые цены (база + детерминированные модификаторы от событий Q75: война, пиратство, дефицит/избыток), без случайности.
3. Интеграция в `StrategySim`: добыча расходует запас месторождения и возобновляется; ремонт на станции расходует склад; существующие `ProduceStation`/`StationCap`/`RepairPerTick`/`TickMiningConvoy`/`LoadCargo`/`UnloadCargo` переиспользуются (не дублируются).
4. Схема v6: `StrategyState.Economy` (`Deposits`, `ShipOrders`, `NextOrderId`), миграция v5->v6 с `NormalizeStage8`, `ValidateState`/`ValidateStrategy`, roundtrip.
5. `tests/GlobalWar.Tests/EconomyTests.cs`; `SimHarness`: валидация экономики, секция `resources` в `--report`; 50 ч без NaN/<0/нарушений.
6. Доки: `docs/Tech_Economy.md`, `docs/Tech_Sim.md` §20, статус `breakdown.md` 8.1.

## DoD (из breakdown.md:80)

- юнит-тесты экономики зелёные;
- `SimHarness` 50 ч без NaN/<0 и без падений валидации (метрики ресурсов выводятся в отчёт `--report`);
- схема v6 с миграцией и roundtrip;
- `PriceTable`/месторождения/ремонт/верфь-абстракция реализованы в Core;
- `reviewer` + drift-check; коммит/push; `install-mod.ps1` (мод меняется: кодек/миграция в `CosmoteerGlobalWar`).

## Не входит (границы)

- UI/команды покупки/продажи и станций игрока — этапы 9/12.
- Физический слой станций/складов, обломки как объекты мира, якорь — 8.7.
- Верфь как физическая деталь — 11b (здесь только абстракция Core).
- Полный цикл производства фракций/метрики produced/consumed/transported — 8.2; конвои 30+ и Q68-типы — 8.3; компания игрока/деньги — 8.4.
- Полноценные спрос/предложение (Q75 вариант C) не делать.
