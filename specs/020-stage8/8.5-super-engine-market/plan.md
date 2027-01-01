# 8.5. Q125: продажа сверх-двигателя и буст конвоев (итерация 031): план

Дата: 01.01.2027. База: `eb5cd99` (8.4 закрыт, 705/705). Требования: `requirements.md`. Раунд 2: внесены находки 3 багхантов старых швов (`iceman-01..03`) и 2 Goldfish плана (F1-F10, G1-G8) - триаж в `audit.md`.

**Правки раунда 2 (сводка):**
- G1/F2 (blocker): `WarState.ConvertToPirates` сбрасывает `convoy.HasSuperEngine = false; convoy.TripStartTick = 0;` (шаг 5/7); тест 13/15.
- G2/F1 (blocker): `ConvoyRules.Chance(state.Seed, tick, station.Id, convoy.Id, SaltSuperEngine, chance)` - 6 аргументов (шаг 5; `requirements.md` поправлен).
- F4/G3 (F4 minor): `SuperEngineBasePrice` в `[1, 10_000_000]`; `TryBuy/TrySell` проверяют finite результата до мутаций.
- G3/F3: деньги Main-хука вводятся runtime-методом с синхронизацией `_companyMoneyBaseline`/`PlayerState.Money` (`AdoptCompanyMoney`-путь); сценарий проверяет `COMPANY op=... amount=/owned=/superEngine=`, не абсолютный кошелёк.
- F5: `EconomyState.SuperEngineSupplyUsed`/`NormalSupplyUsed` (float, fuel+supplies super/normal конвоев в `ConsumeTripSupplies`), отчёт/MARKET/валидация/клон; 50 ч: `superEngineSupplyUsed > normalSupplyUsed` при сопоставимом числе рейсов (отчёт наблюдаемый, жёсткий порог - `> 0` у super).
- G4/F7: `float.IsFinite(cmd.Amount)`; `COMPANY op=` формат 8.4 не меняем, при `op=market && ok` отдельная строка `COMPANY market station=... phase=... super_engine=... available=... reason=... goods=...`.
- G5/F8/G8/F6/F9/F10 и S1-S14: `Build` - для мёртвой/неразрешённой станции все офферы `Available=false, Reason=not-allowed`; `SellsSuperEngine` нулsafe `state.Factions?.Reputation`; клоны копируют все новые поля + `TripStartTick` (runtime-only, `[JsonIgnore]`); `ValidateCompany/Economy/Tuning/Strategy` и SimHarness-зеркало покрывают новые поля; хук логирует `superEngine=<flag>` и фильтрует станции `FactionId==0 && Kind in {Station,Hub,Shipyard}`; `requirements.md` `no-station`; `Tech_Convoys.md` 8.5 = §11.
- Pre-fix 8.1-8.4 (iceman-01 M-01..M-06, iceman-02 Q118-01), уже в коде до шагов 1-2: `CompanyTrade` потолок `qty`/finite guard + продажа из трюма списывает только `added`; `CompanyCycle.BuyGood` оплата до мутации; `PriceTable.BuyPrice` finite-check; `ValidateFactions` требует ключи 0..5; `ValidateStrategy` проверяет ключи `station.Inventory`; `MoveTowardPinned` tolerance от `PinnedArrivalMeters`. M-07 ложное (baseline сброшен в `AdoptCompanyMoneyBeforeTick:254-258`).

## Инварианты и границы

- Схема остаётся **v6 без bump**: новые поля с дефолтами STJ (`HasSuperEngine=false`, счётчики 0, новые поля `StrategyTuning` - дефолты из инициализаторов); старые сейвы 8.1-8.4 читаются, явный null/невалидные значения - fail-closed валидацией; `CloneForSave`/`CloneTuning`/`CloneCompany`/`CloneEconomy` копируют все новые сериализуемые поля; `TripStartTick` - `WhenWritingDefault` (0 не пишется; сериализуется, иначе после JSON-roundtrip счётчики рейсов расходятся - см. `audit.md` «Отклонения»).
- Детерминизм: фазы рынка только от `state.Tick`/`War.CapitulatedTick`; ролл NPC-сверх-двигателя - `ConvoyRules.Chance(seed, tick, stationId, convoyId, SaltSuperEngine)`; списки обходятся по Id; никаких `Rand`/`DateTime`/словарных порядков; проверка повтором и шафлом.
- Q125 = дефолт A+D: деталь `globalwar.super_engine` в редакторе доступна всегда (уже в `mod/mod.rules` `Terran/Parts`, не трогаем); в кампании (Main) покупка на станции стоит денег Main-кошелька (`Company.Money` = `PlayerState.Money` через адаптер 8.4); владение - `CompanyState.SuperEnginesOwned`; контракт с этапом 9 - `CompanyCommandRunner` ops `market/buy-engine/sell-engine/assemble` (+`SuperEngine`), без UI.
- Q118 = ссылка на 7.1/10.1: абстрактный конвой получает флаг `HasSuperEngine` и множители скорости/расхода; реальные (материализованные) корабли по-прежнему разгоняет `BoostManager` по своим `super_engine`-деталям (7.1), групповой разгон 10.1 не делается, `BoostMath`/`BoostManager`/`BoostConfig` не меняются.
- Q75-торговля NPC/компании (8.1-8.4) не меняется: `StationMarket` - новый слой поверх `PriceTable.Build` (цены товаров те же `SellPrice = PriceAt`/`BuyPrice = BuyPrice(sell)`), `LoadCargo`/`UnloadCargo`/`CompanyTrade` не трогаем. `super_engine` - не ресурс `ResourceCatalog` (отдельный `ProductId = "super_engine"`), цены - простые константы `StrategyTuning`.
- Деньги: суммы `Round2`, целые `Money` через ceil/`PlayerMoneyRules.ApplyIncome`; кламп `>=0`/`<=MaxMoney`; операции атомарны (все проверки до мутаций); `Expenses`/`Income`-семантика 8.4 не ломается (покупка детали - `SuperEngineSpend`, не `Expenses`).
- Тексты игрока RU/EN по `slop.md` (`StringsParityTests`); новых строк игрока в 8.5 не добавляем (логи `COMPANY`/`MARKET` - внутренние, не в `strings`).
- G2: проверки кадра/объектов боя не меняются (нет новых патчей, спавна, изменения `StrategyRuntime`-цикла; меняются только Core-тик конвоев/рынок и ops адаптера). По диффу убедиться и записать обоснование в `audit.md`; если затронут кадровый путь материализации/демата - прогнать G2 (`Tech_Perf.md` §7.7).
- Временный dev-хук 8.5 удаляется до финальной сборки: в `src/` и обеих DLL строк `gw-market`, `MARKET dev`, `MarketScenario` = 0.

## Шаг 1. Тюнинг (`StrategyTuning.cs` + валидация/нормализация/клон)

`src/GlobalWar.Core/Strategy/StrategyTuning.cs` (10 полей, блок `// 8.5 (schema v6)`):
- `int MarketMidPhaseTick = 36000;` (10 ч = `MinCapitulationTick`), `int MarketLatePhaseTick = 108000;` (30 ч из 50 ч);
- `float SuperEngineBasePrice = 25_000f;` (`[1, 10_000_000]`, 25% стартовых 100 000 Main), `float SuperEngineSellFraction = 0.5f;` (продажа обратно 12 500), `float SuperEngineReputationThreshold = 25f;` (= `FactionModel.FriendlyThreshold`), `int MarketMaxPurchase = 10;`;
- `float ConvoySuperEngineSpeedMultiplier = 2.0f;` (`[1,10]`, ссылка на потолок разгона x10 7.1), `float ConvoySuperEngineSupplyMultiplier = 2.0f;` (`[1,10]`), `float NpcConvoySuperEngineChanceMid = 0.25f;`, `float NpcConvoySuperEngineChanceLate = 0.5f;` (`[0,1]`).

`src/CosmoteerGlobalWar/GlobalWarState.cs`:
- `ValidateTuning`: `MarketMidPhaseTick >= 0`; `MarketLatePhaseTick >= MarketMidPhaseTick`; `SuperEngineBasePrice` в `[1, 10_000_000]` finite; `SuperEngineSellFraction` в `[0,1]` finite; `SuperEngineReputationThreshold` в `[ReputationMin, ReputationMax]` finite; `MarketMaxPurchase` в `[1,100]`; оба множителя в `[1,10]` finite; обе вероятности в `[0,1]` finite (сообщения `strategy.tuning.<name> invalid`).
- `NormalizeStage8`: бэкфилл 10 полей (как 8.4: только невалидные -> дефолт `new StrategyTuning()`).
- `NormalizeEconomyV6` не меняется (новые поля отсутствуют в старых v6-JSON -> дефолты инициализаторов STJ; null-containers уже чинятся `EnsureEconomy`; на обычном v6-load невалидные новые значения - reject валидацией, не repair: S13).

`src/GlobalWar.Core/Strategy/StrategyRecords.cs`:
- `CloneTuning`: +10 полей.
- `CloneForSave` (конвои): `HasSuperEngine = c.HasSuperEngine`, `TripStartTick = c.TripStartTick` (snapshot эквивалентен live, но поле `[JsonIgnore]` - в JSON/хэш не входит); `CloneEconomy`/`CloneCompany` - новые счётчики шага 2.

## Шаг 2. Типы состояния (`StrategyRecords.cs`, `CompanyTypes.cs`, `EconomyTypes.cs`)

- `ConvoyRecord`: `bool HasSuperEngine` (`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]`, default false); `long TripStartTick` (`WhenWritingDefault`: тик выхода `Loading -> EnRoute`, 0 = нет; `0 <= TripStartTick <= Tick` в валидации).
- `CompanyState` (`Company/CompanyTypes.cs`): `int SuperEnginesOwned`, `int SuperEnginesBought`, `int SuperEnginesSold`, `int SuperEngineConvoysSent`, `float SuperEngineSpend` (все default 0).
- `EconomyState` (`Economy/EconomyTypes.cs`): `int SuperEngineConvoysBuilt`, `int SuperEngineTripsCompleted`, `int NormalTripsCompleted`, `long SuperEngineTripTicksTotal`, `long NormalTripTicksTotal`, `float SuperEngineSupplyUsed`, `float NormalSupplyUsed` (default 0).
- `CompanyConvoyRequest`: `bool SuperEngine` (default false). `CompanyCommand`: `bool SuperEngine` (для op `assemble`).

## Шаг 3. Core `Economy/StationMarket.cs` (новый файл, без ссылок на игру)

- `public enum MarketPhase { Early = 0, Middle = 1, Late = 2 }`.
- `public static MarketPhase PhaseFor(StrategyState state, StrategyTuning? tuning = null)`:
  - `t = tuning ?? state.Tuning ?? new StrategyTuning()`;
  - `if (state.War != null && state.War.CapitulatedTick > 0) return MarketPhase.Late;` (война решена - поздний этап);
  - `long mid = Math.Max(0, t.MarketMidPhaseTick)`, `long late = Math.Max(mid, t.MarketLatePhaseTick)`; `state.Tick >= late -> Late`, `>= mid -> Middle`, иначе `Early`.
- `public const string SuperEngineProduct = "super_engine";`, `public const string SuperEnginePartId = "globalwar.super_engine";`, коды причин: `ReasonOk=""`, `ReasonNotAllowed="not-allowed"`, `ReasonEarlyPhase="early-phase"`, `ReasonLowReputation="low-reputation"`, ошибки: `no-station`, `not-allowed`, `early-phase`, `low-reputation`, `bad-amount`, `no-money`, `no-super-engine`, `no-endpoints` (не нужен).
- `public sealed class StationMarketOffer { public string ProductId = ""; public bool IsPart; public float BuyPrice; public float SellPrice; public bool Available; public string Reason = ""; }`.
- `public static bool SellsGood(int factionId, StrategicPointKind kind, string? resourceId, MarketPhase phase, StrategyTuning? tuning = null)`:
  - ресурс известен `ResourceCatalog.IsKnown`; этапная маска: `Early`: `ore, supplies, ammo, fuel, iron, copper, carbon, sulfur`; `Middle`: + `gold, tritanium, uranium`; `Late`: + `hyperium` (все 12);
  - фракция: `Traders(3)` - все `TradeGoods` (11, без `ore`); `MiningCompanies(4)` - `ore` + материалы (`iron,copper,carbon,gold,tritanium,sulfur,uranium,hyperium`); `Mercenaries(5)` - `supplies,ammo,fuel` + материалы; `CoalitionA(0)/CoalitionB(1)` - все `TradeGoods`; `Pirates(2)`/прочие - пусто;
  - тип (`StationRecord.Kind`): `Hub` - все 11 trade goods (кроме пиратов); `Deposit` - только `ore`; `RadarTower` - пусто; `Base` - только `supplies,ammo,fuel`; `Shipyard` - материалы + `supplies,ammo,fuel`; `Station` - без доп. ограничения;
  - товар продаётся, если разрешён и фракцией, и типом, и этапом (пересечение).
- `public static bool SellsSuperEngine(StrategyState state, StationRecord? station, StrategyTuning? tuning, out string reason)`:
  - `state?.Factions?.Reputation == null` -> false, `not-allowed` (F8: без исключения `GetReputation`);
  - `station == null || !ConvoyRoutes.IsLiveStation(station)` -> false, `no-station`;
  - `!CompanyRules.IsAllowedStation(state, station)` -> false, `not-allowed` (пираты; B при вражде);
  - `station.Kind` не `Station/Hub/Shipyard` -> false, `not-allowed`;
  - `PhaseFor(state, tuning) == Early` -> false, `early-phase`;
  - `FactionModel.GetReputation(state.Factions, station.FactionId) < t.SuperEngineReputationThreshold` -> false, `low-reputation`;
  - иначе true, `""`. Порядок проверок фиксирован (тесты на каждый код).
- `public static List<StationMarketOffer> Build(StrategyState state, WorldModel world, StationRecord station, StrategyTuning? tuning = null)`:
  - `prices = PriceTable.Build(state, world, t)`, `phase = PhaseFor(state, t)`; станция мертва или не разрешена (`!ConvoyRoutes.IsLiveStation || !CompanyRules.IsAllowedStation`) -> все офферы `Available = false, Reason = "not-allowed"` (G8); иначе для каждого `ResourceDef` из `ResourceCatalog.All` (порядок каталога, затем сортировка по `ProductId` Ordinal): если `SellsGood(...)` - `StationMarketOffer { ProductId = def.Id, IsPart = false, SellPrice = EconomyCycle.PriceAt(prices, station.Id, def.Id), BuyPrice = PriceTable.BuyPrice(sell), Available = true, Reason = "" }`;
  - запись `super_engine`: `IsPart = true`, `BuyPrice = Round2(t.SuperEngineBasePrice)`, `SellPrice = Round2(t.SuperEngineBasePrice * t.SuperEngineSellFraction)`, `Available`/`Reason` из `SellsSuperEngine`; добавить в список всегда (даже недоступную - с `Reason`), список отсортировать по `ProductId` (`StringComparer.Ordinal`);
  - чистая функция: state/world не мутирует, повтор даёт тот же результат.
- `public static bool TryBuySuperEngine(StrategyState state, int stationId, int amount, StrategyTuning? tuning, out float cost, out string error)`:
  - все проверки до мутаций: `state?.Company != null && state.Economy != null` (иначе `not-allowed`); `amount >= 1 && amount <= t.MarketMaxPurchase` (иначе `bad-amount`); станция через `CompanyRules.FindStation` (`no-station`); `SellsSuperEngine` (`not-allowed`/`early-phase`/`low-reputation`);
  - `cost = EconomyRules.Round2(t.SuperEngineBasePrice * amount)`; `!IsFinite(cost) || cost <= 0f` -> `bad-amount` (F4); `paid = cost >= MaxMoney ? MaxMoney : (int)MathF.Ceiling(cost - 1e-4f)` (кламп); `paid > company.Money` -> `no-money`;
  - мутации: `company.Money -= paid`; `company.SuperEngineSpend = Round2(+paid)`; `company.SuperEnginesBought += amount`; `company.SuperEnginesOwned += amount` (int, без переполнения: amount <= 100); `error=""`.
- `public static bool TrySellSuperEngine(StrategyState state, int stationId, int amount, StrategyTuning? tuning, out float revenue, out string error)`:
  - проверки: те же станция/фракция/тип/этап/репутация (`SellsSuperEngine`: `no-station`/`not-allowed`/`early-phase`/`low-reputation`), `amount` в `[1, MarketMaxPurchase]` (`bad-amount`), `company.SuperEnginesOwned < amount` -> `no-super-engine`;
  - `revenue = Round2(t.SuperEngineBasePrice * t.SuperEngineSellFraction * amount)`; `!IsFinite(revenue) || revenue < 0f` -> `bad-amount` до мутаций (F4); мутации: `company.Money = PlayerMoneyRules.ApplyIncome(company.Money, revenue)`, `company.Income = Round2(+revenue)`, `company.SuperEnginesSold += amount`, `company.SuperEnginesOwned -= amount`; `Expenses` не трогать; `company.Income` после сложения - finite-check (при переполнении не мутировать -> `bad-amount`).
- `public static string DescribeOffer(StrategyState state, StationRecord station, StrategyTuning? tuning = null)` (для op `market`): `phase=<Early|Middle|Late> super_engine=<BuyPrice> available=<true|false> reason=<Reason|ok> goods=<число товаров с IsPart=false>`; детерминированная строка.

## Шаг 4. Контракт компании (`CompanyRules.cs`, `CompanyCommandRunner.cs`, `StrategyRuntime.cs`)

- `CompanyRules.TryAssembleConvoy`: после проверок состава/чертежей/груза, до денег (или после денег - до мутаций): `if (req.SuperEngine && (state.Company.SuperEnginesOwned <= 0)) { error = "no-super-engine"; return false; }`. Мутации после общих: `if (req.SuperEngine) { company.SuperEnginesOwned--; company.SuperEngineConvoysSent++; convoy.HasSuperEngine = true; state.Economy.SuperEngineConvoysBuilt++; }`. Стоимость в деньгах не меняется (двигатель уже куплен за `SuperEngineBasePrice`).
- `CompanyCommandRunner.Execute`: 
  - `assemble` - прокинуть `SuperEngine = cmd.SuperEngine`;
  - `"market"`: станция `cmd.Station`; `CompanyRules.FindStation` -> нет: `no-station`; не `IsAllowedStation` -> `not-allowed`; иначе `Ok = true`, `Summary = StationMarket.DescribeOffer(state, station, t)`;
  - `"buy-engine"`/`"sell-engine"`: `int amount = float.IsFinite(cmd.Amount) && cmd.Amount >= 1f && MathF.Floor(cmd.Amount) == cmd.Amount && cmd.Amount <= t.MarketMaxPurchase ? (int)cmd.Amount : 0;` (G4: `+Infinity`/`NaN` -> `bad-amount`; `amount = 0` пробрасывается в `TryBuy/TrySell` -> `bad-amount`); `result.Amount = cost`/`revenue`.
- `StrategyRuntime.TryExecuteCompanyCommand`: строку `COMPANY op=...` **не менять** (формат 8.4, включая `status`); при `result.Ok && op == "market"` дополнительно `ModEntry.Log("COMPANY market " + result.Summary)` (G5/F7). Путь денег 8.4 (дельта `Company.Money` -> `PlayerState.Money`, `_companyMoneyBaseline`, `_liveRevision++`) применяется к новым op без изменений; `market` денег не мутирует.

## Шаг 5. Q118: флаг, скорость, расход, статистика (`ConvoyRules.cs`, `StrategySim.cs`, `ConvoyCycle.cs`)

- `ConvoyRules`: `public const ulong SaltSuperEngine = 0xC0A20UL;`; `public static float SpeedWithSuperEngine(ConvoyRecord? convoy, float baseSpeed, StrategyTuning? tuning)` = `baseSpeed * SuperEngineFactor(convoy, tuning)`; `SuperEngineFactor` = `convoy?.HasSuperEngine == true ? clamp(t.ConvoySuperEngineSpeedMultiplier, 1f, 10f) : 1f` (не конечное -> 1f); `SupplyFactor` аналогично по `ConvoySuperEngineSupplyMultiplier`.
- `StrategySim.TickTradeConvoy`: `EnRoute` (строка ~694) и `Returning` (~734) - `ConvoyRules.SpeedWithSuperEngine(convoy, StrategyConstants.ConvoySpeed, tuning)` вместо константы; `TickMiningConvoy` `EnRoute` (~880) и `Returning` (~914) - `SpeedWithSuperEngine(convoy, StrategyConstants.MiningSpeed, tuning)`.
- `StrategySim.ConsumeTripSupplies(state, station, convoy, tuning)`: `fuelPer`/`suppliesPer` умножить на `ConvoyRules.SupplyFactor(convoy, tuning)` (сначала конечность/клампы, потом `Round3`; `TakeStock`/`RecordConsumed` как раньше); в `EconomyState` начислить `SuperEngineSupplyUsed` или `NormalSupplyUsed` (Round3 суммы фактически списанных fuel+supplies, по флагу конвоя; F5). Возвратное плечо расход не несёт (3 сайта вылета: trade NPC, trade company, mining), как в 8.3.
- `StrategySim.TickTradeConvoy` статистика рейса:
  - в `Loading` после успешного `ConsumeTripSupplies`/`LoadCargo`/`LoadCompanyCargo`, при `convoy.State = ConvoyState.EnRoute; convoy.StateTicks = 0;` - `convoy.TripStartTick = tick;`;
  - в `EnRoute` в ветке конечного прибытия (последний плег, перед `convoy.State = ConvoyState.Unloading`): если `convoy.TripStartTick > 0 && tick >= convoy.TripStartTick` - `dur = tick - TripStartTick`; `if (convoy.HasSuperEngine) { eco.SuperEngineTripsCompleted++; eco.SuperEngineTripTicksTotal += dur; } else { eco.NormalTripsCompleted++; eco.NormalTripTicksTotal += dur; }`; затем `convoy.TripStartTick = 0`. `state.Economy != null` проверить. При `AbortTradeTrip`/возврате в `Loading` - `convoy.TripStartTick = 0`.
- `ConvoyCycle.CompleteConvoyOrders` (после `ConvoyRecord convoy = ConvoyRules.CreateConvoyRecord(state, station, kind, comp, seed);`, ~строка 211): `StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning(); MarketPhase phase = StationMarket.PhaseFor(state, t); float chance = phase == MarketPhase.Middle ? t.NpcConvoySuperEngineChanceMid : phase == MarketPhase.Late ? t.NpcConvoySuperEngineChanceLate : 0f; if (chance > 0f && ConvoyRules.Chance(state.Seed, tick, station.Id, convoy.Id, ConvoyRules.SaltSuperEngine, chance)) { convoy.HasSuperEngine = true; economy.SuperEngineConvoysBuilt++; }` (6 аргументов - G2/F1; для коалиций 0/1; `economy` уже есть в методе). `tuning` в методе сделать не-null локально.
- Начальные конвои (`StrategyInitializer`), пиратские/торговые - без флага (`HasSuperEngine=false` по умолчанию во всех 3 прямых `new ConvoyRecord`); `WarState.ConvertToPirates` при переводе конвоя в пиратов сбрасывает `convoy.HasSuperEngine = false; convoy.TripStartTick = 0;` (G1/F2 blocker: иначе валидация флага ломает сейв/50 ч после капитуляции).

## Шаг 6. Авто-игрок и 50 ч (`CompanyRules.CompanyAutoTick`, `SimHarness/Program.cs`)

- `CompanyRules.CompanyAutoTick` (только SimHarness): после выбора `from`/`bestTo` и до `TryAssembleConvoy`:
  - если `state.Company.SuperEnginesOwned == 0 && state.Company.Money >= 1000` и `StationMarket.SellsSuperEngine(state, from, tuning, out _)` и `paid = ceil(Round2(SuperEngineBasePrice) - 1e-4)`, `state.Company.Money >= paid + 2000` -> `StationMarket.TryBuySuperEngine(state, from.Id, 1, tuning, out _, out _)` (результат игнорировать, при отказе - без флага);
  - `req.SuperEngine = state.Company.SuperEnginesOwned > 0`; в 50 ч репутация A = 0 -> покупка не проходит, флаг у компании не ставится; метрики 50 ч дают NPC-конвои (шаг 5). Тест 14 покрывает покупку компанией при реп >= 25.
- `SimHarness/Program.cs`:
  - `Validate`-зеркало: новые поля компании (`<0`/`finite`), счётчики экономики (`>=0`, `SuperEngineSupplyUsed/NormalSupplyUsed` finite `>=0`), тюнинг 8.5 (те же диапазоны), конвой: `HasSuperEngine && !IsPlayerCompany && FactionId != 0 && FactionId != 1` -> invariants (S9/S10);
  - `DETERMINISM`: сравнить новые счётчики `Company.SuperEnginesOwned/Bought/Sold/Spend/SuperEngineConvoysSent`, `Economy.SuperEngineConvoysBuilt/SuperEngineTripsCompleted/SuperEngineTripTicksTotal/NormalTripsCompleted/NormalTripTicksTotal/SuperEngineSupplyUsed/NormalSupplyUsed`;
  - консоль: `MARKET superEngineBuilt={0} convoysSuperEnd={1} tripsSuper={2} avgSuperTicks={3:0.00} tripsNormal={4} avgNormalTicks={5:0.00} companyOwned={6} companyBought={7} companySpend={8:0.##} companySuperConvoys={9} supplySuper={10:0.##} supplyNormal={11:0.##}` (после `COMPANY`, строки `SIM`/`ECON`/`CONVOY`/`COMPANY` не менять); `avg*Ticks` = total/count или 0;
  - `--report`: `superEngineConvoysBuilt`, `convoysSuperEngineEnd`, `superEngineTripsCompleted`, `superEngineAvgTripTicks`, `normalTripsCompleted`, `normalAvgTripTicks`, `superEngineSupplyUsed`, `normalSupplyUsed`, `companySuperEnginesOwned`, `companySuperEnginesBought`, `companySuperEngineSpend`, `companySuperEngineConvoysSent`.
- DoD 50 ч (G7): жёсткие пороги - `superEngineConvoysBuilt > 0`, `superEngineTripsCompleted > 0`, `convoysSuperEngineEnd > 0`, `superEngineAvgTripTicks < normalAvgTripTicks`, `superEngineSupplyUsed > 0`, `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`, `per1000AvgMs <= 1`, `per1000P99Ms <= 5`; 8.3/8.4-метрики (`minA/minB`, robbed/cargoLost, 12/12 ресурсов, `companyEventsArrived`/`companyIncome`) фиксируются числами и сверяются с 8.4-прогоном `gw_sim_50h_030.json`; при отклонении x2 (Q81/грабежи/контакты) - зафиксировать причину в `audit.md`, пороги 8.3/8.4 не подгонять.

## Шаг 7. Валидация/нормализация/клон (схема v6 без bump)

- `GlobalWarState.ValidateCompany`: `SuperEnginesOwned/Bought/Sold/SuperEngineConvoysSent >= 0`; `FiniteNonNegative(SuperEngineSpend)`. Non-Main: правило прежнее (только `money==0`, S11: `CompanyActive=false`, счётчики не растут).
- `ValidateEconomy`: `SuperEngineConvoysBuilt/SuperEngineTripsCompleted/NormalTripsCompleted >= 0`; `SuperEngineTripTicksTotal/NormalTripTicksTotal >= 0`; `SuperEngineSupplyUsed/NormalSupplyUsed` finite `>= 0`.
- `ValidateStrategy` (цикл конвоев): `if (convoy.HasSuperEngine && !convoy.IsPlayerCompany && convoy.FactionId != FactionModel.CoalitionA && convoy.FactionId != FactionModel.CoalitionB) errors.Add("strategy.convoys[" + convoy.Id + "] superEngine allowed only for coalition/company convoys");` (S12; компания - `CoalitionA`, `ConvertToPirates` сбрасывает флаг - G1/F2).
- `ValidateTuning`: шаг 1.
- `NormalizeStage8`: шаг 1. `NormalizeEconomyV6`: без изменений.
- `CloneForSave`: шаг 1/2 (конвой `HasSuperEngine`+`TripStartTick`, экономика +7 полей, компания +5 полей, тюнинг +10 полей; S1-S5).
- Старые сейвы: v6 8.4 JSON без новых полей читается дефолтами (STJ оставляет initializer); v5-миграция `MigrateV5ToV6` -> `NormalizeStage8` бэкфиллит тюнинг; обычный v6-load - reject-only для невалидных новых значений (S8/S13); `StrategyHash`/`IntegrityHash` покрывают новые сериализуемые поля через полный JSON.

## Шаг 8. In-game `.test-run` сценарий Q125/Q118 (временный dev-хук)

- Хук: временный файл `src/CosmoteerGlobalWar/MarketScenario.cs` (удалить до финальной сборки), читает `gw-market.json` из каталога лога (`<profile>\Mods\globalwar\gw-market.json`, как `gw-company.json` 8.4), исполняет шаги в `StrategyRuntime.Update` на главном потоке с задержкой `startDelaySec`, лог `MARKET dev ...`. **Порядок (G3):** шаг `forceMain` выполняется ДО `AdoptCompanyMoneyBeforeTick` (в начале `Update`), деньги вводятся через новый runtime-метод `TrySetMainMoneyForDev(game, state, amount)` (ставит `PlayerState.Money = Profile.Money = Company.Money = amount`, `_companyMoneyBaseline = amount`, `_liveRevision++`; только SP/Main; удаляется вместе с хуком) - иначе `ApplyCompanyMoneyToPlayer` добавит 100000 повторно. Команды: `forceMain`, `setTick <t>` (`state.Strategy.Tick = t`), `setRep <faction> <value>` (`FactionModel.AddReputation(state.Strategy.Factions, faction, value - current)`), `market <station>`, `buyEngine <station> <n>` (через `TryExecuteCompanyCommand`/`CompanyCommandRunner` op `buy-engine`), `sellEngine <station> <n>`, `assembleEngine <from> <to>` (op `assemble` c `SuperEngine=true`, 2 транспорта + 2 эскорта; после успеха лог `superEngine=<convoy.HasSuperEngine>` через `CompanyRules.FindConvoy` - G6), `status`; каждая строка `MARKET dev step=<name> ok=... err=... owned=... money=...`.
- Сценарий (`D:\Temp\gw85_market.ps1` по образцу `D:\Temp\gw84_company.ps1`, канонический v5-сейв `D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame`, `.test-run`, `--no-audio`, станция фракции A вида `Station/Hub/Shipyard` из списка станций сейва/лога - F6):
  1. tick=43 (Early), rep A=0: `market` -> `available=false reason=early-phase`; `buyEngine` -> `ok=false err=early-phase`.
  2. `setTick 40000` (Middle), rep A=0: `market` -> `available=false reason=low-reputation`; `buyEngine` -> `ok=false err=low-reputation`.
  3. `setRep 0 25`: `market` -> `available=true reason=ok`; `buyEngine 1` -> `COMPANY op=buy-engine ok=true ... amount=25000` и `owned=1` (F3: абсолютный `money` не проверяем - его каждый тик меняют NPC-потоки A; проверяем `amount`/`owned`/`COMPANY market` строку).
  4. `assembleEngine <from> <to>` -> `COMPANY op=assemble ok=true ... convoy=<id>`, `owned=0`, `superEngine=true`.
  5. `setRep 0 0` -> `buyEngine` `low-reputation` (повторно), затем `setRep 0 25`, `buyEngine 1`, `sellEngine 1` -> `COMPANY op=sell-engine ok=true ... amount=12500`, `owned=0`, `sold=1`; отдельно `setRep 0 0` + `sellEngine` -> `low-reputation` (гейт продажи, F-пробел).
  6. Скриншот монитора `DISPLAY1` (`Get-MonRectByDevice`/`Save-ScreenRect`, как `gw84_smoke.ps1`, не `Get-WindowBox`) -> `D:\Temp\gw85_market.png`; лог `D:\Temp\gw85_market.log`.
- Финальный смоук без хука: `gw-market.json`/`gw-company.json`/`gw-scene.json` отсутствуют; `D:\Temp\gw85_smoke.ps1` по образцу `gw84_smoke.ps1`: `PATCHES applied=30 failed=0`, `BOOT ok`, `STATE migrated v5->v6 ... economy=init`, `MODE loaded schemaVersion=6 ... Observer ... money=0`, adopt 83/0, `MARKET`/`SCENE`/`COMPANY` строк 0, ошибок 0; скриншот `D:\Temp\gw85_final_smoke.png`; проверка DLL на 0 вхождений `gw-market`/`MARKET dev`/`MarketScenario` (ASCII+UTF-16); запись `specs/020-stage8/8.5-super-engine-market/game-evidence.md`.

## Шаг 9. Тесты `tests/GlobalWar.Tests/Stage85Tests.cs` (~15 `[Fact]`)

1. `Phase_TimeThresholds_And_CapitulationLate` - тики 0/35999/36000/107999/108000; `CapitulatedTick>0` -> Late при малом тике; `War=null` не бросает.
2. `Tuning_Defaults_Validate_Normalize_Clone` - дефолты; ошибки `ValidateTuning` на каждый диапазон; `NormalizeStage8` чинит невалидное, легальные нули хранит; `CloneTuning` копирует все 10.
3. `SellsGood_FactionTypePhase_Table` - Traders/Mining/Mercenaries/CoalitionA/CoalitionB/pirates; Hub/Deposit/RadarTower/Base/Shipyard/Station; Early/Middle/Late; пересечение; неизвестный ресурс.
4. `Build_Offers_Prices_Order_Deterministic` - состав/порядок списка по `ProductId`; `BuyPrice = round2(sell*1.05)` для товаров и `PriceTable`-цена; `super_engine` 25000/12500, `Available/Reason`; повтор идентичен; state не мутирован.
5. `BuySuperEngine_Refusals_Atomic` - `early-phase`, `low-reputation` (реп 24.99 / 25), `not-allowed` (пираты, B при вражде, RadarTower/Deposit), `no-station`, `bad-amount` (0, 11), `no-money` (24999); после каждого отказа `Money/Owned/Bought/Spend` без изменений.
6. `BuySuperEngine_Success_MiddleLate_Multi` - Middle и Late при реп 25; `amount=2` (50000, Owned/Bought +2, Spend 50000); `Expenses/Income` не тронуты; Allied (75) ok.
7. `SellSuperEngine_Back` - `no-super-engine`; продажа 1 из 2: `Money +12500`, `Income +12500`, `Owned 1`, `Sold 1`; гейты фазы/репутации; `bad-amount`.
8. `CompanyCommandRunner_Market_Engine_Assemble` - `market` (Summary/ok, `no-station`, `not-allowed`), `buy-engine` (`Amount=cost`), `sell-engine` (`Amount=revenue`), `assemble`+`SuperEngine`: без детали -> `no-super-engine` (атомарно: деньги/склад/списки не тронуты), с деталью -> флаг/списание/`SuperEngineConvoysSent`/`Economy.SuperEngineConvoysBuilt`; `amount` дробный/отрицательный -> `bad-amount`.
9. `ConvoySuperEngine_Faster_SameRoute` - два одинаковых конвоя (NPC A) From->To, один `HasSuperEngine=true`: до `Unloading` быстрый прибывает раньше, отношение тиков `normal/super` ≈ 2 (`[1.8, 2.2]`, допускается дискретность шага); `SpeedWithSuperEngine` = 160 vs 80; `MiningSpeed` для mining-конвоя; pinned-конвой позицию не двигает, но прибывает по допуску.
10. `ConvoySuperEngine_SupplyMultiplier` - `ConsumeTripSupplies`: 4 корабля, 0.1/корабль: normal 0.4 fuel/0.4 supplies, super 0.8/0.8 (`Stats["fuel"/"supplies"].Consumed`); нехватка на складе не блокирует; `SupplyFactor` при `HasSuperEngine=false` = 1.
11. `ConvoySuperEngine_TripStats_And_Lost` - завершённый рейс пишет `SuperEngineTripsCompleted/TicksTotal` vs `NormalTripsCompleted/TicksTotal`, среднее супер меньше; гибель конвоя компании со сверх-двигателем (грабёж с `ShipLossChance=1`/`OnConvoyDestroyed`) - деталь не возвращается (`Owned=0`), счётчики не NaN.
12. `NpcConvoySuperEngine_Roll_ByPhase` - `ConvoyCycle.CompleteConvoyOrders` с готовым заказом: Early (chance 1) -> false; Middle/Late chance 1 -> true + `SuperEngineConvoysBuilt++`; chance 0 -> false; детерминизм по seed/tick; пиратские/торговые не получают.
13. `SchemaV6_OldSave_Defaults_Clone_Hash_Validation` - JSON 8.4 без новых полей: дефолты (false/0/тюнинг 25000/25/2/36000/108000/0.25/0.5); roundtrip с `HasSuperEngine=true` сериализует поле; `ValidateState` на валидном старом сейве; негативы: отрицательные `Owned/Bought/Spend`/счётчики, NaN, тюнинг вне диапазона, `HasSuperEngine` у пирата/торговца; `CloneForSave` копирует новые поля, `StrategyHash` совпадает, `TripStartTick` не в JSON.
14. `CompanyAutoTick_BuysEngine_WhenReputationAllows` - Middle, rep A=25, money 100000, From A-станция (Station/Hub/Shipyard): `CompanyAutoTick` покупает 1 (`Owned/Bought/Spend`), собирает конвой с `HasSuperEngine=true`, `Owned 0`, `SuperEngineConvoysSent=1`; rep 0 -> без покупки и флага; money 1000 -> без покупки; `from`-депо (Deposit) -> без покупки.
15. `Determinism_Repeat_And_Shuffle` - повтор `Build`/`TryBuy` идентичен; шафл `state.Convoys`/`state.Stations` перед `StrategySim.Tick` даёт тот же результат по конвоям со сверх-двигателем (скорость/счётчики рейсов не зависят от порядка).
16. `Capitulation_ConvertsSuperConvoy_ClearsFlag` (G1/F2) - конвой коалиции с `HasSuperEngine=true` и `TripStartTick>0` после `WarSystem.ConvertToPirates`/капитуляции: `FactionId=2`, `HasSuperEngine=false`, `TripStartTick=0`, `ValidateState` проходит.
17. `Market_NullFactions_DeadStation_SellGate_SupplyUsed` (F4/F8/G8/F5) - `SellsSuperEngine` при `Factions=null` -> `not-allowed`; `Build` для мёртвой/пиратской станции: все офферы `Available=false reason=not-allowed`; продажа при репутации ниже порога -> `low-reputation` без мутаций; `TryBuy/TrySell` с экстремальной `SuperEngineBasePrice` -> отказ без Infinity; `ConsumeTripSupplies` пишет `SuperEngineSupplyUsed`/`NormalSupplyUsed` раздельно (super = 2x normal).
18. `CommandRunner_AmountInfinityNaN` (G4) - `buy-engine`/`sell-engine` с `Amount=+Infinity`/`NaN`/`0.5`/отрицательным -> `bad-amount`, состояние не мутировано.

## Шаг 10. Доки и ворота

- `docs/Tech_Economy.md` §13 «8.5 (031): рынок станции StationMarket и Q125»: фазы/порог/цены/таблица товаров, `TryBuy/TrySellSuperEngine`, ops контракта (`market`/`buy-engine`/`sell-engine`/`assemble`+`SuperEngine`, отдельная строка `COMPANY market ...`, формат `COMPANY op=` не меняется), Q125 A+D, владение, non-Main счётчики не растут (S11), v6-load reject-only (S13), границы 9/12; §10 «Что дальше» обновить (снять Q125).
- `docs/Tech_Base.md`: Q118 (флаг конвоя, `ConvoySuperEngineSpeedMultiplier`/`SupplyMultiplier`, ссылка на 7.1 `BoostMath`/потолок x10, без группового разгона 10.1), снять Q125 из «отложенных идей» (строка 106).
- `docs/Tech_Factions.md`: репутация как вход рынка Q125 (порог `Friendly=25`, рост через `ApplyPlayerAction`), без изменения тиров.
- `docs/Tech_Convoys.md` §11 (F10; §10 занят «Границы»): `HasSuperEngine`, скорость/расход, NPC-ролл по фазам, `ConvertToPirates` сброс флага, статистика рейсов, потеря детали, флаг только abstract (физика - `BoostManager`).
- `docs/Tech_Sim.md` §24: 50 ч/метрики `MARKET`.
- `README.md` (кратко: Q125/Q118), `specs/020-stage8/breakdown.md` 8.5 `[x]` + «Статус 8.5 на 01.01.2027» с числами, `specs/020-stage8/8.5-super-engine-market/{audit.md,reports/INDEX.md,game-evidence.md}`, `AGENTS.md` (<=60 строк; в строку 17 дописать 8.5).
- Порядок ворот: Goldfish плана (2 линзы: корректность+полнота, интеграция) -> правки -> багхант старых швов (уже запущен: деньги/репутация, буст/Q118, схема v6; триаж в `audit.md`) -> реализация шагов 1-10 -> `build.ps1` -> 50 ч (`D:\work\tools\longrun.ps1`, отчёт `D:\Temp\gw_sim_50h_031.json`, `--determinism`) -> `.test-run` сценарий + смоук (хук удалён) -> пост-кодовый багхант (бесплатные) -> `reviewer` + Goldfish drift-check (`hy4-flash`) -> `install-mod.ps1` (игра закрыта) -> коммит/push -> `memory_store`.

## Риски и отложенное

- UI магазина/кнопки - 9/12; верфь-деталь (`11b`) - вне 8.5 (редактор всегда доступен, Q125 D); групповой разгон конвоев 10.1 - нет; цены обычных товаров от репутации - 9/12; баланс цены 25 000 и множителей 2.0 - простые константы (легко поправить в `StrategyTuning`).
- 50 ч: NPC-конвои со сверх-двигателем после 10 ч могут ускорить торговлю/грабежи (рейды зависят от времени в пути) - следить, чтобы 8.3-метрики (`minA/minB >= 30`, robbed/cargoLost, 12/12 ресурсов) остались в норме; при отклонениях - не ломать пороги, а зафиксировать числа.
- `TripStartTick` runtime-only: после загрузки сейва первый рейс может не попасть в статистику (старт 0) - допустимо, счётчики не обязаны быть полными, только детерминированными.
