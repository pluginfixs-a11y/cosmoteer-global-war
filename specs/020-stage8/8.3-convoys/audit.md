# 8.3. Конвои 30+ на сторону (итерация 029): аудит

Дата начала: 31.12.2026. База: `a117426` (8.2 закрыт). Требования: `requirements.md`; план: `plan.md`.

## План 8.3 (Goldfish до кода)

Раунд 1, 3 линзы (`hy4-flash#high`) + багхант плана (`iceman-contributor-free`). Отчёты: `reports/goldfish-plan-*.md`, `reports/bughunt-plan-convoys.md`.

### Подтверждено по исходникам (раунд 1 -> правки плана)

| находка | источник | вердикт | правка в plan.md |
|---|---|---|---|
| Q81 `Aborted=true, State=Returning` и возврат груза в недостижимом `case Unloading` (`StrategySim.cs:493-499`) | completeness #1 | подтверждено | возврат груза и `Aborted=false` в `case Returning` по прибытии на `from`; при `Aborted` не требовать живой `to` |
| `RetargetStationReferences` (`StrategySim.cs:1626-1651`) меняет концы конвоя, не очищая `Route` -> `invariants=1` | completeness #2 | подтверждено | при смене `From/ToStationId` очищать `Route`/`RouteIndex`/`Aborted` |
| `RerouteOnDanger` от `FromStationId` и `RouteIndex=1` разворачивает конвой на 2-м хабе; двойной вызов (в `case EnRoute` и в `TickConvoys`) | completeness #4, codetruth #1 | подтверждено | обход от текущей позиции/следующего узла, один вызов в `TickConvoys`, счётчик только при фактической смене маршрута |
| Двойной вызов `TryRobInTransit` (внутри `TickTradeConvoy` и в `TickConvoys`) | codetruth #1 | подтверждено | один вызов в `TickConvoys` для `EnRoute` |
| `ResolveRealBattle` (`StrategySim.cs:1959`) без `StrategyTickContext`, вызывается из runtime (`StrategyRuntime.cs:3304`) вне тика -> алерт реального боя не доходит до `TickAlerts` | completeness #5 | подтверждено | `RollBattleRobbery`/`ResolveRealBattle` принимают `List<ConvoyAlert>?`, runtime вызывает `ConvoyCycle.TickAlerts` после `ApplyRealBattleResolutions` |
| `PlanTrip` выдавал `hash % count` по всем назначениям, включая угрожаемые | completeness #6 | подтверждено | сначала фильтр `!IsStationThreatened`, fallback на все только если безопасных нет |
| Эскорты `Medium`, а стоимость `GetShipCost(Small, Escort)` -> занижение x4 | completeness #7 | подтверждено | `ShipClass.Medium` в фабрике и в `GetShipCost` |
| `CloneForSave`/`CloneEconomy`/`CloneTuning` в `StrategyRecords.cs:241/428/481`, ручное копирование | codetruth #3 | подтверждено | явный список новых полей в `StrategyRecords.cs`, тест клона |
| Дубль события `ConvoyRaided` при грабеже и гибели в одном тике (`StrategySim.cs:214, 2181`) | codetruth #4 | подтверждено | `OnConvoyDestroyed` без события; `ApplyRaid` подавляет событие, если конвой уже уничтожен/событие было |
| `StrategyRuntime.cs:1135-1149` ведёт pinned-конвой на `ToStationId`/`FromStationId`, игнорируя `Route[RouteIndex]` | codetruth #2 | подтверждено | адаптер включён в объём: цель pinned-конвоя из `Route[RouteIndex]` (пусто -> `ToStationId`) |
| Сброс `ConvoyResponseUntilTick` только в ветке прибытия, а Patrol-веток в `TickFleets` пять (`:356, 389, 415, 421, 444`); guard AI нужен в `FindNearestFleet`, цикле атаки, снятии `HuntPlayer` | completeness #8-9, codetruth #5 | подтверждено | сброс во всех ветках снятия приказа; guard в перечисленных точках; из `DecidePirates` убрать |
| G2-перемер обязателен (`breakdown.md:59`: 8.3 конвои названы прямо) | completeness #3 | подтверждено | вернуть временный хук `G2Scenario` из `1fcd754`, 3 повтора x 7 сцен на `.test-run`, записать в `Tech_Perf.md`/`audit.md`, хук удалить до коммита |
| `NewShip` (`StrategyInitializer.cs:402`) тянет чертёж из `SplitMix64 rng` | codetruth #6 | подтверждено | фабрика принимает `SplitMix64 rng` |
| `NormalizeStage8` только при миграции v5->v6; v6-сейв идёт через `NormalizeEconomyV6` -> `EnsureEconomy` | codetruth #7 | подтверждено | бэкфилл `ConvoyOrders`/`NextConvoyOrderId` в `EnsureEconomy`; тюнинг v6 из дефолтов STJ |
| В `SimHarness` два зеркала: `Validate` и `ValidateEconomy`, тюнинг в `Validate` | codetruth #8 | подтверждено | зеркалить в обоих |
| Выбор гибнущего корабля противоречив | completeness #10, codetruth #9 | подтверждено | max Id среди эскортов, иначе max Id среди транспортов |
| `TickContacts` только открывает pending-пары, решает `ResolveRealBattle` | codetruth #10 | подтверждено | явно: рейд в pending-паре только в `ResolveRealBattle` |
| Капитуляция B (в 8.2-базе `capitulatedB=true`, `capitulationTick=171343`) по O-8 превращает её конвои и верфи в пиратов -> `convoysMinB>=30` на всём прогоне недостижимо | design blocker | подтверждено (`WarState.cs:292,328-443`, `gw_sim_50h_028.json`) | `SimHarness` считает `minA/minB` только пока фракция не капитулировала (`!IsCapitulated`), в отчёте `capitulatedA/B`; `TryOrderConvoys` пропускает капитулировавших; сноска в `breakdown.md:125`/`audit.md`/`Tech_Convoys.md` |
| Q81 не проверяет коридор участка (пират в середине участка вне 25 км от узлов) | design major | подтверждено | `IsCorridorThreatened` (point-to-segment) в `RerouteOnDanger`, опасные рёбра в `ComputeRoute(avoidDanger=true)` |
| `ApplyRaid(cause=battle)` + `OnConvoyDestroyed` двойной `ConvoysRobbed`/события | design major | подтверждено | `ConvoysRobbed` только в `ApplyRaid`; `OnConvoyDestroyed` без счётчика и события; событие только если конвой жив (иначе `convoy-lost` от `NotifyShipsLost`/чистки) |
| Q81 abort: списанный на погрузке `TradeCost` не компенсируется | design major | подтверждено (`StrategySim.cs:702`, `EconomyCycle.AddTradeCost`) | при возврате груза в `from` начислять `AddTradeRevenue` на принятое по цене `from` (компенсация, overflow -> `Lost`) |
| Угрозы для маршрутов без кэша — риск перф-бюджета | design major | подтверждено | обязательный кэш `ThreatenedStationsScratch` в `StrategyTickContext` раз в тик |
| `TickTradeConvoy` ранний `return` при мёртвой/чужой `From` -> конвой застывает, но считается в `live` | design major, economy #4 | подтверждено (`StrategySim.cs:493-506`) | перепривязка `From` к живой станции фракции; нет станции -> удаление конвоя с `Lost`/событием (`cause=no-endpoints`), чтобы не держать мёртвые в `live` |
| `LoadGood` клампит 40/товар при ёмкости `40*transports` | design minor, economy #3 | подтверждено (`StrategySim.cs:653,690`) | лимит `max(40, capacity*0.5)`: 2 транспорта — как в тесте 8.1 (40+40), 4 — полная ёмкость (80+80) |
| Валидация `Route` не проверяет `RouteIndex` при пустом, `DestroyedAtTick`, `Shipyard` у `ConvoyOrders` | design minor | подтверждено | добавлено в шаг 8 и зеркала `SimHarness` (`Validate` + `ValidateEconomy`) |
| Роллы: cast `(ulong)tick`, salt | design nit | подтверждено | единый `Roll(seed, tick, a, b, salt)` |
| Двойной учёт/событие при гибели конвоя (`NotifyShipsLost` + чистка + `ApplyRaid`) | bughunt-plan blocker | подтверждено (`StrategySim.cs:210-218, 2177-2183`) | один `OnConvoyDestroyed` (только `Lost`/`ConvoyCargoLost`), `ConvoysRobbed` только `ApplyRaid`, событие только при живом конвое |
| `ResolveRealBattle` без `ctx`/`tuning` для грабежа | bughunt-plan major | подтверждено (`StrategySim.cs:1959`) | необязательный `List<ConvoyAlert>? alerts`, `tuning = state.Tuning ?? new StrategyTuning()`, runtime вызывает `TickAlerts` после резолюций |
| `IsPirateRegion` по любому asteroid field = почти весь мир | bughunt-plan major | подтверждено (`StrategyInitializer.cs:276-301`, 34 поля) | пиратский район = окрестности живых пиратских баз (8) |
| Реакция патруля могла угнать атакующий/оборонительный флот | bughunt-plan major | подтверждено (`StrategicAI.cs:118-128, 160`) | фильтр: только `Patrol` или патрульный `EnRoute` (цель в `PatrolRadiusMeters` от `PatrolCenter`), `TargetStationId==0`, `!HuntPlayer`, не pending; guard AI в `FindNearestFleet` и цикле атаки |
| Пополнение: стоимость эскорта `Small` vs корабль `Medium` | bughunt-plan major | подтверждено | `ShipClass.Medium` в фабрике и `GetShipCost` |
| Неполный клон/схема новых полей | bughunt-plan major | подтверждено | явный чеклист в `StrategyRecords.cs` + тесты 13-14 |

## Багхант старых швов (до кода 8.3)

### `reports/bughunt-old-adapter-stage7.md` (`beam-contributor`, готов)

| находка | вердикт | действие |
|---|---|---|
| `CaptureSummary` (`StrategyRuntime.cs:706,2152,2264,2612`) перезаписывает `ShipRecord.Cargo` нативными ресурсами у конвойных кораблей | подтверждено | в 8.3: для конвойных привязок `CaptureSummary` не трогает `Cargo` (параметр/флаг вида записи) |
| `StrategySim.cs:202-220` удаление конвоя с 0 кораблей не списывает остаток `ConvoyRecord.Cargo` в `Lost`/`ConvoyCargoLost` | подтверждено | входит в 8.3 (`OnConvoyDestroyed`) |
| `StrategySim.cs:1040-1075` абстрактный бой конвоя не применяет грабёж | подтверждено | входит в 8.3 (`RollBattleRobbery`) |
| minor: `SyncLivePositions` lead при потере | отложено (minor) | не блокер 8.3; проверить в 8.3, если pinned-конвой с маршрутом замирает |
| minor: `NormalizeEconomyV6` при null `Economy` | отложено осознанно (8.2 fail-closed) | без изменений |
| minor: Observer deband при смене якоря | отложено (minor) | без изменений |
| quickwin: лог id при null в `EnsureSortedLists` | отложено | без изменений |

### `reports/bughunt-old-economy-convoys.md` (`iceman-contributor-free`, готов)

| находка | вердикт | действие |
|---|---|---|
| major: груз конвоя не уходит в `Lost` при уничтожении (`StrategySim.cs:211-217, 2179-2183`) | подтверждено | входит в 8.3 (`OnConvoyDestroyed`) |
| major: salvage берёт `ship.Position` вместо `loss.Position` (`StrategySim.cs:2189-2191`, `EconomyCycle.cs:200-231`) | подтверждено, вне 8.3 | отложено (не блокер 8.3; позиции кораблей стратегически не синхронизируются — отдельная правка salvage-позиции, записать в audit 8.4/бэклог) |
| minor: `LoadGood` cap 40/товар | подтверждено | исправлено в 8.3 (`max(40, capacity*0.5)`) |
| minor: конвой с dead-end замирает с грузом | подтверждено | исправлено в 8.3 (перепривязка/удаление с `Lost`) |

Ложные: `DestroyStation` идемпотентен, сплит страховки точный, двойного salvage нет, `TradeGoods` ⊂ `ResourceCatalog`.

### `reports/bughunt-old-schema-money.md` (`iceman-contributor-free`, готов)

| находка | вердикт | действие |
|---|---|---|
| major: `NormalizeEconomyV6` (`GlobalWarState.cs:1361-1379`) не восстанавливает null `Economy`/`Tuning`/`Deposits`/`ShipOrders` для v6-сейвов | подтверждено; null `Economy` оставлен fail-closed осознанно (8.2), отсутствующие ключи 8.3 покрыты дефолтами STJ + `EnsureEconomy` (`ConvoyOrders`, `NextConvoyOrderId`) | без изменения политики; тест 13 проверяет v6-сейв 8.2 без полей 8.3 |
| major: денежный хук (`StrategyRuntime.cs:193-216`) двигает baseline на полную сумму при cap/нуле -> потеря дельты | подтверждено, вне 8.3 DoD, но мелкая правка в затронутом хуке | в 8.3: baseline += фактически применённая дельта (`newMoney - oldMoney`), `Floor` целой части |
| minor: `CloneForSave` нормализует null `Tuning/Factions` при null `Economy` | отложено (политика 8.2) | без изменений |
| minor: `SimHarness.ValidateEconomy` расходится с реальным валидатором | подтверждено | при правке зеркал 8.3 не ломать; расхождение `Stats.Count` — отложено (minor) |
| minor: округление `pending>=0.5` может переприменить до 0.5 | подтверждено | исправить вместе с денежным хуком (целая часть) |

Ложные: `CloneForSave/Economy/Tuning/War` покрывают все поля 8.2; `StrategyHash`/`IntegrityHash` покрывают `StrategyState`; `ResetMoneyBaselines` в `Bind`/`OnGameStarting`; Observer/DevShow нулируются.

## План 8.3, раунд 2 (Goldfish полнота+код, дизайн/DoD)

Отчёты: `reports/goldfish-plan-round2-completeness.md`, `reports/goldfish-plan-round2-design.md`. Раунд 1 закрыт полностью (подтверждено ревьюерами по исходникам). Раунд 2 нашёл 7 major/7 minor/1 nit — все подтверждены и исправлены в плане 3-й редакции без третьего раунда (бюджет 2 раунда, как в 8.2):

- перф: инвертированный кэш угроз (центры -> станции), `ConvoyMaxRouteHops=2` (прямая + 1 хаб), corridor-check только при `avoidDanger`;
- `TickTradeConvoy`: репаринг/удаление только для `!pinned` (O-8 pinned сохраняет ранний `return`);
- `TickConvoys`: `TickTradeConvoy` возвращает `removed`, удалённый конвой пропускает post-case хуки;
- `TickAlerts`: pinned-флоты допускаются (Q71/Q80 вблизи игрока), фильтр `Patrol`/патрульный `EnRoute`;
- дедуп `ConvoyRaided` один на конвой на тик (`[JsonIgnore] RaidEventTick/RaidEventConvoyIds`, `EmitRaidEventOnce`);
- защита от цикла abort: `LastAbortedToStationId/AbortedToUntilTick`;
- компенсация отмены: `TripCost` в `ConvoyRecord`, вычитание из `TradeCost[faction]` (не `TradeRevenue`);
- `Route` — хвост `[хабы..., To]`, длина `<= ConvoyMaxRouteHops`; чистка мёртвых Id в `RetargetStationReferences`; требования обновлены;
- `ResolveRealBattle`: `alerts` в обе перегрузки, `ApplyRealBattleResolutions` вызывает `TickAlerts` в конце (обе ветки `separated`/`wiped`);
- `TryOrderConvoys`: перебор кандидатов по (склад убыв., Id) до первого проходящего; `ValidateTuning` с `1 <= Min <= Max <= 8`, `MaxRouteHops 1..4`; `PlanTrip` пусто -> early-return из `Loading`; `UnitRef` проверять через `Convoy != null`.

## Пост-кодовый багхант 8.3 (3 бесплатных агента, после 50 ч и зелёного build.ps1)

Отчёты: `reports/bughunt-post-replenish-schema-dod.md` (`beam-contributor`), `reports/bughunt-post-routes-q81-reaction.md` (`iceman-contributor-free`), `reports/bughunt-post-raids-convergence.md` (`iceman-contributor-free`). Каждая находка сверена с исходниками; подтверждённое исправлено одним заходом, все правки меняют поведение/хэш -> 50 ч перегнан.

### Пополнение, схема v6, DoD (3 major, 5 minor, 2 quickwin)

| находка | вердикт | действие |
|---|---|---|
| major: `TryOrderConvoys` считал живыми конвои с 0 кораблей (удаляются в конце тика) | подтверждено (`ConvoyCycle.cs:44-50`) | `live`/`mining` только при `Ships != null && Ships.Count > 0` |
| major: `CoversCost` NRE при `station.Inventory == null` | подтверждено (`ConvoyCycle.cs:143`) | `Inventory == null` -> false |
| major: `ValidateEconomy` не сверял фракцию станции-верфи с `order.FactionId` | подтверждено (`GlobalWarState.cs:621`) | проверка `orderStation.FactionId == order.FactionId`; захват/разрушение верфи сразу снимает её `ConvoyOrders` в `CaptureStation`/`DestroyStation` и капитуляция снимает заказы стороны в `WarState.ConvertToPirates` (иначе захваченная верфь давала `invariants=1` в 50 ч до `ReadyTick`) |
| minor: зеркало `SimHarness.ValidateEconomy` слабее (нет `Kind==Shipyard`/фракции) | подтверждено (`Program.cs:1461`) | зеркало ищет станцию и проверяет `Shipyard` + фракцию; также зеркалит `LastAbortedToStationId` |
| minor: `CompleteConvoyOrders` `order.Kind` после `Remove` | отклонено (ложное: после `Remove` поле нигде не читается) | без изменений |
| minor: первая поездка Mining не списывала топливо/снабжение | подтверждено (`StrategySim.cs:773-781,830`) | списание один раз на выходе из дома: в `EnRoute` при `StateTicks == 0` (затем `StateTicks = 1`), переход `Unloading->EnRoute` ставит `0`; списание на разгрузке убрано |
| quickwin: `ctx.World.AsteroidFields.Count` без null-guard | подтверждено (`ConvoyCycle.cs:86`) | `ctx.World?.AsteroidFields != null && Count > 0` |
| quickwin: `TickAlerts` падал на null-элементе `alerts` | подтверждено (`ConvoyCycle.cs:232`) | фильтр null перед сортировкой |
| minor: `LastAbortedToStationId` не валидировался | подтверждено (`GlobalWarState.cs:330`) | `!= 0` -> обязан быть известной станцией |
| minor DoD: `minB` трекается только до капитуляции B (O-8) | подтверждено (факт отчёта) | сноска в `breakdown.md:125`, `Tech_Convoys.md` §8; `ConvoyMinPerFaction=36` при пороге 30 |

### Маршруты, Q81, реакция патрулей (2 major, 3 minor)

| находка | вердикт | действие |
|---|---|---|
| major: мёртвый хаб в `EnRoute` абортился до `RerouteOnDanger` | подтверждено (`StrategySim.cs:611-615`) | при мёртвом/чужом `legTarget` сначала `RerouteOnDanger` с `NextRouteCheckTick=0`; abort только если маршрута всё ещё нет |
| major: `PlanTrip` сохранял угрожаемый существующий `To` | подтверждено (`ConvoyRoutes.cs:238-245`) | `&& !IsStationThreatened(ctx, existing.Id)`; `Stage82Tests` Q75-направление выбирается за 40 км от источника (Q81-угроза у источника больше не уводит конвой) |
| minor: удалённая погрузка/разгрузка при смерти `From` в `Loading`/`To` в `Unloading` | подтверждено (`StrategySim.cs:536-560,631-646`) | `From` мёртв в `Loading` -> `Returning` к новой живой станции (без погрузки); `To` мёртв в `Unloading` -> `AbortTradeTrip` (без разгрузки, возврат груза/`TripCost` дома) |
| minor: захваченный живой хаб (чужая фракция) не считался опасным | подтверждено (`ConvoyRoutes.cs:288-297`) | `nodeDanger = true` при `!IsFactionStation`; в `EnRoute` leg требует свою фракцию |
| minor: `RerouteOnDanger` мог абортить pinned-конвой | подтверждено (`StrategySim.cs:511-516`) | post-case reroute только для `!pinned`; pinned в `EnRoute` идёт к точке мёртвого хаба (O-8) |

### Грабежи, сходимость, адаптер (2 major, 3 minor)

| находка | вердикт | действие |
|---|---|---|
| major: двойной грабёж одного конвоя за тик (транзит + бой) при одном событии | отклонено как не баг по плану: `plan.md:56-67,159` задаёт независимые роллы на инцидент (`transit` и `battle` — разные соли/события) и дедуп только события `ConvoyRaided` (один на конвой на тик); `ConvoysRobbed` считает инциденты грабежа | без изменений |
| major: денежный хук не опускал baseline при возврате `TradeCost` (аборт) -> будущие списания подавлялись, деньги не возвращались | подтверждено (`StrategyRuntime.cs:188-219`) | отрицательная дельта `TradeCost` возвращается как доход (`ApplyIncome`), baseline уменьшается только на фактически применённое; уменьшение `TradeRevenue`/`ShipyardSpend` пересинхронизирует baseline |
| minor: при реальном боем грабёж+гибель событие `convoy-lost` подавлено дедупом | отклонено по плану (`plan.md:63,135`: один `ConvoyRaided` на конвой на тик, включая грабёж+гибель; тест 7) | без изменений |
| minor: `RollBattleRobbery` не проверял `Ships.Count==0` (автобой мог убить все корабли до ролла) | подтверждено (`ConvoyRaidRules.cs:157-168`) | ранний false при 0 кораблей |
| minor: pinned-цель runtime не падала на `ToStationId` при мёртвых хабах/индексе вне диапазона | подтверждено (`StrategyRuntime.cs:1147-1166`) | после цикла хаба fallback на живой `ToStationId` |

### Пост-фикс проверки (31.12.2026)

- 680/680 тестов (`Stage83Tests` 17: + `PostBughunt_DeadHubReroute_ThreatenedDest_RemoteLoadGuards_Pinned_AndMiningFirstTrip`, негативы схемы на чужую верфь и `LastAbortedToStationId`), `build.ps1` зелёный (`--quick --determinism`, `--stage7-loop`, `--observer-zones`).
- 50 ч после фиксов пост-багханта: `stateHash=97ba5a609a1c1e8c`, `DETERMINISM ok`, `invariants=0`, `per1000AvgMs=0.4812/per1000P99Ms=1.1045`, `convoysRobbed=16`, `cargoLost=5085.232`, `convoysRerouted=513`, `convoysAborted=302`.
- 50 ч финальной сборки (после фиксов ревью, `D:\Temp\gw_sim_50h_029.json`, `--determinism`): `stateHash=d1d01c8e02b95848`, `DETERMINISM ok hash1=hash2=d1d01c8e02b95848`, `invariants=0 negative=0 nan=0 outside=0`, `tickAvgMs=0.3420`, `tickP99Ms=0.7313`, `per1000AvgMs=0.4979`, `per1000P99Ms=1.0645`, `records=687 fleets=16 convoys=70 battles=583 events=3573`, `convoysStartA/B=34/34`, `convoysMinA=33 convoysMinB=32` (`minTicksA=180000`, `minTicksB=35999`, капитуляция B на тике 36000), `convoysEndA=36 convoysEndB=0`, `convoysRobbed=16`, `cargoLost=4770.85`, `convoysBuilt=64`, `convoyResponses=2`, `convoysRerouted=220`, `convoysAborted=265`, `convoyOrders=0`, 12/12 `cargoTransportedByResource>0`; до фиксов было `e9905068e0f583e5`, после багханта `97ba5a609a1c1e8c`. Изменение хэша осознанное (список причин — `Tech_Convoys.md` §8).

## G2 (перф-гейт, `breakdown.md:59`)

Требование владельца 31.12.2026: при изменениях, влияющих на кадр/объекты боя (8.3 конвои названы), перемерить сцены по `Tech_Perf.md` §7 (3 повтора, худший повтор: `fpsAvg>=60`, `fpsP5>=30`, `fpsMin` числом и объяснением; Q143 A/B/D без согласования не применять). Хук `G2Scenario` удалён в 7.8 (`2333444`), но доступен в `1fcd754`; на 8.3 он возвращается временно на время замера и удаляется до коммита (в финальной DLL строк `SCENE`/`DEV77`/`gw-scene` нет).

## Финальное ревью (reviewer, `hy4-flash`)

Отчёт: `reports/reviewer-final.md`. Blocker 0, major 0, minor 3, nit 1 — все исправлены (0 отложено):
- `ConvoyRoutes.RerouteOnDanger`: ранний выход для пиратских конвоев (остатки после O-8 не применяют Q81 против собственных пиратских флотов);
- `StrategyTickContext.ResetScratch`: сброс `ThreatCacheTick = long.MinValue` и очистка списков кэша угроз (переиспользование контекста на том же тике/откате);
- тест клона `Stage83Tests.CloneForSave_DeepCopies_AndNormalizeStage8` проверяет независимость непустого `Route`;
- `Tech_Convoys.md`: `Stage83Tests (17)`.
Ревьюер подтвердил: dev-хуков нет, `MaxPendingPairs=16`/`MaxPendingShips=300` не менялись; его прогон 680/680, 10 ч seed 42 `DETERMINISM ok invariants=0`, `--records 1000`.

### Результаты G2 8.3 (подробно — `docs/Tech_Perf.md` §7.7)

- 3 повтора x 7 сцен на каноническом сейве, временный хук `G2Scenario` из `1fcd754`; сводка `D:\Temp\gw83_g2_summary.txt`, логи `D:\Temp\gw77_<scene>.log` (копии до 8.3 — `D:\Temp\gw77_pre83\`).
- Худший повтор sustained: normal avg 76.3 / p5 37.5 (min 5.6), heavy 164.4 / 135.5 (min 16.1), stasis100 157.1 / 101.1 (min 15.8), battle15 161.3 / 109.0 (min 13.9; r2 `end=timeout` 1200 с, 27/30 потерь, straggler 2v1 отступает), battle25 157.6 / 93.8 (min 12.4), battle50 135.4 / 64.2 (min 12.5), observer 160.2 / 108.8 (min 14.9). Все `fpsAvg>=60` и `fpsP5>=30` выполнены (sustained-критерий владельца 31.12.2026), деградации против 7.7 нет (в пределах разброса; battle50 133.2->135.4). Формальный `fpsMin>=30` не выполнен из-за одиночных/фоновых всплесков кадров (46-179 мс; heavy/stasis r3 по 1 slowFrame, normal r3 slowFrames=60 кластером, бои/observer одиночные пики; `suspends=0` у всех). Q143 A/B/D не применялись.
- Целостность: `SCENE validate ... errors=0` (heavy/stasis/бои/observer; у `normal` validate-строки нет, как в 7.7), `probesClosed=3/3`, исключений/`SCENE error`/`SCENE timeout` = 0, `stateJsonChars` max 1 883 554 (normal, <=4M; остальные 154 235-228 178), observer 3/3 `camera-out -> demat -> break -> autobattle`.
- Хук удалён до коммита: в финальных DLL `SCENE`/`DEV77`/`gw-scene` = 0 (ASCII/Unicode), `gw-scene.json` нет; финальная сборка `GlobalWar.dll` 435200 Б `6E359D421421A6C4F84CB266356A507EF760CFE15FEC5534D168204C0F591D42`, `A_GlobalWarCore.dll` 366592 Б `709C07C19FE9B7404B60272A78209A675CBB57F998BB3276680311FAC498864B`; смоук `.test-run` (`D:\Temp\gw78_final_smoke.log`): `PATCHES applied=30 failed=0`, `BOOT ok`, `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded schemaVersion=6 ... Observer ... money=0`, `STRAT blueprints ok=44 missing=0`, `STRAT adopt tagged=83 stale=0`, `RADAR reset`, `SCENE`-строк 0, ошибок 0.

## Goldfish drift-check (чеклист против дифа)

Отчёт: `reports/goldfish-drift.md` (`hy4-flash#high`): 0 blocker/major, 5 minor, 1 nit — все исправлены:
- `stateJsonChars` max исправлен на `1 883 554` (normal; battle50 204 867) в `Tech_Perf.md` §7.7 и `audit.md`;
- заполнены статусы 8.3 в `breakdown.md`, строка 8.3 в `AGENTS.md`, строка `goldfish-drift` в `reports/INDEX.md`;
- обновлён блок «Что было до 8.3» в `breakdown.md` (не противоречит `[x]`);
- `Tech_Economy.md`: второй `## 10.` переименован в `## 11.`, 8.3 отмечен реализованным в «Что дальше»;
- уточнена формулировка `Tech_Perf.md` §7.7: `fpsMin<30` во всех 7 сценах, по sustained-критерию все PASS; одиночные vs кластерные пики.
Подтверждено drift-check: 17 `[Fact]` в `Stage83Tests`, суммарно 680 кейсов; 26 полей тюнинга 8.3 в `ValidateTuning`/`NormalizeStage8`/`CloneTuning`/зеркале; схема/клон покрывают новые поля; `MaxPendingPairs=16`/`MaxPendingShips=300`/`RealShipBudget=200` не менялись; dev-хуков в `.cs` и финальных DLL нет; числа 50 ч/смоука/G2 в доках сходятся с `D:\Temp\gw_sim_50h_029.json`, `gw83_g2_summary.txt`, `gw78_final_smoke.log`.
