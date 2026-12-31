# Экономика стратегического слоя (`GlobalWar.Core/Economy`)

Документ ведётся с итерации 027 (8.1, 31.12.2026). Источник истины: `src/GlobalWar.Core/Economy/`, `StrategyTuning`, `GlobalWarState.cs` (схема v6), `tests/GlobalWar.Tests/EconomyTests.cs`, `specs/020-stage8/8.1-economy-core/`.

## 1. Границы

- Core (`GlobalWar.Core.Economy`): каталог ресурсов, склад станции, производство/рецепты, переработка (salvage), ремонт, верфь-абстракция, цены Q75, месторождения, `EconomyState` в `StrategyState`.
- Не входит в 8.1: UI и команды игрока для станций/торговли (этапы 9/12), физические склады и синхронизация склада материализованной станции с живым кораблём (`StationLod`/`StrategyAdapter` синхронизируют HP/владельца/позицию; склад — 8.7), верфь как деталь (11b), полный цикл фракций/метрики produced/consumed/transported (8.2), конвои 30+ и типы грузов (8.3), компания игрока и деньги (О-6, 8.4), туннели (8.6a/b), якорь (О-14, 8.7).
- Схема сохранения: v6 (`GlobalWarStateCodec.CurrentSchemaVersion = 6`), миграция v5->v6 (`MigrateV5ToV6` + `NormalizeStage8`), старые v1-v5 читаются как раньше (v5 получает пустой `economy`, затем депозиты на все поля мира и дефолты тюнинга).

## 2. Ресурсы (Q68)

`ResourceKind` (12 id — существующие ключи складов/трюмов, новых item id в моде нет) и `ResourceCatalog` (`ResourceDef(Id, Category, BasePrice)`):

| категория Q68 | id | базовая цена |
|---|---|---|
| A, сырьё (RawOre) | `ore` | 4 |
| A, материалы (Material) | `iron` 10, `copper` 12, `carbon` 8, `gold` 25, `tritanium` 30, `sulfur` 9, `uranium` 20, `hyperium` 35 | по таблице |
| B, товары для станций (Goods) | `supplies` | 6 |
| C, боеприпасы/топливо (Military) | `ammo` 8, `fuel` 8 | по таблице |
| D, всё вместе | конвои могут везти любые ключи каталога; разные типы конвоев — 8.3 | — |

- `StrategyInitializer.Goods` (8) и `AsteroidFieldLayout.Ores` (8) совпадают с Material-ключами; `StationStock` = `supplies/ammo/fuel/iron/copper/carbon`; `ore` — руда в трюме Miner-конвоя.
- `StrategyAdapter.cs:307-320` (`CargoMap`/`AmmoResourceIds`) — более широкий список ванильных id (14 + 5 ammo); каталог — намеренное подмножество strategy-слоя. При 8.2 передавать в экономику только известные каталогу ключи: `AddStock`/`TakeStock` для неизвестных id возвращают 0 (fail-closed, ничего не пишут).

## 3. Склад станции (`EconomyRules`, файл `StationEconomy.cs`)

- Склад — `StationRecord.Inventory` (`SortedDictionary<string,float>`); лимиты: `StockCap = StrategyConstants.StationCap = 5000`, `OverflowCap = StationCap * 4 = 20000` (переполнение разгрузкой/добычей).
- Единое округление: `Round3(v) = MathF.Round(v, 3, MidpointRounding.AwayFromZero)`; нечисловые значения трактуются как 0.
- `AddStock(station, resource, amount, cap)`: `amount<=0/NaN` -> 0; `cap = max(cap, current)` (значение выше капа не опускается); запись `Round3(min(cap, current+amount))`; возвращает добавленное.
- `TakeStock(station, resource, amount)`: `req = Round3(max(0, amount))`, `take = min(current, req)`, запись `Round3(current - take)` (всегда `>= 0`); возвращает фактически взятое.
- Политика при жизненном цикле станции (текущее поведение, зафиксировано): захват сохраняет `Inventory` (склад переходит захватчику); разрушенная станция хранит запись склада до восстановления; восстановление через `StationRebuildTicks = 10800` (3 ч) сбрасывает склад в `NewStationInventory()`.
- `GlobalWarStateRules.ValidateStrategy`: склад станции/трюмы — finite и `>= 0` (`ValidCargo`), ключи вне каталога в 8.1 не запрещаются (старые сейвы).

## 4. Производство, ремонт, переработка, верфь

- `ApplyStationProduction(station, tick)` — существующая логика `StrategySim.ProduceStation` без изменения чисел: `supplies/ammo/fuel` + `StationProductionPerTick = 0.02/с`, остальные ключи `StationStock` + `0.01/с` (`*0.5`), кап `max(StationCap, current)`; `LastProductionTick = tick`. `StrategySim.ProduceStation` вызывает её.
- `Recipes` (для 8.2, в тике 8.1 не применяются): `ore-to-iron` (1.0 ore -> 1.0 iron), `iron-to-supplies` (0.01 iron -> 0.005 supplies), `supplies-to-ammo` (0.01 supplies -> 0.005 ammo). `ApplyRecipe(station, recipe, ticks)` атомарен: если входа меньше `InputPerTick * ticks` или в выходе нет места до `OverflowCap`, возвращает 0 и ничего не списывает; иначе списывает вход и добавляет выход, возвращает произведённое (при отказе добавления вход возвращается).
- `RepairStep(station, ship, tuning)` — платный ремонт у станции: +`RepairPerTick = 0.01` `HealthFraction` за тик (1 тик = 1 с; полный ремонт ~100 с, `RepairTicks(hp)`), стоимость `RepairSupplyPerTick = 0.01` `supplies` со склада. Нет `supplies`, станция разрушена, HP=1, нечисловой/NaN `HealthFraction` -> 0 (склад не тратится, здоровье не пишется). `StrategySim.ResupplyAndRepair(home, ships, tuning)` пополняет `supplies/ammo/fuel/energy` как раньше (+2/с до 100) и вызывает `RepairStep` ровно один раз на корабль (прямого `+RepairPerTick` в `ResupplyAndRepairInternal` больше нет). Гейт ухода флота (`avgSupplies >= 99`) не менялся.
- `SalvageShip(ship, station, tuning)` — переработка: возвращает `SalvageFraction = 0.4` от `GetShipCost(Class, Role)` в склад станции (кап `OverflowCap`). В 8.1 чистая функция; вызов при потерях — 8.2.
- Верфь-абстракция (без детали до 11b): `GetShipCost(Class, Role, tuning)` — база `Small`/`Civilian` `{iron 20, copper 10, carbon 5}`, `Medium x4`, `Large x10`, множитель роли `Combat 1.0`, `Escort 0.7`, `Transport 0.6`, `Miner 0.5`; время `ShipyardBuildTicksSmall/Medium/Large = 600/1800/5400 * множитель роли` (мин 1). `TryPlaceOrder(state, station, blueprintId, role, class, tick, tuning, out error)` — станция жива, blueprint не пуст, роль/класс валидны, `NextOrderId < int.MaxValue`, `ReadyTick` насыщается на `long.MaxValue`, ресурсы списываются атомарно (при нехватке склад не меняется); заказ `ShipOrderRecord{Id, StationId, FactionId, BlueprintId, Role, Class, StartTick, ReadyTick}`, `Id = Economy.NextOrderId++`, список отсортирован по `Id`. `AdvanceShipOrders(state, tick)` удаляет и возвращает готовые (`ReadyTick <= tick`) по `Id`; создание корабля — 8.2.

## 5. Цены (Q75, простые)

`PriceTable.Build(state, world, tuning)` -> `stationId -> resource -> цена продажи`, чистая детерминированная функция (без RNG):

```
price = round2(clamp(base * (1 + war + pirate + deficit - surplus), 0.5*base, 1.6*base))
war     = +PriceWarModifier (0.15)   события BattleResolved/BattlePendingReal/RealBattleResolved
                                     в окне PriceEventWindowTicks=3600 тиков и радиусе PriceWarRadiusMeters=60000 м
pirate  = +PricePirateModifier (0.10) пиратский FleetRecord/ConvoyRecord в радиусе PricePirateRadiusMeters=40000 м
deficit = +PriceDeficitModifier (0.15) склад ресурса на станции < 0.5 * PriceTargetStock (500)
surplus = -PriceSurplusModifier (0.10) склад ресурса > 1.5 * PriceTargetStock
```

- `PriceTable.TryGetPrice(table, stationId, resource, out price)`; `BuyPrice(sell) = round2(sell * 1.05)` (спред 5% для 8.4).
- В тике не вызывается (по запросу 8.4/UI). Модификаторы — поля `StrategyTuning`, валидируются `0..1`; при дефолтах сумма модификаторов в `[-0.10, +0.40]`, клампы срабатывают при переопределении (тест).

## 6. Месторождения (`DepositRules`)

- `DepositState { FieldId, Ore, Remaining, LastMinedTick }` — по одной записи на поле астероидов мира (`WorldModel.AsteroidFields`, 34 поля); `Ore` — тип руды поля из `AsteroidFieldLayout.Ores` (`AsteroidFieldRecord.DepositsHint`), fallback `iron`.
- `EnsureDeposits(state, world, tuning)` (вызывается в `StrategyInitializer.Create`, в начале `StrategySim.Tick`, в `NormalizeStage8`): создаёт недостающие записи с `Remaining = DepositMaxOre = 20000`, чинит NaN/негатив/неизвестную руду, клампит `Remaining` сверху до `DepositMaxOre` (при снижении тюнинга), убирает дубли/чужие поля, сортирует по `FieldId`, сортирует `ShipOrders` по `Id` и удаляет null-элементы, правит `NextOrderId`. Битые значения заказов (Id<=0, неизвестная станция, ReadyTick<StartTick) не чинятся, а отклоняются `ValidateEconomy` (fail-closed).
- `MineOre(deposit, requested, tick, tuning)` — `gain = Round3(min(max(0, requested), Remaining))`; `Remaining = max(0, Round3(Remaining - gain))`; `LastMinedTick = tick`; возвращает `gain`.
- `TickDeposits(state, world, tick, tuning)` — после `DepositRegenDelayTicks = 600` тиков простоя `Remaining = Round3(min(DepositMaxOre, Remaining + DepositRegenPerTick = 0.2))`; удаляет записи неизвестных полей.
- Интеграция: `StrategySim.Tick` строит `Dictionary<int, DepositState>` (`BuildIndex`) один раз за тик и передаёт в `TickConvoys`/`TickMiningConvoy`; в `Loading` прирост руды = `MineOre(deposit, MinerRatePerTransport * transports)` (пустое месторождение -> 0, конвой ждёт `MiningMaxTicks = 240` и уходит пустым); в `Unloading` руда (`ore`) зачисляется в склад домашней станции под ключом `deposit.Ore` (раньше всегда `iron`) через `AddStock(..., OverflowCap)`.
- При разрушенной/чужой домашней станции конвой выходит из `TickMiningConvoy`/`TickTradeConvoy` сразу (поведение не менялось, 8.3).

## 7. Схема v6 (`StrategyState.Economy`)

- `EconomyState { Deposits: List<DepositState>, ShipOrders: List<ShipOrderRecord>, NextOrderId }` в `StrategyState.Economy`; `CloneForSave`/`CloneTuning` копируют `Economy` и все новые поля `StrategyTuning` (иначе фоновый сейв терял бы экономику).
- `StrategyTuning` (новые поля, дефолты): `DepositMaxOre=20000`, `DepositRegenPerTick=0.2`, `DepositRegenDelayTicks=600`, `RepairSupplyPerTick=0.01`, `SalvageFraction=0.4`, `PriceWarModifier=0.15`, `PricePirateModifier=0.10`, `PriceDeficitModifier=0.15`, `PriceSurplusModifier=0.10`, `PriceEventWindowTicks=3600`, `PriceWarRadiusMeters=60000`, `PricePirateRadiusMeters=40000`, `PriceTargetStock=500`, `ShipyardBuildTicksSmall=600`, `ShipyardBuildTicksMedium=1800`, `ShipyardBuildTicksLarge=5400`.
- Миграция `MigrateV5ToV6`: `NormalizeStage8Json` (явные `null`/отсутствие `economy`, `deposits`, `shipOrders`, `nextOrderId` -> дефолты) -> `NormalizeStage8` (`DepositRules.EnsureDeposits` + бэкфилл только non-finite/вне диапазона полей тюнинга). `Stage6NullAllowedKeys`/`Stage6NewObjects` не менялись. Лог загрузки: `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=...`.
- `ValidateStrategy` -> `ValidateEconomy`: `Economy` не null; `Remaining` в `EnsureDeposits` клампится к `DepositMaxOre`, `LastMinedTick` ограничен `0..Tick`; `Deposits` не null, строго по `FieldId`, без дублей/null, `FieldId` есть в мире, `Ore` из `AsteroidFieldLayout.Ores`, `Remaining` finite `>= 0`, `LastMinedTick` в `0..Tick`, покрытие всех полей мира; `ShipOrders` не null, строго по `Id`, `Id > 0`, станция/фракция известны, `BlueprintId` не пуст, `Role`/`Class` валидны, `StartTick >= 0`, `ReadyTick >= StartTick`; `NextOrderId > maxId` и `> 0`; `ValidateTuning` проверяет диапазоны новых полей.
- `SimHarness` (`--report`): зеркальная `ValidateEconomy`; ключи `resources` (суммы по 12 ресурсам: склады станций + трюмы конвоев + `ship.Cargo`), `economyDepositOre`, `economyDepositsDepleted`, `economyShipOrders`.

## 8. Замеры 8.1 (31.12.2026)

- `build.ps1`: 650/650 тестов (`EconomyTests` 15 методов), `--quick --determinism`, `--stage7-loop 0.1ч --determinism`, `--observer-zones 0.1ч --determinism` — зелёные. DLL: `GlobalWar.dll` 417792 Б `0C894DC212F4019738F37E67BEA85E4232F86443360A603AF6DA0DCE1D8602D9`, `A_GlobalWarCore.dll` 320512 Б `E4128E8D517A2CCF6242030B3D237CECA0D69557D13BDD306393A8A70B841A06`.
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_027.json`, сид 123456789, радиус 425000): `DETERMINISM ok`, `stateHash=199755aad5b5c19a` (изменился осознанно: новые поля v6, депозиты, ремонт со складом, исправленная ёмкость трюма), `invariants=0`, `negative=0 nan=0 outside=0`, `tickAvgMs=0.1235`, `tickP99Ms=0.2782` (7.8: 0.1129/0.2506). Отчёт: `resources` (ammo/fuel/supplies ~537.8k, iron/copper/carbon ~375k, gold/hyperium/sulfur/tritanium/uranium ~43-44k, ore=0), `economyDepositOre=680000` (34 поля * 20000; регенерация 0.2/тик успевает восстанавливать выработку), `economyDepositsDepleted=0`, `economyShipOrders=0`.
- Смоук `.test-run` (канонический сейв 7.8 = v5, `D:\Temp\gw78_final_smoke.log`): `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded schemaVersion=6`, `PATCHES applied=30 failed=0`, `BOOT ok`, adopt 83/0, ошибок 0 — миграция v5->v6 в игре подтверждена.
- Корректировка по итогам ревью/багханга 8.1: см. `specs/020-stage8/8.1-economy-core/audit.md`.

## 9. Что дальше (8.2+)

- 8.2: интеграция `Recipes` в тик (заводы), `AdvanceShipOrders` -> создание кораблей, `SalvageShip` при потерях, деньги профиля от торговли, метрики produced/consumed/transported/lost/recycled в `--report`, `stationsDestroyed/stationRebuilt`.
- 8.3: конвои 30+, типы грузов Q68, пополнение при гибели, Q74/Q81.
- 8.4: компания игрока (О-6), продажа по `PriceTable`/`BuyPrice`, ручная торговля; 8.5: Q125/Q118; 8.7: физический склад станции/обломки/якорь.
