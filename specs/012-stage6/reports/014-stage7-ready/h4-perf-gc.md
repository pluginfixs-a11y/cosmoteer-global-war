# H4: производительность, аллокации/GC, детерминизм и бюджеты на горячих путях

HEAD `c558c7b`, чистое дерево, read-only (сборка, тесты и SimHarness не запускались).
Область: `StrategySim.cs`, `StrategyHash.cs`, `StrategyRuntime.cs`, `RadarRuntime.cs`, `RadarSystem.cs`, `WarMapGui.cs`, `AsteroidFieldLod.cs`, `SimHarness/Program.cs`, замеры в `docs/Tech_Perf.md`, `Tech_Sim.md`, `Tech_War.md`, `Tech_Radar.md`, `Tech_World.md`, `docs/plans/roadmap.md`.
Эталон для оценки: перф-гейт G2 (`docs/plans/roadmap.md:173`, `docs/Tech_Perf.md:11,51,55-56`) - бои 15v15 / 25v25 / 50v50, минимум 30 FPS в 50v50, отдельный замер 100 кораблей в `StasisLiveRange` 2500 м на Ryzen 5 5600 / RX 580; бюджет Core-тика `avg <= 1 мс`, `p99 <= 5 мс` на 1000 записей (`docs/Tech_Sim.md:64`); цель радара `avg <= 0.5 / p99 <= 2 мс` помечена `*` (не жёсткий гейт, `docs/Tech_Radar.md:32`).

Итог: Core-слой в бюджете и детерминирован, но два архитектурных предела упрутся в G2 уже на первом реальном бою: синхронная материализация/дематериализация целой записи на главном потоке и квадратичный радарный тик при росте числа локальных кораблей и сущностей.

## Находки

### [blocker] B1. Материализация и дематериализация целой записи на главном потоке: 1.6-2.3 с заморозки

- `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:310-415` (`RunPass`): за проход 0.25 с обрабатываются ВСЕ `plan.ToDematerialize` (367-376) плюс одна запись в `ToMaterialize` (377-404), целиком на главном потоке.
- `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:435-632` (`MaterializeRecord`): последовательно `StrategyAdapter.CreateShip` для каждого корабля записи; `src/CosmoteerGlobalWar/Strategy/StrategyAdapter.cs:240-264` вызывает `rules.File.LoadFullShip` (или gzip/OBNode-декод в `StrategyAdapter.cs:88-104`) и `Sim.Ships.Add` + `RefreshShipPosition`. Откат при ошибке - удаление всех уже заспавненных кораблей (`StrategyRuntime.cs:583-596`).
- `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:706-840` (`DematerializeRecord`): для каждого живого корабля записи синхронно `StrategyAdapter.EncodeShipState` (OBNode + `GZipStream(Fastest)` + base64, `StrategyAdapter.cs:72-86`), затем `CaptureSummary` (132-181) и `Sim.Ships.Remove`. Лог `STRAT dematerialize` (`StrategyRuntime.cs:835-838`) не измеряет `ms` вообще, то есть стоимость дематериализации не зафиксирована ни одним замером.
- Измерения (`docs/Tech_Perf.md:20-27`): Large 16 кораблей - `1914.5, 2080.4, 2268.1, 1804.4 мс` (новая игра) и `1615.6 мс` (возврат из `StateBytes`); Medium 6-8 кораблей - `57.7-242.7 мс`; Small 1-6 - `22.8-142.1 мс`. Просадки кадра (`docs/Tech_Perf.md:31-33`): `fpsMin=4.0-6.9`, `frameMsMax=145.11-251.00` на старте; `fpsMin=7.8 / frameMsMax=128.52` при материализации F33. Один Large-флот даёт `raw=10 468 706` Б -> `bytes=1 496 588` (`docs/Tech_Perf.md:40`).
- Риск для этапа 7: 100 реальных кораблей в 2500 м (`docs/plans/roadmap.md:173`), флоты маневрируют вокруг границ 30/35 км (`StrategyConstants.MaterializeRadiusMeters=30000`, `DematerializeRadiusMeters=35000`, `StrategySim.cs:30-31`), при этом возможны множественные вытеснения за один проход (до 200 кораблей, `StrategySim.cs:32-34`) и повторные циклы mat/demat. Один кадр 1.6-2.3 с напрямую нарушает критерий 30 FPS (33.3 мс/кадр) и не лечится уменьшением бюджета до 100 кораблей, если в зоне окажется Large-запись. В `docs/Tech_Perf.md:48` фоллбэк 1 уже сформулирован как перенос тяжёлой материализации в пошаговый/фоновый конвейер с изменением инварианта «целая запись за тик» плана 006.
- Фикс: пошаговый конвейер создания/кодирования кораблей с бюджетом миллисекунд на кадр (не на запись), либо предзагрузка тяжёлых записей до входа в 30 км; добавить `ms=` в `STRAT dematerialize` и замер mat/demat в сценарии 50v50; пересмотреть `MaxActiveRocks`/бюджет только после замера (порядок фоллбэков `docs/Tech_Perf.md:46-51`).

### [major] M1. Радар: O(S_own x E) освещение и O(C x E) поиск сущности на каждом 10 Гц-тике

- `src/GlobalWar.Core/Radar/RadarSystem.cs:195-220`: для каждого своего активного источника (`source.IsObserverOwn`, 198) полный вложенный цикл по всем `entities` (204-219), внутри `inNebula` один раз на источник (203) и не более одного раза на пару (210, короткое замыкание `sourceInNebula || ...`), итого не более `sources + pairs` вызовов на шаг; плюс `InSector`, `DetectionRange`, запись `new Illumination` в `_lit` (217). `RadarEnvironment.InNebula` (`src/CosmoteerGlobalWar/Radar/RadarEnvironment.cs:10-24`) вызывает `sim.Nebulas.GetDominantInsideType` при каждом вызове, без кэша.
- Кто является источником: `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:500,526` - `IsObserverOwn = !wreck && ship.IsLocalPlayerShip`; статические свои станции/вышки принудительно `IsObserverOwn = false` (`RadarRuntime.cs:408-412`). То есть множитель S_own растёт ровно с числом локальных кораблей игрока с активными блоками радара (плюс best ship, `RadarSystem.cs:200-201`) - прямой сценарий этапа 7 с ИИ/флотами и 100 кораблями в 2500 м.
- `src/GlobalWar.Core/Radar/RadarSystem.cs:420-428` `FindEntity` - линейный скан `entities`; вызывается в `Step` на каждом контракте/освещении/пеленге (233, 286, 339, 355) и в `UpdatePlayerLocks` (558), плюс внутренний линейный скан по `entities` в миграции (234-243).
- `src/GlobalWar.Core/Radar/RadarSystem.cs:647-712` `UpdateRwr`: один проход по всем вражеским сущностям с 2 вызовами `inNebula` (658) и аллокацией `string trackKey = enemy.Key + "|" + best.Key` на каждую (663); слияние засветок O(B^2) (728-748) ограничено `MaxRwrBursts=8` (`RadarTuning.cs:64`), поэтому не доминирует.
- Аллокации на тик (`RadarRuntime.cs:360-666`, `RadarTuning.cs:88` `TickIntervalSeconds=0.10f`): `EntityKey(ship)` = `"ship:" + ship.UniqueID.ToString()` для каждого корабля в `Sim.Ships` на каждом шаге (`RadarRuntime.cs:449,709-712`); `tag.ToString()` для каждого тега корабля (`RadarRuntime.cs:824`); 2 замыкания в `RadarStepContext` (`RadarRuntime.cs:608,611`); до 16 шагов за кадр (`RadarRuntime.cs:233-239`).
- Измерения: `docs/Tech_Radar.md:32` `avg=0.655 / p99=13.8 мс` при `entities=541`; `:54` `avg=1.79-1.98 / p99=6.75-12.44` при 596-597 сущностях; `:78` `avg=2.429 / p99=21.458 / max=24.163` при 603 сущностях, 4 тестовых Enforcer; `:94` `avg=1.905 / p99=16.215` при 598 сущностях; `:113` `avg=1.818-1.912 / p99=8.4-13.5` при 597-606 сущностях. Цель avg<=0.5/p99<=2 не достигнута даже при 4 локальных кораблях; при 100 кораблях в 2500 м множитель S_own и число контактов растут кратно, а бюджет кадра G2 - 33.3 мс.
- Риск: срыв 30 FPS в 50v50 и в отдельном замере 100 кораблей в 2500 м; p99 21.5 мс на одном шаге при 2 шагах за кадр на x4 уже даёт ~43 мс только на радар.
- Фикс: пространственная индексация источник-цель (хэш-сетка/список кандидатов по дальности радара вместо E^2), `Dictionary<string,RadarEntity>` по ключу вместо `FindEntity`, кэш `inNebula` по позиции на шаг, кэш строкового ключа по ссылке `Ship` и интернирование `trackKey`, убрать замыкания из `RadarStepContext` (передать `SimRoot`/флаг напрямую).

### [major] M2. Полное сканирование деталей кораблей раз в 0.5 с и неограниченные кэши радара

- `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:695-707` `GetScan`: TTL 0.5 с или смена `Parts.Count` -> `RadarShipScanner.Scan(ship)`. `src/CosmoteerGlobalWar/Radar/RadarShipScanner.cs:20-54` проходит по ВСЕМ `ship.Parts` и всем `part.Components` каждого корабля в `Sim.Ships` (~2 раза в секунду на каждый корабль).
- В `docs/Tech_Radar.md:54` прямо назван главным вкладом в avg 1.79-1.98 мс: тестовые Vega 1488 частей, Enforcer 1227, Khyber 966. Этап 7.0 добавляет тестовый корабль 2000+ деталей (`docs/plans/roadmap.md:171`), а 100 кораблей в 2500 м умножают объём обхода деталей.
- Кэши `_modes`, `_passive`, `_scanCache`, `_recordPositions` (`RadarRuntime.cs:32-35`) не имеют прунинга по исчезнувшим кораблям: полная очистка всех четырёх происходит только в `OnGameStarting` при новой игре/загрузке (`RadarRuntime.cs:119-120,146-147`), `_recordPositions.Clear()` дополнительно при откате времени (`:209`), `_scanCache` при откате не чистится; `_shipEntities` чистится только при `_shipEntities.Count > _seenShipKeys.Count + 64` (`:552-560`). При длительной игре с материализацией/дематериализацией новый `UniqueID` кэши растут монотонно (зафиксировано как отложенная iceman-задача в `docs/Tech_Radar.md:121`).
- Риск: рост среднего времени радарного тика и GC-давления в многочасовом прогоне (soak этапа 14, `docs/plans/roadmap.md:258`), пики при массовом обновлении `Scan`.
- Фикс: инкрементальный пересчёт `RadarBlocks`/`PartCount` по событиям повреждения/удаления деталей, версионирование снимка корабля вместо полного обхода каждые 0.5 с; прунинг `_scanCache/_modes/_passive/_recordPositions` по исчезнувшим `Ship`/ключу с потолком размера.

### [major] M3. Карта войны перестраивает все GPU-батчи на каждое изменение контроля сектора

- `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:496-524` `StrategyMapHash` включает сырые биты `ControlA`/`ControlB` всех 151 сектора и состояние всех станций; `OnRenderMap` (1500-1512) кладёт `strategyHash` в `CacheKey` и вызывает `RebuildCache` при любом изменении.
- `WarMapGui.cs:1568-1789`: `DisposeCache()` (1545-1556) освобождает все `GraphicsArray<Quad>`; заново строятся словари `dynamicSectors`/`dynamicStations` (1575-1602), звёздный слой (1626-1635), 151 сектор (1639-1653), 34 поля (1694-1708), спрайты тел (1711-1751), 120+ маркеров точек (1753-1784), `WorldRadarSources.Build` при включённом слое радара (1676), `AddBatch` через `quads.ToArray()` (1558-1566), `ApplyLabelLayout` (1786).
- `WarMapGui.cs:528-571` `OnBeforeFrameInput` каждый кадр считает `VisibilityHash(world)` (387-403, обход всех секторов и `ControlByFaction`), а при смене хеша инвалидирует кэш и пересобирает инспектор (555-562). Подписка активна только пока карта открыта (`WarMapGui.cs:187,203-206`).
- Замеры `docs/Tech_World.md:65,107,139`: в покое `map-open` 163.6/50.5 FPS, `phase=dynamic` 111.5 мс на первом кадре открытия, `phase=order` 48.6 мс; `WORLD map slow` пишется порогом 25 мс (`WarMapGui.cs:733-749`). Замеров `phase=cache` при активной войне нет.
- Риск: в этапе 7 TerritoryState меняет контроль при каждом `BattleResolved`/осаде (`StrategySim.cs:705,803-820`), поэтому с открытой картой во время 50v50 полная перестройка всех батчей и GPU-массивов будет происходить до 1 Гц, с риском кадров >33 мс (G2).
- Фикс: вынести динамический контроль/владельца в отдельный небольшой динамический слой (перерисовывать только изменившиеся hex), убрать `strategyHash` из ключа полной перестройки статики; `VisibilityHash` считать не каждый кадр, а по тику логики/изменениям видимости; переиспользовать `GraphicsArray<Quad>` при росте/изменении батчей.

### [major] M4. Блокирующее сохранение: полная сериализация ~2 МБ на главном потоке перед `Task.Run`

- `src/CosmoteerGlobalWar/BoostPatches.cs:31` патчит `GameSaveHandler.TrySaveAsAsync` префиксом `SavePreparePrefix`, который вызывает `GlobalWarModeManager.PrepareStrategySaveCache()` (`GlobalWarModeManager.cs:131-148`) -> `StrategyRuntime.RebuildCache(state)` (`StrategyRuntime.cs:212-235`) на главном потоке до старта фоновой записи.
- `RebuildCache` вызывает `RefreshLiveSummaries` (238-271) по всем `_bindings` (до 200 живых кораблей) -> `StrategyAdapter.CaptureSummary` (`StrategyAdapter.cs:132-181`): обход `ship.Parts` и 21 запрос ресурса на корабль (5 боеприпасов + `hyperium` + `battery` + 14 грузов), затем `GlobalWarStateCodec.Serialize(state)` полного состояния (~1.99 МБ символов, `docs/Tech_Perf.md:38`).
- измерено (`docs/Tech_Perf.md:37`): 13.5-16.0 мс на зрелом состоянии, 121.5-154.5 мс первый раз. При 200 живых кораблях с деталями 1000+ (этап 7 и 7.0) стоимость `RefreshLiveSummaries` не измерялась.
- Дополнительно `GlobalWarStateCodec.IntegrityHash` (`GlobalWarState.cs:906-927`) при `state.Strategy != null` вызывает `StrategyHash.Compute` (`:922`), а тот строит полный `CanonicalJson` (~2 МБ строка), `Encoding.UTF8.GetBytes` и FNV по всем байтам (`StrategyHash.cs:20-45`). Вызов идёт из `GlobalWarModeManager.GetIntegrityHash` (`:433-436`); частота вызовов ванилью не проверялась.
- Риск: autosave или проверка целостности в момент 50v50 даёт спайк на главном потоке 13-154 мс вместо кадра 33.3 мс; при 200 ShipRecord объём сериализации растёт.
- Фикс: снимать снимок summaries и сериализовать `StateJson` в фоновой задаче (на копии/иммутабельном снимке), оставляя на главном потоке только фиксацию короткой версии; заменить полный JSON в `IntegrityHash` на инкрементальный хеш по записям/событиям.

### [major] M5. Массовые потери кораблей: O(погибшие x все записи x все корабли) в одном кадре

- `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1122-1193` `SyncRegistry` вызывается каждый `Update`: обход всех `_shipsByRecordId` (1129-1137), сортировка `dead` по Id (1144), затем для каждого погибшего `StrategyAdapter.FindShipRecord` (1173) и `StrategySim.NotifyShipLost` (1184) и `PromoteLead` (1187).
- `src/CosmoteerGlobalWar/Strategy/StrategyAdapter.cs:285-310` `FindShipRecord` - линейный обход всех флотов/конвоев и их кораблей; `src/GlobalWar.Core/Strategy/StrategySim.cs:958-999` `NotifyShipLost` - ещё один полный линейный обход всех флотов/конвоев и `Ships.FindIndex` внутри, плюс `AddEvent` и `RemovePendingForUnit` (1106-1120) при гибели целой записи.
- Оценка из кода и замеров: при 50h-состоянии ~918 кораблей (`docs/Tech_War.md:69`, старт 2462 записи) гибель 50 кораблей в одном кадре реального боя даёт ~50 x 2 x ~1000+ итераций и 50 форматирований событий на главном потоке; замеров под массовыми потерями нет.
- Риск: кадровый спайк при розыске/потоплении целого флота, одновременно с `RebuildInspector` (см. m3) и материализацией.
- Фикс: использовать уже существующий `LiveRecordBinding` (`StrategyRuntime.cs:39-46`, хранит `Record`/`Fleet`/`Convoy`) для прямого удаления `ShipRecord` по индексу без линейного поиска; батчить события гибели за кадр.

### [minor] m1. Аллокации и O(n) обходы Core-тика в бюджете, но с запасом

- `src/GlobalWar.Core/Strategy/StrategySim.cs:59-132`: каждый тик создаёт `stations`, `fields`, `destroyedFleets`, `destroyedConvoys`; `TickStations` (138-139), `TickFleets` (194-195), `TickConvoys` (323-324), `TickStationSieges` (754-755) копируют и сортируют списки по Id.
- `StrategySim.cs:579-714` `TickContacts`: `units` List, `Dictionary<long,List<int>>` с `new List<int>()` на каждую занятую 8 км-ячейку (586), `pending`/`nearPairs` HashSet, `resolved` List, 3 строки на пару в `PairKey` (1146-1151), `pending.OrderBy(...).ToList()` (714). `TickStationSieges` (754-793) при осаде сканирует все флоты на защитника (O(атакующие x все флоты)).
- Измерения: 50 ч `avg=0.0472 / p99=0.1214 / max=21.5663 мс`, `DETERMINISM ok`, `stateHash=b5599a24c6094f5f`; `--records 1000` 1 ч `avg=0.2934 / p99=0.9856 / max=11.7014 мс` (`docs/Tech_War.md:69,72`, `docs/Tech_Sim.md:64`). Бюджет DoD `<=1 / <=5 мс` выполнен, но пик 21.6 мс в 50 ч объяснения не имеет.
- Риск: при сгущении флотов в 2500 м число пар в одной 8 км-ячейке растёт квадратично; при 1 Гц это видимо только в p99/max, не в среднем.
- Фикс: переиспользовать scratch-буферы в `StrategyTickContext`, заменить строковые `PairKey` на пару `long`, держать отсортированные по Id списки инкрементально.

### [minor] m2. Пики радарного тика на 1 Гц-перестроениях кэшей

- `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:363-418`: `Step` измеряет Stopwatch вокруг всей работы, включая `BuildRecordInfo` (767-810: ~800 `ShipRecordInfo` и по 3-4 строки на запись, `RadarRuntime.cs:374-375`), `UpdateFarRecords` (835-916: ~300 `RadarEntity` + `int[]` + ключи, комментарий `:389`), `WorldRadarSources.Build` (401: 40+ статических источников, `:375`). Всё это пересобирается при смене `strategy.Tick` (1 Гц), не инкрементально.
- `docs/Tech_Radar.md:32` прямо связывает p99 13.8 мс с этими перестроениями; `:121` фиксирует задачу инкрементального обновления.
- Риск: накладывается на M1/M2 в этапе 7 при каждом стратегическом тике; после устранения M1/M2 станет главным источником p99.
- Фикс: инкрементальное обновление `ShipRecordInfo`/дальних записей по событиям тика (изменение позиции/состава/владельца), переиспользование `RadarEntity` и `int[]` в `_farRecords`.

### [minor] m3. Инспектор карты пересобирает виджеты на каждое событие, VisibilityHash считается каждый кадр ввода

- `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:538-562`: новая `LastEventId` или смена `strategyHash` выставляет `_inspectorDirty` -> `RebuildInspector()` в том же кадре. `RebuildInspector` (1282-1356) очищает `_inspectorScroll.Children` и заново создаёт `Button`, `SimpleTextProvider` и замыкание на каждую точку в `info.Points` (1334-1353).
- `WarMapGui.cs:564-571,387-403`: `VisibilityHash(world)` обходит все секторы и словари `ControlByFaction` на каждом кадре ввода (только при открытой карте).
- `docs/Tech_World.md:65,139`: до правок `phase=dynamic ms=233.9` при первом появлении подписей, сейчас замеров под потоком событий боя нет; троттлинг `WORLD map slow` 1 с на фазу (`WarMapGui.cs:739-744`) маскирует повторяющиеся спайки.
- Риск: при десятках событий гибели в секунду в 50v50 инспектор пересоздаёт виджеты каждый кадр.
- Фикс: ограничить `RebuildInspector` одним логическим тиком/пачкой событий, переиспользовать виджеты строк по ключу; вычислять `VisibilityHash` раз в тик логики или по грязному флагу.

### [minor] m4. AsteroidFieldLod: полный перебор раскладок полей и регенерация раскладки при adopt; sim.Rand в SP-LOD

- `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:171-225`: пока `room > 0`, раз в 0.25 с перебираются все поля (34) и все камни их раскладки (253-364 на поле, `docs/Tech_World.md:116`), то есть ~10k итераций на проход; `SpawnRock` (255) аллоцирует `new HashSet<ID<SimObjectSpawner>>()` на каждый спавн (не более 4 за проход, `:27`). При `room == 0` тяжёлый перебор не идёт.
- `AsteroidFieldLod.cs:320-393` `AdoptExisting`: на каждый тегированный камень вызывает `AsteroidFieldLayout.TryMatchTaggedRock` (`src/GlobalWar.Core/World/AsteroidFieldLayout.cs:347-383`), который каждый раз вызывает `Generate(worldSeed, field)` на 253-364 камня, игнорируя кэш `_layouts` в LOD (`AsteroidFieldLod.cs:310-318`). При `adopt tagged=105/106` (`docs/AGENTS.md`, 007d) это ~32k объектов `AsteroidRockSpec` при загрузке.
- `AsteroidFieldLod.cs:265-267`: `rule.SpawnAt(..., sim.Rand, ...)` тратит `sim.Rand` в SP; LOD отключён в MP (`:67-75`), поэтому на кооп-детерминизм не влияет, но поток `sim.Rand` в SP зависит от положения игрока/камеры и тайминга 0.25 с.
- Риск: разовый hitch при загрузке сейва с 100+ камнями; при этапе 7 (пираты в полях) циклы mat/demat камней станут чаще; SP-поток RNG не изолирован от LOD.
- Фикс: кэшировать `Generate` по `field.Id` в `TryMatchTaggedRock` или вызывать через `AsteroidFieldLod.GetLayout`; отсекать поля по расстоянию до якоря до обхода раскладки; выделить отдельный детерминированный RNG для LOD-камней.

## Детерминизм и скрытые таймеры (проверено)

- Core-детерминизм: `tests/GlobalWar.SimHarness/Program.cs:207-222` при `--determinism` прогоняет второй независимый тик-цикл и сравнивает `StrategyHash.Compute` и счётчики; в этапе 6 `DETERMINISM ok hash1=hash2=b5599a24c6094f5f` (`docs/Tech_War.md:69`), 50 ч без NaN/отрицательных/выходов (`StrategySim.cs:59-132`, `Program.cs:166-173`). `SimHarness` измеряет тик `Stopwatch.Restart/Stop` (`Program.cs:109-115`) вне игрового рантайма.
- Рантайм-детерминизм: `StrategyRuntime.SyncRegistry` сортирует погибшие Id (`:1144`), `StrategySim` сортирует флоты/конвои/станции/пары по Id (`StrategySim.cs:106,123,139,195,324,554,755`), `StrategyAdapter.CreateShip` использует `reseedShipRand:false` и `randSeed: record.Id` (`StrategyAdapter.cs:246,263`), `Random`/`DateTime` в горячих путях Core и радара нет, `RadarSystem.Step` использует только `ctx.Time` и детерминированный `Noise01` (`RadarSystem.cs:753-765`).
- Скрытых игровых таймеров/Stopwatch, управляющих логикой, в проверенных файлах нет. Найдены только диагностические замеры: `WarMapGui.cs:558,626,669,882,1508,1516,1532` (`Stopwatch.StartNew`), `WarMapGui.cs:712,739` (`Environment.TickCount64` для троттлинга логов `heading`/`slow`), `RadarRuntime.cs:363,663` (_tickMs), `StrategyRuntime.cs:214,232,438,624`, `WorldPerfProbe.cs:19,51,60`. Все игровые проходы привязаны к `Sim.LogicalTime.Seconds` (`StrategyRuntime.cs:168-207`, `RadarRuntime.cs:199-253`, `AsteroidFieldLod.cs:112-117`); `Environment.TickCount64` участвует только в троттлинг диагностических логов.

## Что проверено

- Все перечисленные path:line сверены с исходниками HEAD `c558c7b` по коду; числовые замеры взяты только из `docs/Tech_Perf.md`, `Tech_Radar.md`, `Tech_Sim.md`, `Tech_War.md`, `Tech_World.md`, `docs/plans/roadmap.md`.
- Границы применимости G2 и 100 кораблей в `StasisLiveRange` 2500 м: `docs/Tech_Perf.md:11,46-51,55-56`, `docs/plans/roadmap.md:173`.
- Наличие кэшей 1 Гц и отсутствие прунинга в `RadarRuntime`: `RadarRuntime.cs:32-35,209,374-418,552-560,695-707,835-916`.
- Подписка `BeforeFrameInput` только на время открытой карты: `WarMapGui.cs:187,203-206`.

## Что не проверено

- Реальных замеров FPS/кадра в 15v15, 25v25, 50v50 и 100 кораблях в 2500 м нет (G2 - задача этапа 7, `docs/Tech_Perf.md:55-56`); все оценки масштабирования M1/M2/B1 - экстраполяция из кода и замеров на 4-6 локальных кораблях / 597-606 сущностях.
- Нет замера `ms` для `DematerializeRecord` (лог `STRAT dematerialize` его не пишет, `StrategyRuntime.cs:835-838`) и для `RefreshLiveSummaries` при 200 живых кораблях.
- Частота вызовов `GlobalWarModeManager.GetIntegrityHash` ванилью и, значит, реальная частота полного `StrategyHash.Compute` (~2 МБ JSON) не проверена.
- Нет замеров `WORLD map slow phase=cache`/`inspector` при активной войне и частых сменах контроля секторов; нет замеров `SyncRegistry`/`NotifyShipLost` при массовой гибели 50+ кораблей в одном кадре.
- Не проверено поведение при 300k/600k, IN-языке, 1280x720/EN и MP (этап 13); не запускались сборка, тесты и `SimHarness`.
