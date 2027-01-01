# 8.5 (итерация 031): аудит

Дата: 01.01.2027. База: `eb5cd99` (8.4 закрыт). Требования: `requirements.md`. План: `plan.md`.

## Статус

- `requirements.md`, `plan.md` написаны (01.01.2027, ~05:20).
- 5 отчётов плана получены и оттриажированы (`reports/INDEX.md`): iceman-01 (M-01..M-09), iceman-02 (Q118-01..09), iceman-03 (S1..S14), goldfish-plan-integration (G1..G8), goldfish-plan-correctness (F1..F10; файлы двух линз Goldfish в `reports/` не сохранялись - находки в таблицах `audit.md:40-67`, перепроверены в `reports/goldfish-plan-r2.md`); план раунда 2 исправлен, Goldfish r2 - no blocker/major.
- Pre-fix 8.1-8.4 (M-01..M-06, Q118-01) и шаги 1-7 реализованы; после пост-кодовых фиксов `Stage85Tests` 19 `[Fact]`, 724/724 тестов, `build.ps1` зелёный.
- 50 ч конечная сборка `D:\Temp\gw_sim_50h_031.json` (лог `D:\Temp\longrun\gw85c_sim50h.log`, до фиксов B1/B2 `gw85b_sim50h.log` - тот же хэш): `DETERMINISM ok hash1=hash2=c09df292ffa35231`, `invariants=0 negative=0 nan=0 outside=0`, `per1000AvgMs=0.5166`/`per1000P99Ms=1.3387` (до пост-кодовых фиксов 0.4711/1.0909; оба в бюджете <=1/<=5), `MARKET superEngineBuilt=3 convoysSuperEnd=3 tripsSuper=306 avgSuperTicks=500.63 tripsNormal=9930 avgNormalTicks=611.87 supplySuper=628.5 supplyNormal=9928.03`, 8.3/8.4-метрики не изменились (`minA=33 minB=33`, `robbed=7`, `cargoLost=3350.275`, `convoysBuilt=47`, `companyIncome=88531.09`, `companyEventsArrived=419`, `companyConvoysArrived=419`, `capitulationTick=50185`, `winner=0`, 12/12 ресурсов >0). DoD рынка/буста выполнен.
- In-game `.test-run` сценарий: `game-evidence.md` (`D:\Temp\gw85_market.log`/`.png`); хук удалён; финальный смоук повторён после пост-кодовых фиксов (`D:\Temp\gw85_final_smoke.log`/`.png`): 30/0, v6 (миграция v5->v6), Observer money=0, adopt 83/0, `MARKET`/`COMPANY`/`SCENE`=0, dev-строк в DLL 0.
- G2-перемер не требуется: новых Harmony-патчей/спавна/изменения кадрового пути материализации/демата нет (только Core-тик конвоев/рынок, ops адаптера, валидация и лог-строка `COMPANY market`); замеры 50 ч в пределах бюджета (`per1000AvgMs=0.5166`, `per1000P99Ms=1.3387`).
- Финальные DLL: `GlobalWar.dll` 447488 Б `0F8E5A53CF4CC45054F1426ED23FA1ACF0913D8316E716184791DB80609E31CE`, `A_GlobalWarCore.dll` 401920 Б `121793EF0D8AA6207853040190A10328A147D538B75A83A6B0988A673BDA9E60`.
- Goldfish drift-check (`reports/goldfish-drift.md`): no blocker/major; 3 minor + 2 nit (документационный дрейф) - все исправлены (`reports/INDEX.md`, `audit.md:8`, `requirements.md:57,68,76,82,87`, `README.md:17`).
- Пост-кодовые ворота: `reviewer` - 0 blocker/major (2 minor + 2 nit исправлены); багхант iceman-04 - 0 blocker/major (3 minor: 1 принят по спеке, 1 исправлен, 1 принят); багхант iceman-05 - 0 blocker, 1 major (B1) + 1 minor (B2) исправлены. Итог: 1 major + 5 minor/nit исправлено, 2 minor приняты (обоснование ниже).
- Ожидают: пересборка/724 тестов, повторный 50 ч, повторный смоук `.test-run`, `install-mod.ps1`, коммит/push, `memory_store`.

## Триаж находок

### iceman-01 (`reports/iceman-01-money-reputation.md`, деньги/репутация/ручная торговля 8.1-8.4)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| M-01 | major | да, `CompanyTrade.cs:47-49,184` (`TryManualBuy`: `cost=Round2(qty*buy)`, `(int)Ceiling(cost)` без finite-guard) | **fix** (pre-fix 8.5): при `!IsFinite(cost) \|\| cost >= MaxMoney` -> `bad-amount`; ограничить `qty` потолком `100_000f` |
| M-02 | major | да, `CompanyCycle.cs:114-129` (`paid` может быть > `payLimit` после мутации) | **fix**: считать `paid` до `TakeStock` (qty -> cost -> paid), при `paid > payLimit` уменьшить `qty` до `floor(payLimit/buy)`; finite-guard |
| M-03 | major | да, `CompanyTrade.cs:92-113` (продажа из конвоя списывает весь `qty`, остаток в `RecordLost`) | **fix**: из трюма списывать только `added` (`sold=added`), остаток остаётся в конвое; Lost не писать |
| M-04 | minor | да, `PriceTable.cs:63-68` (нет проверки результата после Round) | **fix**: `if (!IsFinite(r) \|\| r <= 0f) return 0f;` |
| M-05 | minor | да, `GlobalWarState.cs:917-936` (ключи 0..5 не обязательны) | **fix** после проверки порядка validate/normalize на старых сейвах; иначе гейт 8.5 читает missing как 0 |
| M-06 | minor | да, `GlobalWarState.cs:255-256` (ключи `station.Inventory` не проверяются) | **fix**: `ValidCargoKeys` и для `station.Inventory` |
| M-07 | minor | нет (ложное): `AdoptCompanyMoneyBeforeTick` (`StrategyRuntime.cs:254-258`) уже ставит `_companyMoneyBaseline = 0` для non-Main до ветки 596-599 | false, без правки |
| M-08 | nit | да, `CompanyRules.cs:153-156` (экипировка по sell-цене, груз по buy) | отложено: баланс 8.4, менять в 8.5 не будем (запись в доках 8.5) |
| M-09 | nit | да, `EconomyCycle.cs:39-47` (`PriceAt` unknown -> 0) | принято: `StationMarket` вызывает `PriceAt` только для `ResourceCatalog.All`, unknown не принимает |

### iceman-02 (`reports/iceman-02-boost-q118.md`, буст 7.1/Q113 × конвои Q118)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| Q118-01 | major | да, `StrategySim.MoveTowardPinned` (tolerance от `speed`): при множителе 2.0 (160 < 2500) сейчас не влияет, но хрупко | **fix**: для pinned tolerance от `PinnedArrivalMeters`, не от speed (или `speed` только для non-pinned) |
| Q118-02 | major | да, 4 захардкоженных сайта скорости (`:694,:734,:880,:914`) | **fix** (план шаг 5): единый `ConvoyRules.SpeedWithSuperEngine` во всех 4 сайтах |
| Q118-03 | major | да, 3 сайта `ConsumeTripSupplies` на вылет; возврат не платит | **fix**: множитель в `ConsumeTripSupplies` (все 3 сайта), нет расхода на возврат - задокументировать |
| Q118-04 | major | да, `StrategyRuntime` гасит AI-буст конвоев (`AllowAiBoost=false`), ручной не гасит | принято как дизайн: флаг записи - abstract-sim; физика - `BoostManager` по деталям (7.1); зафиксировать в доках |
| Q118-05 | major | да, `CloneForSave` ручной (`StrategyRecords.cs:330-352`) | **fix** (план шаги 1-2): `HasSuperEngine` в клоне; тест 13 |
| Q118-06 | major | да, 5 мест создания `ConvoyRecord` (фабрика, 3 в `StrategyInitializer`, клон) | **fix**: дефолт `false` во всех; фабрика/клон покрывают Q118 |
| Q118-07 | minor | да, ускорение сокращает тики в `EnRoute` => меньше рейд-роллов | принято: дизайн-эффект, следить за 8.3-метриками в 50 ч |
| Q118-08 | minor | да, pinned-конвой синкается с lead-ship, позицию abstract не двигает | принято: физика = `BoostManager`, флаг только abstract |
| Q118-09 | minor | да, ручной буст конвойного корабля допустим, AI подавлен runtime | задокументировать в `Tech_Base.md`/`Tech_Convoys.md` |

### goldfish-plan-integration (`reports/goldfish-plan-integration.md`, линза «интеграция и детерминизм»)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| G1 | blocker | да, `WarState.ConvertToPirates` (`:448-451`) не сбрасывает флаг, а `ValidateStrategy` его запретит -> сейв после капитуляции падает | **fix (план шаг 5/7)**: `convoy.HasSuperEngine = false` в `ConvertToPirates`; зеркало в `Validate`; тест 13/15 |
| G2 | major | да, `Chance` 6 аргументов (`ConvoyRules.cs:30`) | **fix**: `chance` шестым аргументом (план + requirements) |
| G3 | major | да, `forceMain` в `Update` после `AdoptCompanyMoneyBeforeTick` даст двойной доход 100000 | **fix (план шаг 8)**: деньги Main-хука вводить через runtime-метод с синхронизацией `_companyMoneyBaseline`/`PlayerState.Money`, не прямой записью |
| G4 | minor | да, `cmd.Amount=+Infinity` проходит проверку `Floor(x)==x` | **fix**: `float.IsFinite(cmd.Amount) &&` в разборе `Amount` |
| G5 | minor | да, противоречие `:65`/`:82` по `summary=` | **fix**: `summary=` только для `market`; `status`/`assemble` формат 8.4 не менять, обновить `Tech_Economy.md` |
| G6 | minor | да, флаг конвоя не виден в логе | **fix**: хук логирует `superEngine=<HasSuperEngine>` после `assembleEngine` (через `FindConvoy`) |
| G7 | minor | да, DoD жёстко требует 8.3/8.4-метрики, которые x2 меняет | **fix**: порог жёсткий только `invariants=0`/`DETERMINISM ok`/DoD рынка; 8.3/8.4-метрики фиксируются числами и сверяются с 8.4-прогоном |
| G8 | minor | да, `Build` не проверяет живую/разрешённую станцию для 12 ресурсов | **fix**: для мёртвой/пиратской/неразрешённой станции все офферы `Available=false, Reason=not-allowed` |

### goldfish-plan-correctness (`reports/goldfish-plan-correctness.md`, линза «корректность и полнота»)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| F1 | blocker | да, `Chance` 6 параметров | **fix**: то же, что G2 (6-й аргумент `chance`) |
| F2 | blocker | да, `WarState.ConvertToPirates` + валидация флага | **fix**: то же, что G1; сбрасывать `HasSuperEngine=false; TripStartTick=0` |
| F3 | major | да, `AdoptCompanyMoneyBeforeTick`/`ApplyPlayerMoneyFromEconomy` меняют `Company.Money` каждый тик (NPC-потоки A) | **fix (шаг 8)**: сценарий проверяет `COMPANY op=... amount=25000`/`owned=1`/`superEngine=true`, не абсолютный кошелёк |
| F4 | minor | да, `SuperEngineBasePrice` без верхней границы -> `Income=Infinity` | **fix**: предел `[1, 10_000_000]` в `ValidateTuning`; в `TryBuy/TrySell` finite-check результата до мутаций |
| F5 | minor | да, `Consumed` суммирует все конвои; «тратят больше» юнит-тестом | **fix**: счётчики `EconomyState.SuperEngineSupplyUsed`/`NormalSupplyUsed` (float, fuel+supplies super/normal конвоев) в `ConsumeTripSupplies`; отчёт/MARKET/валидация/клон |
| F6 | minor | да, `CompanyAutoTick` берёт любую A-станцию (Base/Deposit/RadarTower не продают) | **fix**: тест 14 с одной подходящей станцией; хук фильтрует `FactionId==0 && Kind in {Station,Hub,Shipyard}` |
| F7 | minor | да, противоречие по формату лога | **fix**: `COMPANY op=` не менять; отдельная строка `COMPANY market station=... phase=... super_engine=... available=... reason=... goods=...` при `op=market && ok` |
| F8 | minor | да, `FactionModel.GetReputation` при `state.Factions==null` бросает | **fix**: `state.Factions?.Reputation != null` в `SellsSuperEngine`, иначе `not-allowed` |
| F9 | nit | да, `requirements.md:55` `bad-station` vs план `no-station` | **fix**: requirements -> `no-station` |
| F10 | nit | да, `Tech_Convoys.md` §10 занят, 8.4 = §9 | **fix**: 8.5 = §11 |

### iceman-03 (`reports/iceman-03-schema-v6.md`, схема v6: клон/валидация/нормализация/хэш/SimHarness; самопроверка проверяющего подтвердила)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| S1 | major | да, ручной клон конвоя `StrategyRecords.cs:330-356` | **fix** (план шаги 1-2): `HasSuperEngine` в клоне |
| S2 | minor | да, runtime-поле не копируется клоном | **fix**: `TripStartTick` копировать в `CloneForSave` (snapshot эквивалентен), но `[JsonIgnore]` |
| S3 | major | да, `CloneCompany` ручной | **fix**: +5 полей |
| S4 | major | да, `CloneEconomy` ручной | **fix**: +5 счётчиков (+2 `SupplyUsed`) |
| S5 | major | да, `CloneTuning` ручной | **fix**: +10 полей |
| S6 | major | да, `ValidateCompany` без новых полей | **fix** (шаг 7) |
| S7 | major | да, `ValidateEconomy` без новых полей | **fix** (шаг 7) |
| S8 | major | да, `ValidateTuning`/`NormalizeStage8` без 8.5; v6-load зовёт только `NormalizeEconomyV6` | **fix**: диапазоны в `ValidateTuning`; `NormalizeStage8` - бэкфилл для миграций; v6-load - reject-only (S13) |
| S9 | major | да, SimHarness mirror/compare/report неполны | **fix** (шаг 6): новые поля в validate-зеркало, DETERMINISM, отчёт |
| S10 | minor | да, нет зеркала экономики/тюнинга | **fix** (шаг 6): добавить |
| S11 | minor | да, non-Main ограничен только `money==0` | принято: в non-Main `CompanyActive=false`, счётчики не растут; правило non-Main не расширяем (документировать в `Tech_Economy.md`) |
| S12 | minor | да, правило флага не задано | **fix**: `ValidateStrategy` - флаг только у конвоев коалиций 0/1/компании (шаг 7), тест 13 |
| S13 | nit | да, v6-load reject-only | принято, задокументировать |
| S14 | nit | да, clone-тесты не ловят пропуск новых полей | **fix**: тест 13 (ненулевые поля -> clone/roundtrip/hash) |

## Отклонения реализации от плана

- `ConvoyRecord.TripStartTick`: вместо `[JsonIgnore]` (план раунда 1/2) поле сериализуется с `WhenWritingDefault` (0 не пишется). Причина: существующий тест `StrategyTests.Tick_DeterministicAfterJsonRoundtrip_ContinuationMatches` упал - live-состояние помнит старт активного рейса, после JSON-roundtrip он терялся и счётчики рейсов расходились (хэш продолжения разный). Валидация: `0 <= TripStartTick <= strategy.Tick`; `CloneForSave` копирует; старые сейвы без поля получают 0. Схема v6 без bump (новое поле с дефолтом). `Tech_Economy.md` §13 отражает факт.
- `StationMarket.Build`: для мёртвой/неразрешённой станции `Reason` у `super_engine` приведён к `not-allowed` (как у товаров, G8), а не к `no-station`, который возвращает `SellsSuperEngine`/`TryBuy` для несуществующей/мёртвой станции.
- `StationMarket` цены (`reviewer-8.5` нит + добор): базовая цена `super_engine` округляется до целых монет (`Round AwayFromZero`), продажа тоже в целых монетах; `TryBuySuperEngine` возвращает `cost = paid` (фактическое списание). При дефолтах (25000 / 0.5) числа прежние (25000 покупка, 12500 продажа), оффер/списание/дельта кошелька/`Amount` совпадают всегда. Тест `SuperEngine_FractionalPrice_CostAndRevenueMatchWalletDelta`.
- `SellsGood` (`reviewer-8.5` minor): `Hub`/`Deposit`/`Base` определены типом и не пересекаются с маской фракции (кроме пиратов/неизвестной фракции); `Station`/`Shipyard` - пересечение с фракцией. `requirements.md` и `Tech_Economy.md` §13 обновлены. Следствие: у коалиционных `Deposit` появился товар `ore`, у `Hub` добывающих компаний - все 11 trade goods.

## Пост-кодовые ворота (01.01.2027)

### reviewer-8.5 (`reports/reviewer-8.5.md`)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| R1 | minor | да, `SellsGood`: маска фракции раньше типа -> коалиционный `Deposit` пустой | **fix**: тип-определённые `Hub`/`Deposit`/`Base` до фракции (пираты/прочие - пусто), `Station`/`Shipyard` пересечение; тесты в `SellsGood_FactionTypePhase_Table` |
| R2 | minor | да, `CompanyCycle.BuyGood`: `paid` от округлённого `qty`, `TakeStock` мог взять меньше при запасе >3 знаков | **fix**: `willTake = min(available, Round3(qty))` до оплаты; после `TakeStock` при `taken != willTake` оплата пересчитывается от `taken` (<= `payLimit`) |
| R3 | nit | да, `NormalizeStage8`: при `mid > 108000` и мусорном `late` подставлялся дефолт 108000 < mid | **fix**: `late = Math.Max(d.MarketLatePhaseTick, mid)`; тест в `Tuning_Defaults_Validate_Normalize_Clone` |
| R4 | nit | да, дробный `SuperEngineBasePrice`: `cost=Round2(base*amount)` vs `paid=ceil` | **fix**: целые монеты базовой/продажной цены + `cost = paid`; тест `SuperEngine_FractionalPrice_CostAndRevenueMatchWalletDelta` |

### iceman-04 (`reports/iceman-04-post-market.md`)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| M4-1 | minor | да, `SellsSuperEngine`: мёртвая станция -> `no-station` в `TryBuy/TrySell`, а `Build`/`market` -> `not-allowed` | принято по спеке: `requirements.md:55` (мёртвая = `no-station` для покупки/продажи) и G8 (`Build` - все офферы `not-allowed`); не баг |
| M4-2 | minor | да, `TrySellSuperEngine` при `fraction=0` мутирует без дельты денег, а `StrategyRuntime` не поднимает `_liveRevision` | **fix**: `IsMutatingCompanyOp` - успешный `assemble/sell/buy/buy-engine/sell-engine` с нулевой дельтой тоже `_liveRevision++` (сброс кэша хэша/заголовка) |
| M4-3 | minor | да, `CompanyRules.CompanyAutoTick`: покупка детали может остаться без сборки при нехватке на операционные | принято: состояние консистентно (деталь в `Owned`, деньги списаны, счётчики сходятся), деталь используется на следующем тике; меняет баланс авто-игрока - не трогаем |

### iceman-05 (`reports/iceman-05-post-convoy-schema.md`)

| ID | sev | проверено по исходнику | решение |
|---|---|---|---|
| B1 | major | да, `ValidateCompany`: нет инварианта `Owned == Bought - Sold - ConvoysSent`, а зеркало SimHarness (`Program.cs:1333`) его проверяет -> битый сейв проходит валидацию | **fix**: добавлена проверка в `ValidateCompany`; тест в `Market_NullFactions_DeadStation_SellGate_SupplyUsed` |
| B2 | minor | да, `ConvoyRoutes.RerouteOnDanger`: inline-abort не сбрасывал `TripStartTick` (в `AbortTradeTrip` сбрасывается) | **fix**: `convoy.TripStartTick = 0;` в abort-ветке |
