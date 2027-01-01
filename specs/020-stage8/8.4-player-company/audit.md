# 8.4 (итерация 030) - аудит находок

Дата: 01.01.2027. База: `397ecc7`. Здесь триаж отчётов багханта старых швов и Goldfish плана: каждая находка сверена с исходником; `подтверждено` идёт в план/код, `отложено/отклонено` с причиной.

## Багхант старых швов

### `reports/bughunt-old-money.md` (деньги/профиль)

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| M1 | major | подтверждено: `StrategySim.cs:766-790` `ReturnAbortedCargo` возвращает весь `TripCost` из `TradeCost` до возврата груза; overflow пишется в `RecordLost`, но не уменьшает возврат | фикс в 8.4: возврат = `TripCost - стоимость потерянного overflow по Q75-цене From` (положительный остаток), кламп >= 0; для конвоя компании ветка не вызывается (груз остаётся на борту, `TripCost=0`); тест со полным складом From |
| Q1 | quickwin | отклонено (не баг): отрицательный `pendingCost` - реальный возврат (Q81 abort), который зачитывается против будущих расходов; снэп как у `rev/spend` съел бы дробный возврат. `pending` сходится к 0, т.к. baseline двигается только на применённую дельту | без правки; комментарий в коде |
| m3 | minor | подтверждено: `StrategyRuntime.cs:205-206,231-232` отрицательный `PlayerState.Money` уходит в `Profile.Money` и валит `ValidateState`; `ApplyPlayerMoneyFromEconomy` стартует с отрицательного `money` | фикс в 8.4 (эта же функция): `money = Math.Max(0, ps.Money)`, `ps.Money = money`; `Profile.Money` всегда >= 0 |
| m4 | minor | подтверждено: `GlobalWarModeManager.cs:357-373` при исключении в `_strategy.Update` `_cachedMoney = State.Profile.Money` пропускается | фикс: обновление `_cachedMoney` в `finally` блока `Update` (клэмп >= 0) |
| m5 | minor | не проверено (гипотеза MP: `PlayerState` по `LocalPlayerIndex` vs `Metadata.PlayerIndex` в `SpawnStarterShip`) | отложено (MP - этап 13; в 8.4 деньги Main идут через `LocalPlayerIndex`, как 8.2) |
| m6 | minor | подтверждено: `GlobalWarModeManager.cs:450-451` `SyncProfileFromGame` копирует отрицательный `playerState.Money` без клэмпа | фикс: `Math.Max(0, playerState.Money)` для `Profile.Money`/`_cachedMoney` (сам `PlayerState.Money` в Main не трогаем) |

### `reports/bughunt-old-runtime-convoy.md` (конвои/бой/демат)

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| M1 | major | подтверждено по коду (`ConvoyRaidRules.cs:70-93`: атакующий ищется только среди пиратских флотов), но по дизайну О-6: пираты грабят (алерт находит пиратский флот), атака B алертов через `ApplyRaid` не идёт | для B алерт создаётся явно в `TickContacts`/`ResolveRealBattle` с позицией атакующего (конвой-компании vs враждебный не-пират); `ApplyRaid` не меняем |
| M2 | major | отклонено по требованиям: О-6 «плохой конвой грабят или уничтожают» - грабят пираты (Q74), вражеская B даёт бой/потери/гибель конвоя (остаток груза списывается в `OnConvoyDestroyed`); грабежа B нет | без правки гейта `RollBattleRobbery`; зафиксировать в `Tech_Economy.md`/`Tech_Convoys.md` |
| M3 | major | подтверждено: `ConvoyCycle.cs:44-50` `TryOrderConvoys` считает все конвои фракции, включая будущие конвои компании (подавляют заказы NPC A) | фикс: пропуск `c.IsPlayerCompany` в `live`/`mining` |
| M4 | major | подтверждено: `StrategySim.cs:960-976` `UnloadCargo` пишет в `TradeRevenue` любой конвой фракции; для компании нужен отдельный путь | фикс: `UnloadCompanyCargo` (деньги/`Income`/`ConvoyArrived`/событие в `Company`, `TradeRevenue` не трогать) |
| M5 | major | подтверждено: `WarState.cs:432-459` `ConvertToPirates` конвертирует непривязанные конвои проигравшей коалиции, включая конвои компании | фикс: `if (convoy.IsPlayerCompany) continue;` (компания не капитулирует; её конвои живут в песочнице после капитуляции A/B, станции - по предикату компании) |
| M6 | major | подтверждено по коду (`ConvoyRoutes.cs:57-62,101-108`: Q81-угроза только пиратские флоты/бои), но это контракт 8.3 (Q81 про пиратов); B атакует через контакты/алерты, не через Q81-маршрутизацию; включение B в threat-кэш изменило бы 8.3-метрики NPC | отложено/по дизайну: Q81 = пираты; B - контакты/алерты/потери; зафиксировать в `Tech_Convoys.md` |
| m7 | minor | подтверждено: `StrategySim.cs:1892-1920` `RetargetStationReferences` перенаправляет `From/To` любого конвоя на станции `ownerFaction`, для конвоя компании это может дать чужую/враждебную станцию | фикс: для `convoy.IsPlayerCompany` пропустить retarget `From/To` (конвейер компании сам чинит конечные точки через предикат компании/`PlanTrip`); чистка `Route` от потерянной станции остаётся; поведение pinned NPC не трогаем |
| m8 | minor | следствие M2: для пиратов `piratesWon` корректен | без правки |
| m9 | minor | подтверждено: `ConvoyRaidRules.cs:137-154` `OnConvoyDestroyed` пишет только в `Economy` | фикс: дополнительно `Company.CargoLostUnits/CargoLostValue` (BasePrice), `Economy`-метрики мира остаются |
| m10 | minor | подтверждено: поля `IsPlayerCompany` нет | план, шаг 1 |
| Q11 | quickwin | подтверждено: нет видов событий | план: `ConvoyRobbed=16`, `ConvoyArrived=17` (вид `ConvoyDestroyed` из breakdown не нужен: гибель конвоя компании = `ConvoyRobbed` с `cause=lost`) |
| m12 | minor | проверено: `TickAlerts` (`ConvoyCycle.cs:224-289`) использует `ConvoyId/FactionId/Position/AttackerPosition`, `PirateFleetId` не читает | отдельный `ConvoyAlert` для B с позицией атакующего достаточен |
| m13 | minor | подтверждено: `StrategySim.cs:2333-2340` (и 1326-1332) алерты только для пиратов | фикс: для конвоя компании в `ResolveRealBattle` и `TickContacts` добавлять `ConvoyAlert` при атаке враждебной фракции (в т.ч. B и пираты, если `RollBattleRobbery` не сработал); дедуп по `ConvoyId` в `TickAlerts` уже есть |

### `reports/bughunt-old-schema.md` (схема/миграция/события)

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| M1 | major | подтверждено: ручные `CloneForSave`/`CloneTuning` без новых полей потеряют `Company`/`IsPlayerCompany`/тюнинг на фоновом сохранении | план, шаг 8: `CloneCompany`, `IsPlayerCompany`, 5 полей `CloneTuning`; тест клона и хэша |
| M2 | major | подтверждено: `StrategyEventText.KindSuffix/Format` без новых видов | план, шаг 10: явные `case` для всех видов, строки с `{0},{1}` |
| M3 | major | подтверждено: `NormalizeStage8`/`NormalizeEconomyV6` не чинят новые поля `Company`/тюнинга | план, шаг 8: `NormalizeStage8(strategy, world, bool isMain = true)` бэкфиллит `Company = new CompanyState { Money = isMain ? tuning.CompanyStartMoney : 0 }` и невалидный тюнинг (`MigrateV5ToV6` берёт `isMain` из `root["playMode"]`); старый v6 без поля получает дефолт STJ (`Company.Money=0`, не подарок денег; Main-runtime адоптирует `PlayerState.Money`, `StrategyInitializer.Create` ставит `CompanyStartMoney`, `CreateNew` для non-Main обнуляет до `ValidateState`); явный `null` - fail-closed валидацией |
| M4 | major | подтверждено: нет валидации `Company`/конвоя компании/нового тюнинга | план, шаг 8 + `SimHarness.Validate` |
| m5 | minor | отклонено (не баг): `NextOrderId` чинится в `StationEconomy.cs:391-401` при создании заказа; в `EnsureEconomy` его нет намеренно (контейнер `ShipOrders` чинится при использовании) | без правки |
| m6 | minor | подтверждено: строк нет | план, шаг 10 |
| m7 | minor | проверено по плану: компания при Q81 abort ставит `Aborted=true` + `State=Returning`, по прибытии `Aborted=false` до `Loading` - условие `ValidateStrategy` (`Aborted && State != Returning` -> ошибка) выполняется | выровнять реализацию по этому порядку, тест Q81 компании |
| nit 8 | nit | подтверждено: `KindSuffix` покрывает 6 видов явно, остальные через `ToString` | сделать явными все виды |

## Goldfish плана (3 линзы)

Отчёты `goldfish-plan-*.md` - см. `reports/INDEX.md`; триаж сюда по мере сведения (раунд 1 -> раунд 2 плана).

### `reports/goldfish-plan-completeness.md` (3 major / 4 minor / 3 nit)

| # | Severity | Вердикт | Действие (раунд 2) |
|---|---|---|---|
| M1 | major | подтверждено: `ConvoyRules.CreateConvoyRecord` сигнатура `(state, station, kind, comp, rngSeed)` и ставит кораблям/чертежам `station.FactionId` (`ConvoyRules.cs:57-64,98-118`); `From` фракций 3/4/5 дал бы чужие корабли и `PlayerIndex` (`StrategyAdapter.cs:458,474`) | overload/параметры `factionId`, `transportBlueprintId`, `escortBlueprintId`: `CreateConvoyRecord(state, station, kind, comp, rngSeed, factionId, transportBlueprintId, escortBlueprintId)` - корабли и чертежи `CoalitionA`, `FactionId=A`, явные чертежи игрока применяются (иначе `Pick`/`PickEscort`); для company `rngSeed=SplitMix64(seed^tick^fromId^salt)`; тест `PlayerIndex` для `From` 3/4/5 и явных чертежей |
| M2 | major | подтверждено: `OnGameStarting` -> `SyncProfileFromGame` перезаписывает `Profile.Money = PlayerState.Money` (`GlobalWarModeManager.cs:318,450`), в Observer-сейве 0 | dev-хук в `.test-run` ставит `PlayMode=Main` и `Game.GetPlayerState(LocalPlayerIndex, deterministic:true).Money=100000` до синхронизации (не только `Profile.Money`); убрать «выбрать способ по формату» |
| M3 | major | подтверждено: `EventCapacity=256` (`StrategySim.cs:98,2527`), окно не стабильно | `companyEventsArrived/Robbed` считать инкрементально по `lastEventId` (как `eventsTotal`, `Program.cs:210-229`); жёсткий гейт - счётчики `Company.ConvoysArrived/Lost/Robbed`; 512 -> 256 |
| m1 | minor | подтверждено: нет единого списка кодов ошибок для шагов 40/45/78/80/82 | перечислить полный набор в шаге 1/40 (`bad-blueprint`, `bad-cargo`, `no-stock`, `no-space`, `no-money`, `bad-amount`, `unknown-resource`, `no-station`, `not-allowed`, `too-far`, `no-cargo`, `same-station`, `dest-full`, `no-endpoints`...) и ссылаться на него |
| m2 | minor | подтверждено: `ConvoySpeed=80f` (`StrategySim.cs:102`), далёкая пара = десятки минут | сценарий: пара станций <=10-20 км (125-250 тиков), x4, диапазон тиков зафиксировать |
| m3 | minor | подтверждено: товары `AutoCargo` зависят от `convoy.Id`, назначаемого в `TryAssembleConvoy` | `CompanyAutoTick` считает товары от `state.NextConvoyId` (или To перепланируется в `PlanTrip`) |
| m4 | minor | подтверждено: `ValidateState` требует `Profile.Money==0` для non-Main (`GlobalWarState.cs:168-171`) | зеркало `Company.Money==0` для non-Main; v5-миграция для non-Main бэкфиллит `Company.Money=0` (иначе канонический Observer-сейв не пройдёт валидацию), для Main - `tuning.CompanyStartMoney` |
| n1 | nit | подтверждено: `Bind` зовётся в конструкторе (`LoadOrCreate`, `GlobalWarModeManager.cs:58,106`), `FinishInitNewGame` не зовёт `_strategy.OnGameStarting` | записать порядок по факту (раунд 2/4): адопция `Company.Money` из `PlayerState.Money` и сброс baseline - в `OnGameStarting`/`ResetMoneyBaselines` (не в `Bind`); `GlobalWarModeManager.OnGameStarting`: `SyncProfileFromGame` -> `ForceObserverEconomy` -> `_strategy.OnGameStarting`; в `Update` - адопция до цикла тиков |
| n2 | nit | подтверждено: `KindSuffix` default -> `ToString()`, `WarMapGui.cs:1546` | явные `case` оставить (без вреда) |
| n3 | nit | подтверждено | тест 15 разделить (события/строки и шафл), тест 2 - ассерт переполнения трюма |
| add | тесты | подтверждено | сквозной тест инкрементального счётчика событий компании; тест `PlayerIndex` корабля компании при `From` 3/4/5 |

### `reports/goldfish-plan-integration.md` (3 major / 4 minor)

| # | Severity | Вердикт | Действие (раунд 2) |
|---|---|---|---|
| I1 | major | подтверждено: `ConvoyRules.cs:98-118` ставит `ShipRecord.FactionId = station.FactionId`, чертежи из `BlueprintFactionFor(station.FactionId)` (`ConvoyRules.cs:57-64`), `StrategyAdapter.cs:458,474,606`; при `From` 3/4/5/1 корабли чужой фракции, а `WarState.cs:486-491` после капитуляции обратит их в пиратов | параметр `int factionId` в `CreateConvoyRecord`/`CreateShips` (у компании `CoalitionA`: корабли, чертежи, `FactionId` конвоя), `SimHarness`-авто берёт станции A; тест materialized-конвоя компании с `From` 3/4/5: `PlayerIndex`/`BlueprintFaction`, реальный бой с B (не пираты) |
| I2 | major | подтверждено: `TryExecuteCompanyCommand` вне `Update` меняет только `Company.Money`; следующий `SyncCompanyMoneyFromPlayer` перезапишет его из устаревшего `PlayerState.Money`; `GetIntegrityHash` кэширует по `_strategy.LiveRevision` (`GlobalWarModeManager.cs:471-486`) | в `TryExecuteCompanyCommand` сразу применять дельту к `PlayerState.Money`/`Profile.Money` через `CompanyMoneyRules.ApplyCompanyDelta`, выставлять `Company.Money = ps.Money` и `_liveRevision++`; тест «команда вне `Update` + внешняя дельта денег» |
| I3 | major | подтверждено: `Program.cs:329-344` второй прогон `--determinism` зовёт только `StrategySim.Tick(second, ctx2)` | `CompanyAutoTick` в обоих циклах `--determinism`; `CountFactionConvoys`/`convoysA/B` фильтруют `!IsPlayerCompany` |
| I4 | minor | подтверждено: `StrategySim.cs:606-618` в `Loading` `ConsumeTripSupplies` вызывается до `LoadCargo` | для компании: `LoadCompanyCargo` (bool) до `ConsumeTripSupplies`; топливо/снабжение списываются только при успешной загрузке; тест нулевых денег/склада (`Consumed` не растёт) |
| I5 | minor | подтверждено: текст шага 5 «единая точка `NotifyShipsLost` покрывает автобой» противоречит поправке раунда 2 | привести шаг 5 к фактической схеме: `ShipsLost`/`ShipLostValue` в `NotifyShipsLost` и в `TickContacts` (снимок `Ships` до `AutoBattle.Resolve`, вычитание id после); `ConvoysLost++` в точках удаления конвоя из `state.Convoys` |
| I6 | minor | подтверждено: реальные сигнатуры `ConvoyRules.CreateConvoyRecord(state, station, kind, comp, rngSeed)`, `BlueprintCatalog.PickForRole(int factionId, ShipRole role, ulong seed)`, `EconomyRules.GetShipCost(ShipClass, ShipRole, StrategyTuning)`, `ReturnAbortedCargo` (не `RefundAbortedTrip`), `ResolveRealBattle(state, world, kindA, idA, kindB, idB, winnerFaction, tick, lostA, lostB, factionA, factionB, alerts)` (13 арг.) | привести сигнатуры в шагах 3/4/5 к исходнику |
| I7 | minor | подтверждено: `StrategyRuntime.cs:421-447` - цикл до 60 тиков за кадр, `ApplyPlayerMoneyFromEconomy` после цикла; порядок для компании и кламп `Company.Money >= 0` в плане не описаны | адопция `PlayerState.Money` до цикла, дельта компании применяется один раз после цикла (`Company.Money` клампится `>= 0` в операциях компании); тест 60 тиков за один `Update` с NPC+компанейскими потоками |
| G2 | проверка | подтверждено линзой: `StrategyRuntime` меняет только деньги/команды, новых Harmony-патчей и правок кадра/материализации нет | G2 не требуется; обоснование продублировать в отчёте после диффа |

### `reports/goldfish-plan-design.md` (1 blocker / 7 major / 2 minor)

| # | Severity | Вердикт | Действие (раунд 2) |
|---|---|---|---|
| D1 | blocker | подтверждено: слепой `AdoptFromPlayer(Company.Money, ps.Money)` в начале `Update` стирает изменения `Company.Money` вне тика, если команда не обновила `ps.Money` | закрыто поправкой I2: команда сразу применяет дельту к `ps.Money`/`Profile.Money` и ставит `Company.Money = ps.Money`, `_liveRevision++`; адопция до цикла `Company.Money = clamp(ps.Money)` (`ps.Money` - источник истины, все пути команд пишут в него); регресс-тест «команда вне `Update` + внешняя дельта денег» |
| D2 | major | подтверждено: `StrategySim.cs:1322-1324` абстрактный автобой (`AutoBattle.Resolve`) не зовёт `NotifyShipsLost` | уже в поправках раунда 2 (`audit.md` старый шов): `CompanyRules.RecordCompanyShipLosses` из `NotifyShipsLost` и из `TickContacts` (снимок `Ships` до `AutoBattle.Resolve`, по `result.LostShips`); шаг 5 привести к этому тексту |
| D3 | major | подтверждено: фабрика красит корабли фракцией/чертежами станции; `WarState.ConvertToPirates` два цикла (`446-449` и `486-491`) | закрыто G-M1/I1 (`factionId: CoalitionA`) + `if (convoy.IsPlayerCompany) continue;` в начале цикла конвоев `ConvertToPirates` (покрывает оба цикла и retarget); тесты `From` 3/4/5/B + `ConvertToPirates` |
| D4 | major | подтверждено: `TryManualSell` с `convoyId==0` со склада любой `IsAllowedStation` (0,3,4,5, B после капитуляции) = faucet чужих складов | источник «склад станции» только `station.FactionId == FactionModel.CoalitionA`, иначе `not-allowed`; из груза конвоя - любая допустимая станция; тест 9 |
| D5 | major | подтверждено: в MP у каждого пира `Main`, `Update` выходит рано (`StrategyRuntime.cs:365-369`), `IntegrityHash` включает `StrategyHash` с `Company` | `TryExecuteCompanyCommand`: `not-main` при `game.NetManager != null && game.NetManager.IsMultiplayer`; адопт денег компании только SP/Main; тест MP-гейта |
| D6 | major | подтверждено: в Observer/DevShow `StrategySim.Tick` идёт, обнуление `Company.Money` только до тика; сохранённый сейв с конвоями компании начислит доход после обнуления | `StrategyTickContext.CompanyActive` (default true; runtime ставит `state.PlayMode == Main && !MP`): в non-Main `LoadCompanyCargo`/`UnloadCompanyCargo` не начисляют деньги/`Income` (разгрузка: груз очищается, переход `Returning`, без дохода; загрузка при `Company.Money==0` - остаётся в `Loading`), команды `not-main`; `ForceObserverEconomy` и `Update` non-Main обнуляют `Company.Money` после тика тоже; тест non-Main-загрузки с конвоем |
| D7 | major | подтверждено: `Program.cs:335-338` второй проход `--determinism` без `CompanyAutoTick` | = I3, закрыто (оба цикла) |
| D8 | major | подтверждено: сигнатуры; `TakeStock` (`StationEconomy.cs:160-177`) берёт частично, проверка «не превышать Inventory» до мутаций не защищает | план: `CreateConvoyRecord(state, station, kind, comp, rngSeed, factionId)` сам инкрементит `NextConvoyId`/`NextShipId`, вставка `ConvoyRules.InsertConvoySorted`; `GetShipCost(ShipClass, ShipRole, StrategyTuning)`; до мутаций `Inventory[key] >= Round3(amount)` иначе `no-stock`, `free = OverflowCap - current >= qty` иначе `dest-full`/`no-space` |
| D9 | minor | подтверждено: `Bind` в конструкторе (`:58,106`), `OnGameStarting` (`:327`) -> `SyncProfileFromGame` -> `ForceObserverEconomy` -> `_strategy.OnGameStarting` -> `ResetMoneyBaselines` | адопт `Company.Money` и сброс `_companyMoneyBaseline` - в `OnGameStarting`/`ResetMoneyBaselines` (не в `Bind`); порядок записать по факту |
| D10 | minor | подтверждено: `amount < 0.0005` проходит `> 0`, но `Round3`=0 -> `paid>=1` без товара; `UnloadCompanyCargo` смешивал `Floor` и `ApplyIncome`; источник цен разный (`PriceTable.Build` vs 600-тиковый кэш `EconomyCycle.Prices`) | `qty = Round3(amount)` до всех проверок (`qty <= 0 -> bad-amount`), цена/оплата от `qty`; `UnloadCompanyCargo` только `PlayerMoneyRules.ApplyIncome/ApplyExpense` (без `Floor`, кламп 0); единый источник цен компании - `PriceTable.Build(state, world, tuning)` во всех операциях компании (сборка, загрузка/разгрузка в тике, ручная торговля), перф проверить в 50 ч |
| D-tests | тесты | подтверждено | добавить: команда вне тика + внешняя дельта; MP-гейт; non-Main-загрузка с конвоем; `ConvertToPirates` с компанией; `ShipsLost` автобоя; хэш-чувствительность к `Company.Money`/`IsPlayerCompany`; `no-space`/Round3-границы; дедуп `ConvoyRobbed` (грабёж+гибель в одном тике); pinned-ветка `TickTradeConvoy` на не-A станции |

## Goldfish плана, раунд 2 (поправки раунда 3; триаж раунда 4)

Отчёты `reports/goldfish-plan-r2-correctness.md` (0 blocker / 3 major / 4 minor) и `reports/goldfish-plan-r2-completeness.md` (1 blocker / 2 major / 6 minor). Все находки подтверждены исходником; бюджет Goldfish плана (2 раунда) исчерпан, внесены в план раунда 4 без повторного прохода.

| # | Severity | Вердикт | Действие (раунд 4) |
|---|---|---|---|
| C1 | major | подтверждено: `ShipClass.Transport` не существует (`StrategyRecords.cs:18-24`: `Small/Medium/Large/Civilian`), транспорт создаётся `ShipClass.Civilian` (`ConvoyRules.cs:88`) | план, шаг 3/7: `GetShipCost(ShipClass.Civilian, ShipRole.Transport, tuning)` + `ShipClass.Medium` для эскорта |
| C2 | major | подтверждено: `CreateConvoyRecord`/`CreateShipRecord` всегда выбирают чертёж по rng (`ConvoyRules.cs:57-64,98-118`), `TransportBlueprintId`/`EscortBlueprintId` молча игнорировались | `CreateShipRecord`/`CreateShips`/`CreateConvoyRecord` получают optional `blueprintId`; `TryAssembleConvoy` передаёт `req.TransportBlueprintId`/`EscortBlueprintId`; тест 1 проверяет `ShipRecord.BlueprintId` |
| C3 | major | подтверждено: тест 9 («после капитуляции B - можно» со склада станции) противоречит D4 (только `CoalitionA`) и открывает кран чужих складов | тест 9: склад станции (`convoyId==0`) только `CoalitionA`, иначе `not-allowed` в т.ч. B после капитуляции; B после капитуляции - только Dest покупки и продажа из груза конвоя |
| C4 | minor | подтверждено: `SyncCompanyMoneyFromPlayer` не существует | заменено на `GetIntegrityHash` (`GlobalWarModeManager.cs:471-486`) и `SyncProfileFromGame` (`:426`) |
| C5 | minor | = Km2 (ниже): `MigrateV5ToV6` без `playMode` | закрыто Km2 |
| C6 | minor | подтверждено: `CloneForSave` сохраняет `null Economy` (`StrategyRecords.cs:270-271`), а план требовал новый `CompanyState` | `Company = Company == null ? null! : CloneCompany(Company)`; тест 14 |
| C7 | minor | подтверждено: в `ApplyPlayerMoneyFromEconomy` early return `:191` до клампа `ps.Money` (`StrategyRuntime.cs:188-206`) | кламп `ps.Money = Math.Max(0, ps.Money)` и `Profile.Money` в начале после `Main`-проверки, до early return; тест 18 (через `AdoptFromPlayer`/`CompanyMoneyRules`) |
| C-tests | тесты | подтверждено | тесты 13/14/18: отрицательный `ps.Money` при нулевых pending-дельтах; `CloneForSave` с `Company=null`; `NormalizeStage8`/`MigrateV5ToV6` Observer v5 при `CompanyStartMoney>0`; `TryAssembleConvoy` с явными чертежами |
| Km1 | blocker | подтверждено: `CreateNew(Observer/DevShow)` (`GlobalWarState.cs:99-101`) с `StrategyInitializer`, ставящим `CompanyStartMoney`, упадёт на `ValidateState` non-Main==0 (тесты `Iteration016Tests.cs:399,442`, `GlobalWarStateTests.cs:62,195`) | `GlobalWarStateRules.CreateNew` ДО `ValidateState`: `state.Strategy.Company.Money = playMode == Main ? DefaultStartingMoney : 0`; тест 13 (`CreateNew(Main/Observer/DevShow)`) |
| Km2 | major | подтверждено: `MigrateV5ToV6`/`NormalizeStage8` (`GlobalWarState.cs:1032-1064,1091`) не знают `PlayMode`, Observer v5-сейв получит 100000 и не загрузится | `NormalizeStage8(strategy, world, bool isMain = true)`; `MigrateV5ToV6` берёт `isMain` из `root["playMode"]` (строка enum STJ; нет поля -> `Main`); тест 14 |
| Km3 | major | подтверждено: `GlobalWar.Tests.csproj:15-22` линкует только 4 файла мода, нет `GameRoot`/`StrategyRuntime`; тесты 18/20 неисполнимы | вся арифметика дельт и multi-tick baseline вынесена в game-free `CompanyMoneyRules` (`AdoptFromPlayer`, `ApplyCompanyDelta`, `SettleCompanyToPlayer`, `CommandResult`), тесты 18/20 переписаны на Core + `GlobalWarState.cs`; MP-гейт `not-main` и реальные вызовы `Update` - кодовый/игровой чек (`game-evidence.md`) |
| Km4 | minor | проверено: в плане строка 86 уже содержит guard `ctx.CompanyActive` для `Money`/`Income`/`ConvoysArrived`/события `ConvoyArrived` (в non-Main суммы не меняются, груз очищается) | без правки; при реализации не терять guard (тест 20) |
| Km5 | minor | подтверждено: в `audit.md:64` оставалось «адопция в Bind» против шага 7 плана | строка `n1` исправлена (адопция в `OnGameStarting`/`ResetMoneyBaselines`); в плане противоречия нет |
| Km6 | minor | подтверждено: `SyncCompanyMoneyFromPlayer` не существует | = C4 |
| Km7 | minor | подтверждено: DoD-строка с «(или счётчики)» ослабляла жёсткий гейт | DoD: `companyEventsArrived>0` и `companyEventsRobbed>0` (инкрементальные события) И счётчики `companyConvoysSent/Arrived/Lost` (ConvoyRobbed эмитится и при грабеже, и при гибели; пиратский грабёж компании - тест 5/19 + in-game; `companyConvoysRobbed` по факту) |
| Km8 | minor | подтверждено: черновик в шаге 5 (вопросы про Q75/Build/BasePrice, `fraction?..`) | заменён итоговой формулой: `CargoLostValue = Σ lost * BasePrice(key)`, `ShipLostValue = Σ GetShipCost по BasePrice` |
| Km9 | minor | подтверждено: тест 17 требовал равенства `companyEventsRobbed == Company.ConvoysRobbed`, но гибель от B эмитит `ConvoyRobbed` без `ConvoysRobbed++` | тест 17: в сценарии без гибели от B равенство; гибель от B - проверять счётчики раздельно |

## Отложенные старые находки (вне 8.4)

- salvage берёт `ship.Position` вместо `loss.Position`; fail-closed null `Economy` в v6; minor `CloneForStats.Count`; `StrategyMapHash` не хэширует экономику (осознанное отклонение 8.2); M1/M6 выше (B в Q81, MP-индекс игрока).

## Пост-кодовый багхант (3 отчёта, 01.01.2027)

Отчёты `reports/bughunt-post-*.md` (`beam-contributor`, область 1 перезапущена на `iceman-contributor-free` после ошибки провайдера `invalid_request_error`). Каждая находка сверена с исходником; подтверждённое починено и закреплено тестами (703/703, `build.ps1` зелёный).

### `reports/bughunt-post-raids-enemies.md` (2 major / 5 minor / 1 quickwin)

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| R1 | major | подтверждено: `StrategySim.cs:555-561` (no-endpoints удаление конвоя компании) считал `ConvoysLost` и списывал груз, но не корабли - `ShipsLost/ShipLostValue` терялись | фикс: `CompanyCycle.RecordCompanyShipLosses(state, convoy.Ships)` перед `OnConvoyDestroyed`; тест 6 (no-endpoints: `ShipsLost == число кораблей`, `ShipLostValue > 0`) |
| R2 | major | не подтверждено (гипотеза помечена «не проверено»): все пути опустошения `Ships` конвоя компании идут через `NotifyShipsLost` (учитывает потери) или diff `TickContacts` (`RecordCompanyShipLosses`); ветка конца тика (`StrategySim.cs:230-241`) считает только `ConvoysLost`/остаток груза ровно один раз | без правки; тест 6 покрывает end-of-tick и no-endpoints |
| R3 | minor | подтверждено: `StrategySim.cs:1396-1405` пиратский контакт компании поднимал алерт только при удачном `RollBattleRobbery` | фикс: компания-конвой в `TickContacts` поднимает `CompanyConvoyAlert` при любом враждебном контакте (B или пираты); `ConvoyCycle.TickAlerts` дедупит по `ConvoyId` |
| R4 | minor | подтверждено: `StrategySim.cs:2425-2434` то же в `ResolveRealBattle` | фикс: алерт при любом враждебном бое компании (включая пиратов без удачного грабежа) |
| R5 | minor | по контракту O-8: pinned (материализованный) конвой компании с мёртвой станцией-концом продолжает рейс, как pinned NPC (`TickTradeConvoy`, `StrategySim.cs:534-545`) | отложено (не регресс 8.4; O-8 pinned-контракт 7.x) |
| R6 | minor | существующая семантика 8.3 для NPC: грабёж и гибель в одном рейде считают и `ConvoysRobbed`, и `ConvoysLost` (одно событие `ConvoyRobbed`, дедуп на конвой на тик) | без правки; задокументировано в `Tech_Economy.md` §12 |
| R7 | minor | отклонено: после O-8 капитулировавшая B превращается в пиратов, её станции - не станции компании (`IsAllowedStation`); `pinnedHomes` защищает только pinned-конвои по контракту O-8 | без правки |
| R8 | quickwin | отклонено: `RaidEventConvoyIds` - runtime-only список дедупа на тик (десятки id), порядок детерминирован, в сейв/хэш не входит | без правки |

### `reports/bughunt-post-schema-sim-dod.md` (0 major / 6 minor)

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| A1 | minor | подтверждено: `SimHarness.Validate` не зеркалил 5 полей тюнинга компании, в отличие от `GlobalWarStateRules.ValidateTuning` | фикс: 5 проверок добавлены в `Program.cs` (`Validate`, блок тюнинга) |
| A2 | minor | поведение по факту: `MigrateV5ToV6` без/с невалидным `playMode` считает `Main` (= дефолт enum 0, как STJ); иной трактовки для сейва без playMode нет | добавлен комментарий в `GlobalWarState.cs:1121-1126`; без смены поведения |
| A3 | minor | подтверждено: v5-схема не имеет блока компании, `strategy.Company` перезаписывается после `NormalizeStage8` | добавлен комментарий (посторонние company-данные v5 JSON отбрасываются осознанно) |
| A4 | minor | подтверждено: второй прогон `--determinism` сверял только хэш/счётчики | фикс: явное сравнение 11 полей `Company` (`Money/Income/Expenses/CargoLost*/ShipLostValue/ShipsLost/Convoys*`) в `ok` |
| A5 | minor | подтверждено: тест 16 проверял чертежи/`PlayerIndex` для станций 3/4/5, но не реальный бой с B для такого конвоя | фикс: в тест 16 добавлен `ResolveRealBattle` (B, 13 арг.) + `NotifyShipsLost` → алерт патрулям, `ShipsLost/ShipLostValue` |
| A6 | minor | неисполнимо в Core-тестах: 60-тиковый кадр `StrategyRuntime.Update` требует `GameRoot` (Km3); арифметика покрыта тестами 11/18, реальный `Update` - игровым сценарием | отложено с причиной; отмечено в отчёте |

### `reports/bughunt-post-company-money.md` (`iceman-contributor-free`: 2 major / 4 minor / 1 quickwin)

Первый запуск на `beam-contributor` упал у провайдера (`invalid_request_error`, отчёта нет); область перезапущена на `iceman-contributor-free`.

| # | Severity | Вердикт | Действие |
|---|---|---|---|
| BH-01 | major | подтверждено (`CompanyRules.cs:291-358`): `HasSellableStock` пускал станцию с любым товаром, а `AutoCargo`/`LoadCompanyCargo` берут 2 товара по `convoy.Id == NextConvoyId`; при их отсутствии конвой собирался с пустым трюмом и навсегда оставался в `Loading` (в 50 ч: `sent=4`, 3 конвоя застряли, работал 1) | фикс: `CompanyAutoTick` собирает только со станций, где `AutoCargo(...)` для `NextConvoyId` непуст (`usable`), при пустом `usable` возвращает 0; детерминизм сохраняется (ролл по `usable.Count`); тест `CompanyAutoTick_SkipsSourcesWithoutGoods_SingleSourceAllowed` |
| BH-02 | minor | подтверждено: `froms.Count < 2` блокировало автоторговлю при 1 источнике | фикс: `froms.Count < 1`; тот же тест (1 источник → сборка + успешная загрузка) |
| BH-03 | major | подтверждено (шов `StrategyRuntime.cs:315-331`): `PlayerState` запрашивался ПОСЛЕ мутации Core-состояния внутри try/catch; при исключении команда применена, деньги/база не синхронизированы | фикс: `PlayerState` резолвится ДО `CompanyCommandRunner.Execute` (при ошибке команда не выполняется, `ok=false err=not-main`, лог), после мутации арифметика `CompanyMoneyRules.CommandResult` не бросает; тест на уровне игры - сценарий `.test-run` (вызовы `TryExecuteCompanyCommand` прошли) |
| BH-04 | minor | подтверждено (`CompanyCycle.cs:64-70`): в non-Main `CompanyActive=false` проверялся раньше «груз уже куплен» → конвой с готовым грузом вечно ретраил `Loading` | фикс: проверка непустого трюма до `CompanyActive` (уход в рейс без покупки/списаний); тест 20 (non-Main конвой с грузом уходит в `EnRoute`, деньги/расходы не меняются) |
| BH-05 | minor | отклонено по дизайну: в non-Main мир продолжает симулироваться (как NPC-конвои); компанейские конвои грузятся/выгружаются/грабятся без денег, `Income`/`ConvoysArrived`/`Money` не растут, `ConvoyArrived` не эмитится (тест 20); мутация складов станции - часть симуляции мира | без правки |
| BH-06 | quickwin | отклонено: формула плана - снаряжение по `PriceAt(From)` (без наценки), груз по `BuyPrice`; зафиксировано в `Tech_Economy.md` §12 | без правки |
| BH-07 | minor | отклонено по плану: ручная продажа из трюма списывает `qty`, overflow станции пишется в `CargoLost*` (как и в разгрузке рейса), при `added<=0` - `no-space` без мутаций; поведение задокументировано | без правки |

### Что осталось вне правок

- `--determinism`/SimHarness-изменения A1/A4 не меняют Core-хэш; финальный 50 ч прогон — см. раздел «50 ч (финальная сборка)».

## Финальное ревью (`reviewer-final.md`, `opencode-go/hy4-flash`, 01.01.2027)

Итог: **0 blocker, 0 major, 2 minor, 2 nit** (после фиксов BH-01..04; ревью до правок R1/R2 - см. ниже). Деньги (адопция/дельта/баланс/кап/команды вне Update), non-Main и MP-гейт, схема v6 и миграция, учёт потерь/событий, предикаты станций, алерты, детерминизм и отсутствие dev-хука проверены по коду, дефектов нет. Не покрыто юнит-тестами (нужен `GameRoot`): мод-рантайм money-синхронизация - проверена чтением кода и игровым сценарием (раздел ниже).

| # | Severity | Находка | Действие |
|---|---|---|---|
| R1 | minor | `CompanyCycle.cs:86-93`: операционный расход (20/корабль) клампился до остатка `company.Money`, конвой уходил в рейс с неполной оплатой, хотя `ConsumeTripSupplies` списывает снабжение полностью | починено: расход резервируется ДО закупки (`spend > company.Money` -> `false`, остаётся `Loading`, ничего не куплено/не списано); `BuyGood` получает `reserve=spend` (бюджет `Money - spend`), списание полное без клампа; тест `LoadCompanyCargo_OperatingExpenseNotAffordable_StaysLoading_NoPartialPayment` |
| R2 | minor | `StrategySim.cs:1399,2618`: `companyLostShips` без сортировки по `Id` при накоплении `ShipLostValue` через `Round2` даёт порядок-зависимую сумму | починено: `Sort((x, y) => x.Id.CompareTo(y.Id))` перед обоими вызовами `RecordCompanyShipLosses` (в `TickContacts` и `NotifyShipsLost`) |
| R3 | nit | доки: `BlueprintCatalog.PickForRole` вместо `CreateShipRecord`/`Pick`/`PickEscort`; алерт компании описан только для не-пиратской стороны | починено в `docs/Tech_Economy.md` §12 и `docs/Tech_Convoys.md` §9 |
| R4 | nit | доки: «22 [Fact]» при 23 тестах | починено: 25 `[Fact]` в `Stage84Tests` (после BH-теста и теста R1), всего 705/705 |

После правок R1/R2 + тест R1: `build.ps1` зелёный **705/705**, `SimHarness smoke ok`; повторное ревью не гонялось (все находки minor/nit, бюджет 2 раунда - minor в отчёт).

## Goldfish drift-check (`goldfish-drift.md`, `opencode-go/hy4-flash#high`, 01.01.2027)

Итог: **0 blocker, 0 major, 4 minor, 1 nit**. Код, тесты, схема v6, события, `SimHarness` и 50 ч соответствуют плану раунда 4 без скрытых правок; dev-хуков в `src/` нет, `GlobalWar.Core` без ссылок на игру, лимиты 7.x и схема v6 не тронуты, числа доков совпадают с `D:\Temp\gw_sim_50h_030.json`; `Stage84Tests` 25/25 и `StringsParityTests` 3/3 прогнаны ревьюером. Дрейф был только в документации/деливераблах:

| # | Severity | Находка | Действие |
|---|---|---|---|
| D1 | minor | нет `game-evidence.md` (`plan.md:183`), нет скриншота сценария `gw84_company.png` | починено: создан `game-evidence.md` (сценарий по логу, финальный смоук, честная пометка об отсутствии скриншота сценария и причина) |
| D2 | minor | `AGENTS.md:17` без итога 8.4 | починено: дописан итог 8.4 в строку 17, файл остался 60 строк |
| D3 | minor | нет строки «Статус 8.4 на 01.01.2027» в `breakdown.md` | починено: строка добавлена после DoD 8.4 (705/705, `f6297aaf7ec78e8f`, income 88531.09, loss 206203.1, смоук 30/0, хук удалён) |
| D4 | minor | `docs/Tech_Convoys.md:75` «23 кейса» вместо 25 `[Fact]`; `:80` относит компанию к будущему 8.4 | починено: «25 `[Fact]`», в границах оставлен «Торговый экран компании/лимиты — 9/12» |
| D5 | nit | RU-строка `EventConvoyArrived` «доставил груз» вместо «прибыл» (EN совпадает с планом) | починено: `mod/strings/ru.rules` -> «Конвой компании прибыл ({0}, тик {1})» (паритет и `StringsParityTests` зелёные) |

После правок D5: `build.ps1` пересобран (705/705, `SimHarness smoke ok`), строки в `build\mod\strings\ru.rules` обновлены; DLL не менялись (хэши совпали), поэтому 50 ч и смоук не перегонялись (Core-код/мод не менялись). Повторный drift-check не гонялся (только minor/nit).

## In-game сценарий 8.4 (`.test-run`, 01.01.2027)

- **Профиль:** канонический v5-сейв (`D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame`, Observer, мир 425000, сид 141296857001809201) в `.test-run`, `prepare-test-profile.ps1`, `AutoSave=false`, `--no-audio`; временный dev-хук `CompanyScenario` (`gw-company.json`: `forceRaid=true, startDelaySec=3, money=100000`): на первом `Update` до `SyncProfileFromGame` ставит `PlayMode=Main` и `PlayerState.Money=100000`, команды идут через `GlobalWarGameModeManager.TryExecuteCompanyCommand` → `StrategyRuntime.TryExecuteCompanyCommand` (тот же адаптер, что для UI 9/12); хук удалён до коммита (в `src` нет `CompanyScenario`/`gw-company`/`COMPANY dev`, в финальных DLL - 0).
- **Ход (лог `D:\Temp\gw84_company.log`, строки `COMPANY`/`COMPANY dev`, `MODE START loaded=True mode=Observer ... money=0` до подмены):**
  - `COMPANY dev force mode=Main money=100000 companyMoney=0`, `init tick=43 mode=Main money=100000 playerMoney=100000` - адопция кошелька из `PlayerState.Money`;
  - `nearest pair from=20007 to=20100 dist=6829` (две живые A-станции), `COMPANY op=assemble ok=true err= convoy=10076 money=95495` - сборка 2 транспорта + 2 эскорта, оплата 4505 (снаряжение по ценам `From`), `Loading`;
  - `convoy=C10076 state=EnRoute tick=73 to=20045 cargo=80 money=87680` - `PlanTrip` перепланировал `To` (20100 под угрозой, Q81), закупка 80 ед. (`BuyPrice`) + операционные 80; `nudge leg=20045 dist=145382` - dev-хук телепортирует позицию к текущему плегу маршрута (перегон 80 м/с на 145 км занял бы 30 мин);
  - `forceRaid` (PirateRaidChance=1, CargoLossFraction=0.5, ShipLossChance=0) → `robbed count=1 cargoLostUnits=40 cargoLostValue=320 eventsRobbed=1`, событие `STRAT event kind=ConvoyRobbed tick=74 robbed convoy=C10076 cause=transit cargo=40`; груз 80 → 40;
  - `state=Unloading tick=74` → `state=Returning tick=104 ... money=64072`: `UnloadCompanyCargo` на `20045`, `income=288` (40 ед. по Q75), `arrived count=1 income=288 eventsArrived=1`, событие `ConvoyArrived tick=104 arrived convoy=C10076 station=20045 income=288`;
  - ручная торговля: `op=sell ok=true amount=92` (10 `ammo` со склада станции 20007), `op=buy ok=true amount=96.6` (10 `ammo` 20007 → 20100), `op=status ... summary=money=64067 income=380 expenses=5456 sent=1 arrived=1 lost=0 robbed=1 live=1`;
  - `COMPANY dev DONE tick=104 money=64067 playerMoney=64067 income=380 expenses=5456 sent=1 arrived=1 lost=0 robbed=1 cargoLostValue=320 shipLostValue=0` - кошелёк компании = `PlayerState.Money`.
- **Замечание по деньгам:** между тиками кошелёк компании адоптирует `PlayerState.Money`, поэтому в Main в него попадают и потоки NPC-коалиции A (8.2/8.3 `ApplyPlayerMoneyFromEconomy`): за 104 тика `money` ушёл 87680 → 64072 в основном за счёт закупок NPC-конвоев A (собственный доход компании за рейс: `income=288` из разгрузки + 92 ручной продажи; `expenses=5456` = 4505 снаряжение + ~774 закупка груза + 80 операционные + 97 ручная покупка). Это существующая семантика «деньги Main = `PlayerState.Money`» (8.2), не новая утечка; в 50 ч `SimHarness` (без NPC-потоков на кошелёк) компания убыточна структурно (покупка `BuyPrice=+5%`, продажа Q75, операционные 20/корабль).
- **Скриншот:** `Save-ScreenRect` по `Get-WindowBox` в скрипте сценария упал (`stream null` - окно свёрнуто/бокс пуст), сцена подтверждена логом; финальный смоук снимает монитор (`D:\Temp\gw84_final_smoke.png`).
- **Скрипт:** `D:\Temp\gw84_company.ps1` (разовый вне репозитория), лог `D:\Temp\longrun\gw84_company3.log`.

## 50 ч (финальная сборка, `D:\Temp\gw_sim_50h_030.json`, лог `D:\Temp\longrun\gw84_50h_v3.log`)

- **Команда:** `dotnet run -c Release --no-build --project tests\GlobalWar.SimHarness -- --hours 50 --seed 123456789 --radius 425000 --determinism --report D:\Temp\gw_sim_50h_030.json` (через `longrun.ps1`, после финального `build.ps1` 705/705).
- **Метрики:** `DETERMINISM ok hash1=hash2=f6297aaf7ec78e8f`, `invariants=0 negative=0 nan=0 outside=0`, `tickAvgMs=0.3600 tickP50Ms=0.3348 tickP99Ms=0.8430 tickMaxMs=49.3922`, `per1000AvgMs=0.4884 <= 1`, `per1000P99Ms=1.1438 <= 5`, `records=737 fleets=16 convoys=77 battles=536 events=4122 pending=0`, `stationBuilt=1090 stationDestroyed=1147 stationCaptured=293 sectorCaptures=140 resettles=18 capitulations=1 capitulationTick=50185 winner=0`.
- **Компания:** `companyMoney=8 companyIncome=88531.09 companyExpenses=188322 companyLoss=206203.1 companyCargoLostUnits=0 companyCargoLostValue=0 companyShipLostValue=17881.1 companyShipsLost=14 companyConvoysSent=4 companyConvoysArrived=419 companyConvoysLost=1 companyConvoysRobbed=0 companyConvoysEnd=3 companyEventsArrived=419 companyEventsRobbed=1`. DoD: доход>0 (`88531.09`), убыток>0 (`206203.1`), события (`419` прибытий, `1` грабёж/гибель), NaN/<0 нет. Компания структурно убыточна при равных ценах станций (`BuyPrice=+5%`, продажа Q75, операционные 20/корабль): 100000 -> 8 за 50 ч, 3 конвоя ждут в `Loading`; грабёж компании в 50 ч даёт `companyEventsRobbed=1` от гибели конвоя (14 кораблей), пиратский грабёж с потерей груза - тесты 5/19 и in-game сценарий.
- **8.3-метрики:** `convoysA=36 convoysB=0 convoysMinA=33 convoysMinB=33 convoysMinTicks` до капитуляции B (50185), `convoysRobbed=7 cargoLost=3350.275 convoysBuilt=47 convoyResponses=4 convoysRerouted=281 convoysAborted=234`; 12/12 `cargoTransportedByResource>0` (ammo 89207.56, carbon 39896.426, copper 49100.617, fuel 75664.53, gold 64346.547, hyperium 41095.234, iron 25753.762, ore 83686.234, sulfur 42405.336, supplies 47366.387, tritanium 60291.44, uranium 45697.438).
- **Почему сменился хэш:** 8.3 `d1d01c8e02b95848` -> 8.4 промежуточный `6e7d5424a7b059d9` (конвои/события компании, `StateTicks=0` при ожидании денег/товара) -> финальный `f6297aaf7ec78e8f`: BH-01/BH-02 (`CompanyAutoTick` собирает только там, где `AutoCargo` для `NextConvoyId` непуст; 1 источник достаточно), BH-04 (non-Main конвой с готовым грузом уходит без закупки), R1 (резерв операционного расхода до закупки; `arrived` 426 -> 419, `income` 88758.6 -> 88531.09), R2 (сортировка `companyLostShips` по `Id`). A1/A4 меняют только `SimHarness`.

## Финальный смоук (`.test-run`, 01.01.2027)

- **Скрипт:** `D:\Temp\gw84_smoke.ps1` (канонический v5-сейв, `prepare-test-profile.ps1`, `gw-company.json`/`gw-scene.json` отсутствуют, `--no-audio`, скриншот монитора 1920x1080 `D:\Temp\gw84_final_smoke.png`, лог `D:\Temp\gw84_final_smoke.log`).
- **Результат:** `PATCHES applied=30 failed=0`, `BOOT ok: all required patches applied`, `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded: schemaVersion=6 seed=141296857001809201 difficulty=NormalPlus worldRadius=425000 playMode=Observer ... money=0 reputation=0 shipSlots=1`, `STRAT adopt tagged=83 stale=0`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`, `MODE START loaded=True mode=Observer seed=141296857001809201 schemaVersion=6 ... money=0`. `COMPANY`-строк 0, `SCENE`-строк 0, исключений/ошибок 0.
- **DLL (в `build\mod`, поиск в ASCII+UTF-16):** `GlobalWar.dll` 441344 Б SHA256 `3BB5FBAF799B28505643E0A628F528BA9C62EA4792368C82B2195FF82EAD74AF`, `A_GlobalWarCore.dll` 388096 Б SHA256 `CCE45F3A06E523A261D9625DD9D536274C97DA4A6B7018B03536761A94259F98`; вхождения `gw-company`, `COMPANY dev`, `CompanyScenario`, `gw-scene`, `DEV77`, `SCENE ` = 0 в обеих.
- **Скриншот:** `D:\Temp\gw84_final_smoke.png` 1097842 Б, 1920x1080 (снят с монитора `DISPLAY1`; прежний сбой `Save-ScreenRect` по `Get-WindowBox` был из-за свёрнутого/пустого бокса окна).

## G2 (перф-гейт)

Перемер G2 в 8.4 **не требуется**: дифф не добавляет Harmony-патчей (`PATCHES applied=30` как в 8.3), не меняет лимиты 7.x (`MaxPendingPairs=16`, `MaxPendingShips=300`, `RealShipBudget=200` в диффе не тронуты), материализацию/демат, LOD, GUI и покадровую работу по объектам боя (в `GlobalWarModeManager.Update` - только обновление `_cachedMoney` в `finally`, в `StrategyRuntime` - адопция/расчёт кошелька раз на тик-пакет и адаптер команд). Новые конвои компании - те же записи `ConvoyRecord`, что и NPC-конвои 8.3 (без новых сущностей/кораблей на кадре). Косвенное подтверждение стоимости тика - 50 ч `SimHarness` (`per1000AvgMs=0.4884 <= 1`, `per1000P99Ms=1.1438 <= 5`); см. `docs/Tech_Perf.md` §7.7 (G2 8.3 остаётся действующим).
