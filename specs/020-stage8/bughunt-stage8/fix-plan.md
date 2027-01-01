# 8.8 bughunt: план фиксов (после волны 8 отчётов)

Отчёты: `reports/iceman-01..05`, `beam-01..03`, сводка `INDEX.md`. Все находки сверены с исходником главным агентом.

## Подтверждено, чиним (в этом коммите)

| id | severity | path:line | фикс |
|---|---|---|---|
| P1 iceman-01 | major | `src/CosmoteerGlobalWar/BoostPatches.cs:191` | `BoostManager.IsSuperEngine(part)` только после раннего выхода `TryGetState` (не считать на каждый `Thruster.Force` небустнутых кораблей) |
| P2 iceman-02 | major | `src/GlobalWar.Core/Strategy/StrategySim.cs:631,733` | `PriceTable.Build(...)` в компании заменить на `EconomyCycle.Prices(state, ctx, tick, tuning)` (600-тик кэш) |
| P3 iceman-02 | major | `src/GlobalWar.Core/Economy/PriceTable.cs:34-112` | `Build`: один проход по событиям (позиции недавних боёв в окне) и один проход по флотам/конвоям (позиции пиратов) до цикла по станциям; проверки дистанции по готовым спискам, семантика (радиусы/модификаторы) та же |
| P4 iceman-03 | major | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:744` | блокирующее ожидание `task.Wait(10000)` на главном потоке в save-flush заменить на короткий бюджет (`SaveFlushWaitMs = 250`): не готово -> существующий путь abandon/timeout + `HandleMaterializeFailure` (transient retry); фриз до 10 с убирается |
| P5 iceman-04 | major | `src/GlobalWar.Core/Economy/StationEconomy.cs:72-81` | guard `int.MaxValue` для `NextConvoyOrderId` (`max >= int.MaxValue ? int.MaxValue : max + 1`) |
| P6 iceman-04 | major | `src/GlobalWar.Core/Convoys/ConvoyCycle.cs:96-118` | перед выдачей `NextConvoyOrderId++` отказ/пропуск при `NextConvoyOrderId >= int.MaxValue || <= 0` (как ship orders), без переполнения |
| P7 iceman-05 | major | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:180-242` | `ApplyPlayerMoneyFromEconomy`: при фактическом изменении `ps.Money` (включая кламп отрицательного баланса на :186) инкремент `_liveRevision++` |
| F1 iceman-01/beam-01 | minor | `StationLod.cs:487` | `busyIds`/`breakingIds` -> переиспользуемые scratch-поля `Clear()` на проход |
| F2 beam-01/iceman-05 | minor | `TunnelManager.cs:65,79-84,357-361,553` | `_hasAnyState` = «есть состояние внутри коридора»: в конце `Tick` `_anyInside = anyInside; _hasAnyState = anyInside;`, в раннем возврате `_anyInside=false`, при disable/configure off/mp/не-GM/нет коридоров сбрасывать `_hasAnyState=false` вместе с `ResetStates`. Goldfish major: ветка `SpeedMultiplier<=1.0001` (no-op) не просто чистит флаги, а делает `ClearFactors(); ResetStates(logExit:true, reason:"inactive", now, tick); _hasAnyState=false; return;` - иначе у кораблей остаётся `Inside=true` и вечная suppression буста |
| F3 iceman-03 | minor | `GlobalWarState.cs:445` | один `HashSet<string>` grace-пар до цикла `PendingBreaks` (убрать O(B*G)) |
| F4 iceman-04 | minor | `CompanyCycle.cs:49-57` | `TransportCount` возвращает фактическое число транспортов (0 -> нет вместимости, fail-closed) |
| F5 iceman-04 | minor | `ConvoyCycle.cs:96-105` | `ShipyardSpend` считать по фактически взятому `taken` |
| F6 iceman-05 | minor | `StrategyRuntime.cs:160-174` | `ResetMoneyBaselines` сбрасывает и `_companyMoneyBaseline` (company?.Money ?? 0) |
| F7 beam-03 | minor | `StrategicAI.cs:221` | пропуск флотов в pending real-battle паре в `StationUnderThreat` (`InPendingPair`) |
| F8 beam-03 | quickwin | `StrategicAI.cs:49` | `state.Factions == null` -> ранний выход вместо `new FactionState()` |
| F9 beam-03 | minor | `GlobalWarState.cs:1785` | backfill туннелей при `Tunnels == null || Tunnels.Count == 0` |
| F10 beam-03 | minor | `GlobalWarState.cs:803` | `NormalizeWrecksV6`: `RemoveAll(w => w == null)` до maxId и компенсация консервации (Goldfish major): `WrecksDiscarded += removed` (кламп к `long.MaxValue`, не ниже 0), иначе `ValidateWrecks` отклоняет сейв |
| F11 beam-03 | minor | `StrategySim.cs:296-303` | при rebuild сброс `CaptureImmuneUntilTick = 0` |
| D1 beam-02 | minor | `README.md:20,36`; `docs/Tech_Economy.md:153`; `docs/Tech_Stations.md:44` | **применено** (вынесено из списка фиксов по `reports/goldfish-fix-plan.md`): 32 патча, `gw_sim_50h_036.json`; итоговые числа тестов/50 ч (768, `gw50h_038`) обновляются на шаге финальных доков |

Тесты: добавить `Stage88Tests` (Core, без игры): overflow guard `NextConvoyOrderId` (P5 + вторая фракция при `MaxValue-1` по ревью), exhausted convoy order (P6), rebuild сбрасывает `CaptureImmuneUntilTick` (F11), `LoadCompanyCargo` без транспортов (F4), `NormalizeWrecksV6` null (F10); F5 (`ShipyardSpend` по `taken`) - ветка `taken < requested` в `TryOrderConvoys` недостижима из-за допуска `CoversCost` `1e-4` (minor drift-check, принят без теста); остальное покрывают существующие 763 теста + смоук/50 ч. После фиксов: `build.ps1`, тесты, 50 ч `gw50h_038` (хэш может измениться из-за сброса `CaptureImmuneUntilTick`/`PriceTable` семантика — сверить), повтор сценария 8.8 до удаления dev-хука (если правки затрагивают мод-путь), финальный смоук, `install-mod.ps1`, доки/статусы, коммит/push.

## Отклонено / отложено (с причиной)

- **Ложная** iceman-05 major `StrategyRuntime.cs:556-625` двойной money bridge: `ApplyPlayerMoneyFromEconomy` применяет только `Economy.TradeRevenue/TradeCost/ShipyardSpend` (потоки NPC/абстрактной экономики), `ApplyCompanyMoneyToPlayer` - только `Company.Money` (команды и рейсы компании; `UnloadCompanyCargo`/`CompanyTrade` не трогают TradeRevenue - 8.4 M4); потоки не пересекаются, двойного начисления нет.
- **Отклонено** beam-01 `WreckRuntime.LinkedWreckId` кэш по тегам: reviewer r1 (8.7) потребовал разбор тегов каждый скан (кэш по числу тегов пропускал подмену тегов при том же количестве); поведение оставлено.
- **Отложено** iceman-03 major `PrepareSaveAsync` синхронный клон/сводки на главном потоке: архитектурная переделка консистентности сейва (нужен замер и дизайн снимка), без подтверждённого фриза.
- **Отложено** iceman-02 minor: per-tick аллокации `StrategySim.Tick/TickContacts` (словари/списки/LINQ `OrderBy`), `WreckRules` повторный скан станций, `ConvoyCycle.TickAlerts`, `CompanyTrade` rebuild цен: тик 0.35 мс, давление не измерено; кэш цен (P2/P3) закрывает мажорную часть.
- **Отложено** (Goldfish minor, P2): 6 прямых `PriceTable.Build` в командном слое без `StrategyTickContext` - `CompanyTrade.cs:57,178`, `CompanyRules.cs:185,338`, `StationMarket.cs:239` - пересборка таблицы на команду игрока; для кэша нужен проброс `StrategyTickContext` в командный слой, P3 снимает O(stations*(events+pirates)) и команды редки.
- **Отложено** iceman-03 minor `SyncLivePositions` `SyncOwner` каждый кадр; iceman-05 minor `StationLod.Reset` `_abandonedLoads`, cancel-без-backoff (изменение поведения ретраев, риск); beam-01 `AlignTick` чистка CWT, `AnchorManager`/`CombatPatches` кэши (риск/без замеров); iceman-04 minor epsilon-рассинхрон `CompanyRules` зарядки груза; beam-03 `Territory` восстановление контроля при rebuild (баланс, нужен дизайн/SimHarness), `StationLod` adopt junk при `world==null`, маркер уничтоженной станции на карте (дизайн-решение); beam-02 исторические секции доков.
