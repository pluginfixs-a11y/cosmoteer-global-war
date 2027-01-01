# Итерация 036 (волна 2 багханта, 01.01.2027) — план (финальная редакция после Goldfish plan review 1)

## Требования владельца (дословно)
- «массовый багхант» (деньги M1-M5, перф P1-P8, баги B1-B9, кнопка связи b10): отчёты `reports/`, сводка `reports/INDEX.md`.
- «починить утечку денег игрока в Main (100000 -> 7617, понемногу)».
- «вернуть пропавшую кнопку связи (communications) со станциями».
- Этап 9 не начинать. Игра только в `.test-run`. Багхантеры только бесплатные, фиксы/ревью — `hy4-flash`.

## Статус волны
К 14:06 01.01.2027 пришло 13 отчётов из 23 (`INDEX.md`): M1, M2, M4, P1, P3, P5(perf harmony), P7, B1, B3(radar/boost/combat), B4(ai-lifecycle), B5(stations/tunnels), B7(convoys), b10(comms). Не пришли к моменту закрытия (сессии запущены, отчёта нет): M3, M5, P2, P4, P6, P8, B2, B6, B8, B9 — в `INDEX.md` помечены «не пришёл»; их находки в этот план не входят и отдельно не чинились.

## Триаж находок (сверено с исходником)
Подтверждено и починено:
- **A1 денежная утечка (blocker, M1/M4)**: `StrategyRuntime.ApplyPlayerMoneyFromEconomy` (`StrategyRuntime.cs:184-257`, вызов :639) применяет к `PlayerState.Money` дельты `TradeRevenue/TradeCost/ShipyardSpend` всей коалиции A (NPC верфь, конвои, трейд). Прямых других записей `Money` нет (M4).
- **B1-b сейв (major)**: `GlobalWarState.cs` T12-нормализация legacy/DevShow обнуляет только `Profile.Money`, не `Strategy.Company.Money` → `ValidateState` отвергает сейв (`company.money must be 0 for non-Main`).
- **B3 major**: `MPBoostInput.Execute` (`BoostNetwork.cs:54-68`) берёт корабль по ID и зовёт `HandleToggle` без guard `IsDisposed`/`ExistsInSim`; guard также в `BoostManager.HandleToggle`.
- **B3 quickwin**: `BoostMath.Toggle` при уходе в Recovery не обновляет `RecoveryDuration` из аргумента.
- **B4 major-1**: `WarState.cs:392-401` pinned-флот лузера в pending-паре пропускает сброс hunt-полей; `:395-412` не сбрасывается `ConvoyResponseUntilTick`; у победителя (`:308-321`) hunt тоже пропускался в pending-паре.
- **B5 major-1**: `StationLod.cs:231-242` (over-budget adopt) снимает корабль, но не ставит `record.IsMaterialized = false`.
- **B7 (конвои, 3 major)**: `ConvoyRoutes.PlanTrip` при пустом `safe` брал threatened-пул (`:230`), fallback возвращал aborted-пункт при единственном кандидате (`:238-248`). `route == null` при безопасном пункте оставлен как прежний direct-flight fallback (иначе ломаются существующие Stage82/Economy тесты и Q81 in-flight abort) — исправлены выбор threatened и цикл aborted.
- **P1 major-1/2**: `StrategyRuntime.SyncRegistry` (делегаты/пустой список каждый кадр без боёв); `WorldPerfProbe.Tick` (чтение `Sim` каждый кадр при `Probes.Count==0`).
- **P3 major (часть)**: `StrategySim.Tick` — scratch-словари станций/полей, scratch-списки destroyed, in-place сортировка `PendingPairs` (`:1673`, без LINQ `OrderBy().ToList()`) + scratch `FinalPendingScratch`.
- **P7 major-1**: `AsteroidFieldLod` — `HasPendingGiantCandidate` только когда слоты у порога резерва (эвикция или основной проход).
- **P5 minor/quickwin**: `CombatPatches.cs:209` ручной max вместо LINQ; `BoostPatches.cs:296-317` `DamageAttribution.Record`/`OnPartDamaged` только при `damaged`; `BoostPatches.cs:243` `wrfAtThruster=default` перенесён в ветку Recovery.
- **b10 (comms)**: в Global War связи нет конструктивно (`GlobalWarSimModeManager` без comms API; `CreateModeSpecificGui` без `CommsToolbox`; ванильные `CommsToolbox`/`CommWindow` кастят к Career) — сделан mod-owned слой.

Опровергнуто / не баг:
- **B3 blocker (буст-сейв)**: `SavePreparePrefix` → `PrepareStrategySaveCache` → `PrepareSaveAsync` (`StrategyRuntime.cs:771-779`) → `PrepareBoostSnapshotsForSave` (:878-908) отменяет буст на всех живых кораблях SP; `PrepareAllForSnapshot` не нужен.
- **B1 major-a (v6 без `company`)**: `StrategyState.Company` имеет инициализатор `new CompanyState()` (Money=0) в Core, `ValidateCompany` не падает; 8.4 закрепил это тестом `Stage84Tests.SchemaV6_OldSaveWithoutCompany_Loads_Defaults_AndNegatives` (`Company.Money == 0`). Бэкфилл `CompanyStartMoney` в Main отклонён (ломает закреплённый тест).
- **P5 major (`ThrusterApplyForcePrefix`)**: `Thruster.ApplyForce(out Vector2)` (`Thruster.cs:321`) всегда присваивает параметр; ноль до ветки Recovery безвреден.

Отложено (без фикса, причины в `audit.md`):
- B4 major-2 `RealBattleTracker.RecordLoss` multi-pair (нужна атрибуция по противнику); B5 major-2 NaN HP (ValidateState запрещает NaN, ветка :384-391 — намеренная нормализация); B5 minor (heat-push clamp, fail-closed DestroyStation); B7 major-1 (refund после грабежа — баланс), B7 major-4 (company-конвой без транспорта в вечном Loading — политика компании), B7 minor; M2 (покупка груза компанией — замысел, `UnloadCompanyCargo` non-Main — замысел по комментарию, `CompanyAutoTick`); P3 прочие minor; P7 major-2/3 (скан камней, `TunnelManager.Tick` скан всех кораблей); P5 minor (ThrusterForcePostfix ранний выход, рост `_shipEffects`); B1 minor (ValidateWrecks null, NextWreckId int.MaxValue — fail-closed).

## Что сделано (файлы)
### A. Утечка денег
- `src/GlobalWar.Core/Economy/PlayerMoneyRules.cs`: `MirrorMainWallet(int playerMoney, out int profileMoney)` — кламп <0 и зеркало профиля без какого-либо входа экономики.
- `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs`: `ApplyPlayerMoneyFromEconomy` только зеркалит/клампит; удалены `_moneyBaselineRevenue/Cost/Spend` и чтение `TradeRevenue/TradeCost/ShipyardSpend`; `ResetMoneyBaselines` только сбрасывает `_companyMoneyBaseline`; добавлен `TryGetMaterializedStationShip`.
- `tests/GlobalWar.Tests/WalletMoneyTests.cs` (3 `[Fact]`): `MirrorMainWallet`, `SettleCompanyToPlayer` (единственный мост кошелька), прогон 600 тиков NPC-экономики Main — счётчики двигаются, кошелёк компании нет.

### B. Кнопка связи (communications) со станциями — mod-owned (SP Main)
- `src/CosmoteerGlobalWar/Comms/GlobalWarCommsGui.cs`:
  - `GlobalWarCommsGui.Install` — только Main + SP (`NetManager==null || !IsMultiplayer && !IsViewingReplay`), кнопка `ToggledImageButton(CareerMode.Gui.Comms.ToolIcon, ShipGui.SHIP_UI_MODE_BUTTON)`, тултип `CareerMode/CommsTip`, хоткей `Inputs.Comms.OpenClose`, `ShipGui.AddToolbox`, защита от повтора `ConditionalWeakTable`, лог `COMMS installed mode=Main`.
  - `GlobalWarCommsToolbox : WindowBox, IShipToolbox` — внизу слева, список станций в зоне связи выбранных кораблей игрока (`Sensors.DetWorldCommsCircle.IntersectsWith`, видимость враг→sight, иначе radar); строка: имя + статус + кнопка Hail (`CommsBox/Hail`), пустой список — `GlobalWar/Comms/NoStations`; строка `stationId` берётся из итерации `Strategy.Stations` + `manager.TryGetStationShip(id, out ship)` (обратного маппинга Ship→id нет и не нужно).
  - `GlobalWarCommWindow : WindowBox` — заголовок = имя корабля станции; инфо (id, тип `GlobalWar/WarMap/Kind*`, фракция `GlobalWar/WarMap/Faction*`, отношение `GlobalWar/Comms/Relation*`), рынок `StationMarket.Build` (фаза, товары, сверх-двигатель цена/причина отказа `GlobalWar/Comms/*`), склад сверх-двигателей, кнопки «Купить/Продать сверх-двигатель (x1)» (`CompanyCommand { Op, Station = stationId, Amount = 1f }` через `manager.TryExecuteCompanyCommand`), текст результата; окно закрывается при пропаже станции/корабля; логи `COMMS open station=S<id>`, `COMMS trade op=... ok=...`.
- `src/CosmoteerGlobalWar/GlobalWarModeManager.cs`: вызов `GlobalWarCommsGui.Install(Game, this)` в `CreateModeSpecificGui`, метод `TryGetStationShip`.
- `mod/strings/{ru,en}.rules`: блок `GlobalWar/Comms` (25 ключей, паритет `StringsParityTests` зелёный).
- Проверка `.test-run` (`specs/021-bughunt-wave2/evidence/gw21_scenario.log`, `gw21_comms_window.png`, скрипт `gw21_scenario.ps1`, временный хук `hook/Stage21Comms.cs` удалён из `src/`): `COMMS installed mode=Main`, `COMMS open station=S20063`, окно отрисовано (скриншот, локализация RU), `GW21 money after=100000 profile=100000 company=100000 ticks=60`, `GW21 done moneyKept=true`. Сделка проверена из dev-хука вызовом `TryExecuteCompanyCommand({ Op=buy-engine, Station=S20063, Amount=1 })` — тем же контрактом, что вызывает кнопка окна `RunTrade` (лог `GW21 trade op=buy-engine ok=false err=not-allowed`: месторождение, ранняя фаза); клик по кнопке окна, сама кнопка/панель в реальном Main-сейве (нужен локальный корабль игрока) и успешная покупка на Middle-фазе не сняты — ограничение проверки, см. `audit.md`.

### C. Сейв (B1)
- `src/CosmoteerGlobalWar/GlobalWarState.cs`: T12-нормализация legacy/DevShow дополнительно обнуляет `Strategy.Company.Money` (Observer v4+ не трогается).
- `tests/GlobalWar.Tests/GlobalWarStateTests.cs`: `Deserialize_LegacyDevShowWithMoney_ClearsCompanyMoneyToo`, `Deserialize_ObserverV6WithCompanyMoney_StaysRejected`.

### D. Прочие баги
- `BoostNetwork.cs` + `BoostManager.HandleToggle`: guard `IsDisposed`/`ExistsInSim` (лог `BOOST net skipped reason=ship gone`, `BOOST toggle ignored reason=...`).
- `BoostMath.cs` + `BoostMathTests.cs`: `Toggle` из Charging/Active ставит новую `RecoveryDuration`; тест `Toggle_FromActive_UsesNewRecoveryDuration`.
- `WarState.cs`: капитуляция чистит hunt/target/`ConvoyResponseUntilTick` у pinned лузера и победителя даже в pending-паре (State активного боя сохраняется); обычные сбросы чистят `ConvoyResponseUntilTick`. Тест `Bugfix76PrewaveTests.Capitulation_PinnedFleetInPendingPair_DropsHuntKeepsBattleState` (обновлён под 036).
- `StationLod.cs` over-budget: `IsMaterialized=false`, один `OnRecordMutated`.
- `ConvoyRoutes.PlanTrip`: `safe.Count==0 → false`, aborted-исключение без fallback, threatened-пункт не выбирается.

### E. Перф
- `StrategyRuntime.SyncRegistry`: делегаты только в ветке боёв/pending; пустой статический `EmptyResolutions`; на wipe-пути `CloseForWipedUnits` с лямбдой и новым списком (не мутирует пустой).
- `WorldPerfProbe.Tick`: ранний выход при `Probes.Count==0`.
- `StrategySim`/`StrategyTickContext`: scratch-словари/списки, in-place сортировка `PendingPairs`, `FinalPendingScratch`.
- `AsteroidFieldLod`: `HasPendingGiantCandidate` только у порога резерва (эвикция и `giantReservePending` перед проходом спавна).
- `CombatPatches`/`BoostPatches`: ручной max щитов, `if (damaged)` для Record/OnPartDamaged, default в ветке Recovery.

## Проверка и ворота
- `build.ps1` зелёный: 775/775 тестов, `SimHarness smoke ok` (`--quick --determinism`, `--stage7-loop 0.1ч --determinism`, `--observer-zones 0.1ч --determinism`).
- 50 ч `SimHarness`: `D:\Temp\gw_sim_50h_040.json` (`gw50h_040.log`): `DETERMINISM ok hash1=hash2=079126ad8040f3a5` (совпадает с 8.8), `invariants=0 negative=0 nan=0 outside=0`, `tickAvgMs=0.3453 tickP99Ms=0.7735 per1000AvgMs=0.5430 per1000P99Ms=1.2162` (8.8: 0.3893/0.9284, 0.6121/1.4597 — лучше), `stationsDestroyed=1070 convoysRobbed=52 company sent=8 arrived=222`. Повтор с `--determinism`: `D:\Temp\gw_sim_50h_041.json` (`gw50h_041.log`) `DETERMINISM ok hash1=hash2=079126ad8040f3a5`.
- `.test-run`: сценарий comms/деньги `gw21_scenario.log` + скриншот; финальный смоук без dev-хука (Observer, патчи 32/0, adopt 83/0).
- Ворота: Goldfish plan review 1 (`reports/goldfish-plan-1.md`, 4 major/6 minor учтены), `reviewer` (`hy4-flash`, 1 проход + 1 перепроверка после blocker/major), Goldfish drift-check (`hy4-flash`).
- Доки/коммит/установка: `audit.md`, `INDEX.md`, `docs/*`, `AGENTS.md`, `install-mod.ps1` при закрытой игре, коммит/push, `memory_store`.
