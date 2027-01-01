# 8.7 (034): закрытие G2 (шторм >=30 fps) и фиксы волны багханта (план)

Дата: 01.01.2027. База: `d007696`. Ворота: код - `reviewer` на `opencode-go/hy4-flash`, после кода - Goldfish drift-check на `opencode-go/hy4-flash`, план - Goldfish до кода.

## 0. Требования владельца (дословно)

- «на 60 fps пока забить, но не опускать ниже 30 fps; база 40.8-41.9 принята, шторм 48 станций (6.4-6.9 / p5 2.3-2.4) ниже 30 → нужна оптимизация (взрывы, обломки/`WreckRuntime`, сцена) до >=30 fps sustained; зафиксировать решение в `specs/020-stage8/8.7-stations/audit.md` и `docs/Tech_Perf.md`, major закрыть после перезамера».
- Волна багхантов 6+ агентов: половина - оптимизация/FPS (лаги, просадки, аллокации/GC, утечки, тяжёлые тики, Harmony-патчи, демат, обломки/взрывы, рендер), половина - баги и старые ямы; бесплатные модели, находки сверять с исходником, чинить подтверждённое; фиксы, `reviewer` и Goldfish drift-check - `hy4-flash`.
- После оптимизаций перемерить шторм и базу (цель: шторм >=30 fps sustained, 60 не обязателен), числа в `audit.md`/`Tech_Perf.md`; затем закрыть 8.7 (audit, перезамер, статус в breakdown.md, коммит, push).
- Dev-хук удалить до финальной сборки; игра только в `.test-run`; основной профиль не трогать.

## 1. Триаж волны (8 отчётов, `reports/INDEX.md`)

Подтверждено исходником/логом и чиним (см. шаги 2-5):
- `iceman-05` (perf): cap 12 защищает только unlinked - linked junk (привязанный к живой Core-записи) копится в физике (лог: `count=41/67`, `core=0`); скан раз в 1 логическую секунду = ~3 с wall в шторме (сим замедлен), batch `Remove` одним кадром; аллокации/ToString на скан. **Главный рычаг шторма.**
- `iceman-04` (perf): `SplitIntoNewShips` дробит станцию на junk-корабли; per-part `OnPartDestroyed`/`DropNuggets`; linked junk живёт до salvage/expiry; скан 1 с. Подтверждает приоритет `WreckRuntime`; патч движка - только если перезамер не даст 30 fps (шаг 7).
- `iceman-06` (perf): `TunnelManager.Tick` делает `HasStationTag`/`HasActiveAnchor` (скан частей) для каждого корабля каждый fixed tick до early-continue; `AnchorManager.Tick` создаёт CWT-состояние и сканирует части каждого non-junk корабля каждый тик; `AlignTick` перебирает CWT и сканирует части inside-кораблей каждый тик; `StationLod.SyncLive` аллоцирует `new List<int>(_bindings.Keys)` каждый кадр.
- `beam-01` (perf): те же `AnchorManager`/`TunnelManager` (подтверждает), `ModEntry.Log` - синхронный `File.AppendAllText` на горячем пути, `RadarRuntime.Update*Log` каждый кадр обходит все контакты, делегаты в циклах `BoostPatches`/`CombatPatches`. Берём: Anchor/Tunnel, Radar-гейт, `Log` - буфер/асинхронность не трогаем в этом шаге (малый выигрыш, риск потери лога), отмечаем в отчёте.
- `iceman-09` major: `StationLod.SyncLive` ветка `record.Health <= 0` не чистит карты ошибок и удаляет ship без wreck-tag/линка (Core-обломок есть); minor: `StrategyRuntime.ResetRuntimeState` не сбрасывает `_wreckRuntime`; `MarkStationDestroyedSafe` fail-closed без rebuild/retarget.
- `iceman-07` major: permanent materialize failure блокирует пересобранную станцию навсегда (сброса при rebuild нет); minor: тот же `_wreckRuntime` reset; demat catch считает junk-станцию «живой» (не снимает S-тег, не линкует обломок).
- `iceman-08` minor: `WreckRules.AddWreck` дыра overflow id при `NextWreckId==int.MaxValue` (невалидный state + потеря salvage-доли); нет проверки консервации `WrecksCreated == Salwaged+Expired+Discarded+active` в `ValidateWrecks`/`SimHarness`; `DropLostConvoy` не эмитит per-ship `ShipLost` (в отличие от `NotifyShipsLost`).
- `beam-contributor-01` minor (доки): `Tech_Sim.md:8/261`, `Tech_Mode.md:5`, `Tech_Radar.md:132` (ключи 229), `ZoomOut` U+2212 в `ru/en.rules:62`.

Отложено/не трогаем (в отчёт): `beam-01` буферизация `ModEntry.Log` и `LogOnce` (отдельное решение, не влияет на шторм заметно), `RadarRuntime` кэши `_shipRecordTagCache`, делегаты в `BoostPatches`/`CombatPatches` (малый выигрыш, вне шторма), `iceman-09` fail-closed `MarkStationDestroyedSafe` (путь только при исключении, средний риск - описать в audit), `beam-01` nit кэшей GUI.

## 2. `WreckRuntime` - главный фикс FPS

Файл: `src/CosmoteerGlobalWar/Strategy/WreckRuntime.cs`, `src/GlobalWar.Core/Stations/Wrecks.cs`, `StrategyRuntime.cs`, `StationLod.cs`, доки.

1. **Wall-clock вместо логического времени.** Скан не реже каждого кадра (Вызов из `StrategyRuntime.Update` уже каждый кадр): убрать троттл `_nextScanAt = now + 1.0` по `LogicalTime`; вместо него минимальный интервал по `Stopwatch` (например, 0.05 с реального времени), чтобы не считать лишнего, но в шторме скан шёл каждый кадр. Лог `WRECK cleanup` - с троттлом по wall-clock (не чаще 1/с), чтобы не спамить.
2. **Отдельный малый кап linked (вариант B Goldfish major 1, без снятия защиты `iceman-02`).** Новый лимит `WreckRules.MaxLinkedPhysicalWrecks = 4` только на linked junk (привязанный к живому Core `WreckRecord`): при превышении удаляются самые старые linked (по `firstSeen`, затем хэш `UniqueID`), причина `linkedcap`. Unlinked junk по-прежнему ограничен `WreckRules.MaxPhysicalWrecks = 12` (старые сверх лимита, причина `cap`). Итого не более 16 физических junk в шторме (было 29-55 linked + 12 unlinked). Контракт `core-gone` (Core-обломка нет) и `age` (7200 с, только unlinked) сохраняется: linked-кусок с живым Core защищён, но не бесконечно - при шторме физика держит не более 4 связанных. Экономика Core-переработки/истечения идёт по `WreckRecord` в `StrategyState` и не зависит от физического куска; визуальный десинк ограничен сценарием «>4 одновременных linked обломков».
3. **Бюджет удаления за кадр.** Удалять не более `RemovalBudgetPerFrame = 16` кораблей за вызов (остаток - следующим кадром), чтобы `Remove(dispose:true)` не копил один тяжёлый кадр; при 12-м лимите хвост доигрывается за 1-5 кадров.
4. **Без аллокаций на скан.** Переиспользуемые поля: `List<Ship> _junk`, `List<Ship> _toRemove`, `HashSet<int> _liveWreckIds`, `Dictionary<Ship, JunkInfo>` (`FirstSeen`, `WreckId`, `TagCount`); `LinkedWreckId` парсится один раз на корабль (кэш в `JunkInfo`, обновление если изменилось число тегов). Убрать `new` на каждый скан; stale-чистка без второй коллекции.
5. **Сброс.** `StrategyRuntime.ResetRuntimeState` вызывает `_wreckRuntime.Reset()` (iceman-07/09 minor); `Reset()` чистит все буферы и wall-clock таймеры.
6. Тесты: `Stage87Tests`/`SimHarness` не зависят от мода; Core-константа `MaxPhysicalWrecks` не меняет значение (12) - существующие тесты зелёные. Обновить `docs/Tech_Stations.md` §5 и `audit.md` §1/§5 (описание политики).
7. **Физические нуггеты (корень шторма, замер 01.01.2027 12:00).** После шагов 1-6 шторм всё ещё 6.3 fps (как до фиксов), при этом `WRECK cleanup count=12` (linked+unlinked cap работает). Диагностика хуком (`ANCHOR perf stat`): `nuggets=165` в базе -> `40162` после 1-й волны -> `161729` после 4 волн. Причина: `PartsManager.OnPartDestroyed` на каждую убитую деталь зовёт `Sim.Nuggets.DropNuggets`, станция дробится в ~2.5 тыс. физических нуггетов (ресурсов), 161k нуггетов = физика/рендер 6 fps. Фикс: `WreckRuntime.TrimNuggets` каждый кадр (до throttle скана) при `sim.Nuggets.Count > MaxPhysicalNuggets (1000)` удаляет лишние через `SimNuggetManager.RemoveNugget` (с конца, O(1) swap-remove), лог `WRECK nuggets trimmed=... left=...` не чаще 1/с wall. Core-экономика читает `WreckRecord`, не физические нуггеты; обычная игра (<1000 нуггетов) не затронута. `Reset()` сбрасывает счётчики/таймер. Отметить в `audit.md`/`Tech_Stations.md`/`Tech_Perf.md`.

Риск: визуально обломки станций удаляются в пределах капов (12 unlinked + 4 linked, 1000 нуггетов), свежие остаются; Core-экономика не меняется. Проверка: перезамер 3х (шаг 7), логи `WRECK cleanup`/`WRECK nuggets`.

## 3. Швы станций (`StationLod`/`StrategyRuntime`)

Файл: `src/CosmoteerGlobalWar/Strategy/StationLod.cs`, `StrategyRuntime.cs`.

1. **iceman-09 major** (Goldfish minor: guard `SafeIsJunk` как в `:305`): ветка `SyncLive` `record.Health <= 0` - `MarkStationDestroyedSafe`, `OnRecordMutated?.Invoke()`, затем `junkWreck` только если `ship != null && !IsDisposed && ExistsInSim && SafeIsJunk(ship)`; если junk - `StripStationTags`, `LinkStationWreckTag`, `Unbind(removeShip:false)`, иначе `Unbind(removeShip:true)`; очистить `_failedMaterializations/_failedDematerializations/_dematFailureCounts` по id в обеих ветках; сохранить лог.
2. **iceman-07 major** (Goldfish major 2: проверка `failed.Permanent` живёт в `RunPass`/`EnsureMaterialized`, `UpdateJobs` при `_matJob == null` сразу выходит): в `RunPass` перед `StartMaterialize` для `failed.Permanent`: если `now - failed.FailedAt >= PermanentRetrySimSeconds (300)` - `Remove` запись и пробовать снова, иначе `continue` (backoff сохраняется; `LogOnce` уже ограничивает лог). Пересобранная станция материализуется в пределах 5 мин sim.
3. **iceman-07 minor**: demat catch ветка `!stillAlive` при существующем junk - обработать как смерть: `MarkStationDestroyedSafe`, `StripStationTags`, `LinkStationWreckTag`, `Unbind(removeShip:false)`, лог; иначе `removeShip:true`.
4. **iceman-07/09 minor**: `_wreckRuntime.Reset()` в `ResetRuntimeState`.

Тесты: Core-тесты на `Permanent` not applicable (мод); проверка сборкой и `.test-run` смоуком. Логика повторяет существующие ветки `SyncLive`/`AdoptExisting`.

## 4. Горячий путь fixed tick / frame (база и шторм)

Файлы: `AnchorManager.cs`, `TunnelManager.cs`, `Strategy/StationLod.cs`, `Radar/RadarRuntime.cs`.

1. **AnchorManager** (Goldfish minor: `IsAnchorBlueprint` принимает `Ship`, ключ CWT - `ShipRules`): вынести `IsAnchorBlueprintRules(ShipRules)`; кэш «способен носить якорь» `ConditionalWeakTable<ShipRules, Capability>`: `PartsByID.ContainsKey(anchorPartId)` или `IsAnchorBlueprintRules(rules)`. `HasActiveAnchor`/`HasAnchorPart` - ранний `false` для неспособных (O(1) вместо скана частей). `Tick`: пропускать неспособные корабли ДО `States.GetValue`; делегат CWT - static readonly callback, не лямбда каждый тик. Поведение для якорных станций не меняется (`EverHadAnchor` и гравитация для них как были; для не-якорных кораблей CWT-записи больше не создаются).
2. **TunnelManager.Tick**: сначала дешёвые `hit`/`hasState`/`staleCache`; проверку `HasStationTag || HasActiveAnchor` делать только когда есть `hit`, состояние или stale кэш. Если `active == null` и ни одного состояния/кэша за сессию (`_hasAnyState` ставится при первом `States.GetValue`), пропускать весь цикл по `sim.Ships`.
3. **TunnelManager.AlignTick** (Goldfish minor): флаг `_anyInside` обновляется в конце полного прохода `Tick` по фактическим `state.Inside`; в ранних возвратах не обнуляется (ветка `scale <= 1.0001` идёт полным проходом и выходит корабли), `ResetStates` обнуляет флаг вместе со сбросом состояний; при исключении в обработке корабля флаг остаётся консервативно `true`. `AlignTick` выходит сразу, если `!_anyInside`. При активных коридорах поведение прежнее; станции/якорь по-прежнему исключаются (проверка остаётся для inside).
4. **StationLod.SyncLive**: переиспользуемый буфер `List<int>` вместо `new List<int>(_bindings.Keys)` каждый кадр (clear + добавление ключей; защита от мутации сохраняется).
5. **RadarRuntime.Update** (Goldfish minor): один флаг `didStep` на все 4 ветки `Step` (pin по выбору, первый шаг, шаги цикла, `_forceStep`) и общий блок `UpdateContactLog/UpdateLockLog/UpdateRwrLog` в конце только при `didStep`; `ToggleLock` пишет свой лог сам; `LogPerformance` остаётся всегда.

Ожидание: база не ниже 40 fps, шторм - снят постоянный O(ships*parts) на fixed tick и лишние аллокации; основной прирост - от шага 2.

## 5. Core-обломки (iceman-08)

Файлы: `src/GlobalWar.Core/Stations/Wrecks.cs`, `src/CosmoteerGlobalWar/GlobalWarState.cs`, `src/GlobalWar.Core/Strategy/StrategySim.cs`, `tests/GlobalWar.SimHarness/Program.cs`, `tests/GlobalWar.Tests/Stage87Tests.cs`.

1. **Overflow id**: в `AddWreck` при `maxId == int.MaxValue || next == int.MaxValue` (id исчерпан): `DiscardCargo(state, normalized, wrecksDiscarded: false)` (груз в `Lost`, без фиктивного `WrecksDiscarded`) и `return null`; `state.NextWreckId` не оставлять `MaxValue` при валидном maxId (как раньше). Тест: `NextWreckId = int.MaxValue-1` -> два `AddWreck`: первый валиден с id MaxValue-1 и `NextWreckId=MaxValue`, второй -> null, груз в Lost, состояние валидно (`ValidateWrecks` без ошибок).
2. **Консервация**: в `ValidateWrecks` проверка `WrecksCreated == WrecksSalvaged + WrecksExpired + WrecksDiscarded + wrecks.Count` (long); зеркало в `SimHarness` (существующая проверка валидации + явная строка). Goldfish major 3: существующий `Stage87Tests:366-368` (`Validate_RejectsCorruptWrecksAndTuning`) добавляет `WreckRecord` вручную при `WrecksCreated=0` - обновить тест (инкрементировать `WrecksCreated` синхронно с ручными правками списка) и добавить негативный тест на расхождение консервации. Риск: отбраковка повреждённых сейвов - желательно; 50 ч и смоук проверяют.
3. **DropLostConvoy ShipLost** (Goldfish minor): перед удалением конвоя эмитить `ShipLost` по каждому кораблю `convoy.Ships` до `convoy-lost`: `AddEventAt(state, eventTick, StrategyEventKind.ShipLost, convoy.FactionId, -1, convoy.Position, "ship-lost convoy={id} ship={shipId} tick={eventTick}")`, `eventTick = tick >= 0 ? tick : state.Tick`. Тест: конвой с 3 кораблями, `DropLostConvoy` -> 3 `ShipLost` + `convoy-lost`, экономика/обломки как раньше. Поток событий меняется, `stateHash` 50 ч пересчитывается и фиксируется в `audit.md`; существующие `Assert.Single(... ConvoyRobbed && Contains("convoy-lost"))` в Stage84 не ломаются (фильтр по виду `ConvoyRobbed`).

## 6. Доки и строки (beam-contributor-01)

- `docs/Tech_Sim.md:8` (schema v6), `:261` (новый счётчик тестов на 8.7), `docs/Tech_Mode.md:5` (v6, 32 патча), `docs/Tech_Radar.md:132` (фактические счётчики ключей по `StringsParityTests`: 230 строк / 228 уникальных ключей, Goldfish nit).
- `mod/strings/ru.rules:62`, `en.rules:62`: `ZoomOut` U+2212 -> ASCII `-` (`StringsParityTests` зелёные).
- После перезамера: `audit.md` §3/§4/§5, `docs/Tech_Perf.md` §7.7.2, `docs/Tech_Stations.md` §5 - новые числа, закрытие major G2, описание новой политики `WreckRuntime`.

## 7. Перезамер шторма

1. Временно воссоздать dev-хук `src/CosmoteerGlobalWar/AnchorScenario.cs` (`gw87.json`, `mode=perf`, НЕ коммитить, удалить до финальной сборки) + вызов `AnchorScenario.Tick(Game, State)` в `GlobalWarModeManager.Update` рядом с `WorldPerfProbe.Tick(Game)`. Контур хука (Goldfish minor: в git не сохранился, восстанавливается по `D:\Temp\gw87_perf.md` и логам `gw87_perf1.log`): читает `D:\work\cosmoteer-global-war\.test-run\gw87.json` (`{"mode":"perf"}`), спавнит 16 `Small Imperium Trade Station` (`DefensePlatform`) на кольце R=4 км вокруг (120 км, 0) через `rules.File.LoadFullShipAsync(playerIndex, blueprintsOnly: false, centerOnZero: false, spawnWithCrew: true, initializeToMax: true, builtByPlayer: false, randSeed: ...)`, `ship.AI = new ShipAI(aiRules)`, `ship.WorldCenter = pos`, `sim.Ships.Add(ship, giveDefaultCommand: false, reseedShipRand: false)`, `sim.Ships.RefreshShipPosition(ship)`; `WorldPerfProbe.BeginLong("station_death_base", 30000, 30.0, 120)`; логи `ANCHOR scenario enabled mode=perf`, `ANCHOR perf base start ships=16`; после зонда `ANCHOR perf death start`, `BeginLong("station_death", 30000, 30.0, 120)`, 3 цикла wall-clock: убить все уроном `Part.OnHit(Math.Max(1, part.Health))`, ждать все мертвы (`IsDisposed || !ExistsInSim || IsJunk`), заспавнить 16 новых, лог `ANCHOR perf cycle=N ships=16` и сразу убить; затем `ANCHOR perf done cycles=3` и удалить тестовые корабли.
2. Сценарий идентичен методике 8.7 §1.6/`D:\Temp\gw87_perf.md`: база 30 с, шторм 48 станций/30 с; логи `ANCHOR perf base start/death start/cycle=N/done`. Запуск через `D:\Temp\gw87_scenario.ps1 -Mode perf`, 3 повтора `gw87_perf{1,2,3}.log`.
3. **Критерий приёмки:** база >= 30 fps (как было 40.8-41.9), шторм `fpsAvg >= 30`; `fpsP5` и `frameMsMax` - честно в таблицу (база сама p5 22 из-за STRAT-тика). Если `fpsAvg` шторма < 30 - не подгонять сцену: следующий шаг в этом же плане (7.4) - движковый рычаг.
   - **Результат 3 повторов после шагов 2-6 + nuggets cap (12:05-12:12):** база `fpsAvg` 54.4/53.9/53.4, p5 28.3/28.1/27.4, max 199/173/199 мс; шторм `fpsAvg` 53.2/52.1/52.1 (>=30 выполнен), p5 28.2/27.6/27.4, fpsMin 2.4/2.0/2.3 (одиночные кадры гибели волны, `frameMsMax` 420/493/443 мс), `WRECK nuggets trimmed=39-40k left=1000` на волну, `WRECK cleanup count=12 cap=15/16`. Запасной движковый рычаг 7.4 не понадобился.
4. **Запасной рычаг (если < 30 fps):** Harmony prefix на `StructureContiguityManager.FixedUpdate` (или `SplitIntoNewShips`) для умирающих кораблей станционного класса / GW-станций: не дробить на десятки junk-кораблей (или `SplitIntoNewShips` пропускать и снимать корабль целиком после 0 частей), с гардом «только не-игрок, станции»; измерить 3 повтора повторно; при провале - честно записать и вынести владельцу.

## 8. Ворота и закрытие

1. Удалить dev-хук; проверить строки `AnchorScenario`, `gw87`, `station_death`, `ANCHOR perf` в DLL = 0.
2. `build.ps1` (тесты + SimHarness smoke), 50 ч `DETERMINISM ok`, финальный смоук `.test-run` (`gw87_smoke.ps1`), `install-mod.ps1` (игра закрыта).
3. `reviewer` (`hy4-flash`) по диффу, Goldfish drift-check (`hy4-flash`) по плану; багхант-раунд не нужен (волна уже была, фиксы по отчётам).
4. Обновить `audit.md`, `Tech_Perf.md` §7.7.2, `docs/Tech_Stations.md`, `breakdown.md` (статус 8.7 окончательный), `reports/INDEX.md` (волна + решения).
5. Коммит/push 8.7 (`d007696` + этот коммит), затем переход к 8.8.
