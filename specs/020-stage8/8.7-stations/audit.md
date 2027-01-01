# 8.7 (итерация 034): аудит и закрытие подэтапа

Дата: 01.01.2027. Ветка `main`, база `83d6125` (8.6b). Требования: `specs/020-stage8/breakdown.md:220-239`, `requirements.md`. План после Goldfish 3 линз: `plan.md`.

## 1. Что сделано

- **Core (game-free):**
  - `src/GlobalWar.Core/Stations/AnchorRules.cs` - машина состояний якоря `Off -> Activating -> Anchored`, порог батареи 0.75, `ArriveRadiusMeters=60`, `ArriveSpeed=4`, `ArriveHoldSeconds=3`, `ActivateMaxSpeed=80/ActivateGain=1.5`, `HoldMaxSpeed=200/HoldGain=6`, расход 40/4 в сек, откат времени -> `Off`, нефинитные входы -> `Off`.
  - `src/GlobalWar.Core/Stations/SolarGravityRules.cs` - гравитация 3.0 м/с^2 до 30 км, линейно к 0 на 60 км, вектор к солнцу.
  - `src/GlobalWar.Core/Stations/Wrecks.cs` - `WreckKind`, `WreckRecord`, `WreckRules` (`NormalizeCargo`, `AddWreck`, cap 64, `Tick` expiry-first + salvage через `WreckSalvageDelayTicks=600` в радиусе 60 км, тег `globalwar.wreck.<id>`).
  - `StrategyTuning` +5 полей; `EconomyState` +4 счётчика; `StrategyState.Wrecks/NextWreckId`; `StationEconomy.SalvageShip/SalvageShares`; `EconomyCycle.RecordShipLosses` (40% корабля в обломок, 60% `Lost`); `StrategySim` (`EnsureSortedLists` сортирует `Wrecks`, `WreckRules.Tick` после `TickStations`, `DestroyStation` 25% в обломок, `DropLostConvoy`, `TickMiningConvoy` retarget/drop, `CaptureStationByShip` `NextBattleTick`); `CloneForSave/CloneEconomy/CloneTuning`.
- **Мод:**
  - деталь `globalwar.station_anchor` (`mod/ships/station_anchor/station_anchor.rules`): 2x2, `MaxHealth=5000`, `Density=2.5`, `PowerToggle on_off Default=0`, `ScorchedToggle`, `BatteryStorage MaxResources=2000`, `IsOperational` All; свои спрайты `scripts/gen_anchor_sprites.py` (`floor/walls/roof/roof_normals/icon/blueprints` + `_33/_66`), строки RU/EN (`StringsParityTests`).
  - чертёж `globalwar.anchor_station`: `scripts/build_anchor_station_ship.py` (Model-L 40 деталей + якорь в `[-4,-5]`, 41 деталь, 12x14, `verify_anchor_fields`), `mod/mod.rules` AddMany детали и `BuiltinShips`, `scripts/build.ps1` `$required` (+`ships\station_anchor`, `ships\anchor_station`).
  - `AnchorManager.cs`: CWT-состояние, детект активной детали (`PartUIToggle on_off` + `IsOperational`), `AnchorRules.Step`, скорость/угловая скорость, расход `ResourceStorage.AddResources(-)`, гравитация только для кораблей с якорем/чертежом `globalwar.anchor_station` (`EverHadAnchor`), MP fail-closed; вызов в `BoostPatches.SimTickPostfix` в отдельном try/catch; новых Harmony-целей нет (32 патча).
  - `Strategy/WreckRuntime.cs`: троттл 1 с, сбор junk вне станционных тегов, привязка `globalwar.wreck.<id>` -> удаление при исчезновении Core-обломка (`core`), возраст 7200 с (`age`), кап 12 старейших (`cap`), сброс `_firstSeen` при откате; интеграция в `StrategyRuntime.Update` и `Reset`.
  - `Strategy/StationLod.cs`: при гибели живой станции junk остаётся (`Unbind removeShip:false`), тег станции снимается, вешается `globalwar.wreck.<id>` (`LinkStationWreckTag`), карты ошибок чистятся; ветка despawn для мёртвой записи с живым junk не удаляет обломок; `IOException` загрузки - не permanent; `SyncLive` вызывается в `StrategyRuntime.PrepareSaveAsync` до клона состояния.
  - `GlobalWarState.cs`: `NormalizeWrecksV6` (backfill `Wrecks`/`NextWreckId=1`), `ValidateWrecks`, `ValidateTuning` (+5), `ValidateEconomy` (+4); `SimHarness` - строка `WRECK`, JSON-поля, валидация-зеркало.
  - швы 8.7: `TunnelManager` пропускает станции и активные якоря в drag/align + TryGetValue quickwin; `BoostManager.IsEligible` отклоняет станции/якорь; `CombatPatches` kill-loop guard/try-catch.
- **Тесты:** новый `tests/GlobalWar.Tests/Stage87Tests.cs` (14 `[Fact]`), обновлены `Stage82Tests.cs` (отложенная переработка, доли `Lost`/обломка, expiry), `Iteration015Tests.cs` (детерминированный порядок батча потерь). `758/758`.

## 2. Пре-фиксы багханта 8.7-prep (14 находок, `reports/INDEX.md`)

| находка | статус | где |
|---|---|---|
| iceman-01-1 `CaptureStationByShip` + `RealBattleResolved captured` | принято контрактом 7.5, не меняем | `StrategySim.cs`, `Stage75Tests:365-406` |
| iceman-01-2 `IOException` -> permanent | исправлено (`loadReason` без "blueprint missing") | `StationLod.cs:724-733` |
| iceman-01-3 `PrepareSaveAsync` без `SyncLive` | исправлено (вызов `SyncLive` до Refresh/клона) | `StrategyRuntime.cs` |
| iceman-01-4 `CaptureStationByShip` без `NextBattleTick` | исправлено | `StrategySim.cs` |
| iceman-01-5/6 чистка demat/failed карт | исправлено (deestroy/despawn/rebuild/SyncLive) | `StationLod.cs` |
| iceman-02-1 kill-loop guard/try-catch | исправлено | `CombatPatches.cs` |
| iceman-02-2 TunnelManager drag/align станций и якоря | исправлено | `TunnelManager.cs` |
| iceman-02-3 BoostManager.IsEligible | исправлено | `BoostManager.cs` |
| iceman-02-4 kill-loop астероиды | не меняем (ванильный kill), примечание в `Tech_Stations.md` §5 | `CombatPatches.cs` |
| iceman-02-5 TunnelManager GetValue quickwin | исправлено | `TunnelManager.cs` |
| iceman-03-1 trade no-endpoints корабли в экономику | исправлено (`RecordShipLosses`) | `StrategySim.cs`/`EconomyCycle.cs` |
| iceman-03-2 mining-конвой залипает | исправлено (`TickMiningConvoy` retarget/drop) | `StrategySim.cs` |
| iceman-03-3 SyncLive удаляет junk обломка | исправлено (`removeShip:false`, `globalwar.wreck.<id>`) | `StationLod.cs` |

## 3. Проверки

- `build.ps1` зелёный: 760/760 тестов, `SimHarness smoke ok` (`--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`, `--observer-zones --hours 0.1 --determinism`), `Build ready`.
- 50 ч после фиксов ворот (`D:\Temp\gw_sim_50h_087c.json`, `D:\Temp\longrun\gw50h_087c.log`): `DETERMINISM ok hash1=hash2=f1d21f89b235d2f0`, `invariants=0 negative=0 nan=0 outside=0`, `stationsDestroyed=1104 stationsRebuilt=1045 stationsBuilt=1045`, `wrecks created=3536 salvaged=2577 expired=79 discarded=873 active=7`, `tickAvgMs=0.3533 tickP50Ms=0.3300 tickP99Ms=0.7963 tickMaxMs=53.6827 per1000AvgMs=0.5528 per1000P99Ms=1.2462` (до фиксов `gw_sim_50h_087.json`: `tickAvgMs=0.3533 tickP99Ms=0.7963 per1000AvgMs=0.5528 per1000P99Ms=1.2462`, тот же хэш и счётчики - фиксы поведение 50 ч не изменили). Против 8.6b (`e5f326ad85d2080a`, tickAvgMs 0.3544/p99 0.8130, per1000 0.4808/1.1031) хэш изменился ожидаемо из-за обломков/переработки; тик в норме (<1 мс avg, <5 мс p99 на 1000 записях).
- `.test-run` сценарий якоря/станции/обломков: `specs/020-stage8/8.7-stations/game-evidence.md` §1 (`evidence/gw87_scenario.log` + скриншоты) - снос без якоря/после выключения/после разрушения детали, удержание `drift=0`, батарея 1.00 -> 0.98 за 10 с, толчок 300 м/с возвращён, станция `S20216`: materialize -> destroyed `wreck=93` -> переработка -> `WRECK cleanup core=1` -> rebuild `defense=2.50` -> materialize.
- G2 sustained при массовой гибели станций (3 повтора, `game-evidence.md` §2, `Tech_Perf.md` §7.7.2): база 40.8-41.9 fps / p5 22.0-22.6; окно 3 циклов по 16 гибнущих станций 6.4-6.9 fps / p5 2.3-2.4; `WreckRuntime` 41-73 junk -> 12 за 1 с. **Формальный порог sustained 60/30 не выполнен**: база канонического Observer-сейва на x1 сама ~41 fps (96 кораблей, 225 флотов/74 конвоя, тик стратегии 10-40 мс/с; 16 станций базу не меняют), шторм 48 станций за 30 с - предельный (в обычной игре не встречается). Старые 7 сцен §7 (`G2Scenario`) не перемерялись: хук удалён в 7.8, план 8.7 §1.6 определил свою сцену `station_death`; 8.4/8.5/8.6b по той же причине не перемеряли. Оставлено честным числом, без подгонки сцены; решение по приёмке за владельцем.
- Финальный смоук `.test-run`: `D:\Temp\gw87_final_smoke.log` / `.png` - `PATCHES applied=32 failed=0`, `BOOT ok`, `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `STRAT adopt tagged=83 stale=0`, `RADAR reset`, ошибок 0; строки dev-хука (`AnchorScenario`,`gw87`,`ANCHOR scenario`,`ANCHOR perf`,`station_death`) в обеих DLL = 0.
- Установка: `scripts/install-mod.ps1` в профиль владельца `76561199240971302`, бэкап `settings.rules.bak-globalwar-20270101-103745`.
- Сборка после фиксов ворот: `GlobalWar.dll` 478208 Б SHA256 `903D7DF7FFFEACC507AFBA83614AEDB3BE9FD083F252A7D3993B47193005ADCE`; `A_GlobalWarCore.dll` 440832 Б SHA256 `BCD77ACC0EB9571FDCD0BD82CA2109102D5E32C48D9093242D4205180686A218`; `install-mod.ps1` (бэкап `settings.rules.bak-globalwar-20270101-105717`). Игровые улики сценария/перфа (`game-evidence.md`) сняты на сборке до фиксов ворот (`GlobalWar.dll` 477696 Б `F0E1CC3F...`, `A_GlobalWarCore.dll` 440832 Б `6FF526EF...`); финальная сборка прошла смоук `gw87_final_smoke.log` (32/0, v5->v6, adopt 83/0, dev-строки 0), тесты 760/760 и 50 ч `087c`.

## 4. Ворота после кода

- **reviewer** (`opencode-go/hy4-flash`, `reports/reviewer-8.7.md`): 0 blocker / 0 major, 6 minor, 2 nit. Исправлены: откат времени `AnchorRules` (`LastNow = now`), нефинитный `batteryFraction` -> Off, guard `gm.State?.World` в `AnchorManager`, `AdoptExisting` линкует junk (`globalwar.wreck.<id>`), `Iteration015Tests` проверяет перемешанный порядок (набор обломков равен, id последовательные) + контракт батча, `WreckRuntime` лог 5 с/мёртвое поле/счётчики по факту удаления, `WrecksCreated++` внутри `AddWreck`. Отложены: nit LOD-спрайты `_33/_66`, nit `CloneTuning` туннели (оставлен как пре-фикс 8.6b). Добавлены тесты: откат+повторная активация, NaN-батарея в удержании, кап 64 в одном тике, переработка вне радиуса 60 км.
- **Goldfish drift-check** (`opencode-go/hy4-flash`, `reports/goldfish-drift.md`): план 1.1-1.8 по файлам/константам закрыт, dev-хук в DLL 0, шаг 8 (эти ворота) закрыт после отчётов. **1 major открыт**: G2 sustained 6.4-6.9 fps / p5 2.3-2.4 (база 40.8-41.9 / 22.0-22.6) ниже порога 60/30 - числа честные, база канонического Observer-сейва сама ~41 fps, шторм 48 станций за 30 с предельный; без снижения цены взрыва/обломков или явного принятия владельцем гейт формально не пройден. Minor 4 (guard, NaN-батарея, тесты, лог/троттл) исправлены.
- **Багхант после кода** (3 отчёта `iceman-contributor-free-0{1,2,3}-*.md`, бесплатная `iceman-contributor-free`): 5 major, 5 minor - все исправлены:
  - `iceman-01`: mining-конвой при `Unloading` и смене дома переводится в `Returning` (нет удалённой выгрузки); `NormalizeStage8` клампит `WreckSalvageDelayTicks < WreckLifetimeTicks`; `AddWreck` не создаёт id при `maxId == int.MaxValue`; `WrecksCreated++` только при реальном создании.
  - `iceman-02`: `WreckRuntime` не трогает age/cap привязанный junk, пока Core-обломок жив; `EverHadAnchor` определяется и по разрушенной детали якоря; `DrainAccumulator` сбрасывается в `Off`.
  - `iceman-03`: `AdoptExisting` вешает тег обломка + `LinkStationWreckTag` создаёт `Tags`; `TunnelManager` early-return не пропускает stale active cache; `SimHarness` `ValidateEconomy` получил `maxR/outside` и проверяет позицию обломка.
- Итог: blocker 0; major 6 (5 исправлено, 1 открыт - G2 sustained, вынесен владельцу); minor/nit 17 (15 исправлено, 2 приняты/отложены).

## 5. Не проверено / ограничения

- Игровые улики сценария и G2-замера (`game-evidence.md`) сняты на сборке до 6 фиксов ревью/багханта (`F0E1CC3F`/`6FF526EF`); финальная сборка (`903D7DF7`/`BCD77ACC`) прошла смоук, 760/760 тестов и 50 ч `087c` (тот же хэш). Перезапуск сценария на финальной сборке не делался (dev-хук удалён); изменённые фиксами пути (EverHadAnchor по разрушенной детали, сброс DrainAccumulator, защита привязанного junk от age/cap, `AdoptExisting`, `NormalizeStage8` clamp) покрыты `Stage87Tests`/кодом.
- G2 sustained (массовая гибель станций) формально ниже порога 60/30 (база 40.8-41.9/p5 22.0-22.6, шторм 6.4-6.9/p5 2.3-2.4); старые 7 сцен §7 не перемерялись (хук `G2Scenario` удалён в 7.8, план 8.7 §1.6 задал свою сцену). Требует решения владельца: принять как измеренный факт либо заказать оптимизацию взрывов/обломков.
- MP 2 ПК: якорь/гравитация/обломки в MP fail-closed (код), сетевой синхронизации нет до этапа 13.
- Скриншоты сценария показывают интерфейс (x1 без паузы, портрет `anchor_station`, метка на радаре), сам корпус вне кадра камеры Observer-сейва.
- В игре на лёгком Model-L гравитация даёт ~1 м/с сноса из-за собственного сопротивления/торможения игры (вместо 1.5 м/с^2 в вакууме); числа `SolarGravityRules` не менялись (план).
- UI установки/снятия якоря игроком (кнопка на детали - ванильный тумблер `on_off` в окне детали), верфь как деталь - 11b, UI станций - 9/12.
