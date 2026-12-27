# H3: мир, спавн и LOD под этап 7 (read-only багхант, 27.12.2026)

HEAD `c558c7b`, дерево чистое. Ничего не менял, сборку/тесты/SimHarness не запускал. Факты только из исходников, документов и декомпилированных rules.

## Scope

Проверена готовность к переходу этап 6 → этап 7 в области: спавн/материализация флотов, станций, конвоев и пиратов в астероидных полях, крупные рудные астероиды (giant), якоря и зоны стриминга, сектора/границы, наблюдатель, привязка к миру/сейву, очистка и производительность.

Файлы: `WorldSpawner.cs`, `WorldAnchors.cs`, `AsteroidFieldLod.cs`, `WorldPatches.cs`, `WorldPerfProbe.cs`, `GlobalWarModeManager.cs`, `Limits.cs`, `GlobalWarState.cs` (`src\CosmoteerGlobalWar`); `WorldGenerator.cs`, `WorldModel.cs`, `AsteroidFieldLayout.cs`, `HexSectors.cs`, `MapCamera.cs`, `MapHitTest.cs`, `WorldRadarSources.cs`, `StrategyInitializer.cs`, `StrategyMaterializationPlanner.cs`, `StrategySim.cs` (`src\GlobalWar.Core`); `StrategyRuntime.cs`, `StrategyAdapter.cs`; тесты `WorldGeneratorTests.cs`, `AsteroidFieldLayoutTests.cs`, `HexSectorsTests.cs`, `GlobalWarStateTests.cs`; документы `docs\plans\roadmap.md` (этап 7), `docs\Tech_World.md` §8.3/§8.5, `specs\012-stage6\reports\013\013-06-world-geometry.md`, `specs\012-stage6\audit.md`; ванильные `D:\Games\cosmo\Cosmoteer\Data\doodads\asteroids\megaroid\doodad_megaroid_l.rules`, `D:\Games\cosmo\Cosmoteer\Data\ships\megaroid\megaroid.rules`.

## Находки

### [blocker] B1. LOD-камни не проверяют NPC-корабли/станции и принудительно накладываются на них; спавн флотов не проверяет камни

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:195-205`: защитный зазор `ShipSafetyMarginMeters=300f` (`:30`) применяется только к `humanShips`, которые собираются из локальных кораблей игрока (`D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\WorldAnchors.cs:53-85`, фильтр `ship.IsLocalPlayerShip`).
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:284-288`: `SpawnRock` после `rule.SpawnAt(...)` принудительно пишет `ship.WorldCenter = candidate.Position` и `sim.Ships.RefreshShipPosition(ship)`, отменяя `ShipSpawner.GetSpawnLocation/SeparateCircles`.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:358-363`: `AdoptExisting` после QuickLoad также притягивает адоптированный камень к точной точке layout.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:260-264`: `CreateShip` пишет `ship.WorldCenter = position` и `sim.Ships.Add(...)` без проверки коллизий с камнями/other ships/телами. `FormationPosition` (`:183-204`) разносит корабли на 250..700 м.
- `D:\work\cosmoteer-global-war\src\GlobalWar.Core\Strategy\StrategyInitializer.cs:98` (пиратские базы в 3000..6000 м от центра поля), `:253-254` (пиратские флоты в 2000..4000 м от центра поля); поля на 425k имеют радиус 4250..5100 м (`D:\work\cosmoteer-global-war\src\GlobalWar.Core\World\WorldGenerator.cs:406`, `D:\work\cosmoteer-global-war\tests\GlobalWar.Tests\WorldGeneratorTests.cs:257`).
- **Риск:** на этапе 7.1 при материализации флотов/конвоев/пиратов в 30 км от игрока (`D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:363,381`) NPC-корабли появляются внутри LOD-камней; при приближении игрока к полю с уже материализованным пиратским отрядом LOD спавнит камни прямо на них, а QuickLoad притягивает камни обратно в их корпуса. В Observer `humanShips` пуст, поэтому зазор `:201` не действует вообще. Прямое противоречие требованию «пираты часто обитают в астероидных полях» (`D:\work\cosmoteer-global-war\docs\plans\roadmap.md:172`). Оговорка: физических станций (включая пиратские базы) сейчас нет (M3), поэтому наложение «станция на камень» станет актуальным только после появления station-LOD.
- **Фикс:** проверять в `AsteroidFieldLod.Update` занятость позиции всеми живыми `sim.Ships` (и будущими станциями) с учётом `WorldBoundingRadius + spec.SpawnRadiusMeters`, откладывая занятый слот на следующий тик вместо force-snap; в `StrategyAdapter.CreateShip` добавить проверку/сепарацию против активных LOD-камней и reservation-зон вокруг материализованных станций/флотов; в `AdoptExisting` не снаппить камень в занятую позицию.

### [major] M1. Уничтоженные LOD-камни мгновенно возрождаются

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:140-151`: `!ship.ExistsInSim(sim)` (уничтожен в бою) добавляет ключ в `toRemove`; `:153-167` удаляет его из `_active` без пометки «уничтожен».
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:191-205`: на следующем тике (0.25 с) `_active.ContainsKey((field.Id, spec.Index))` снова false, дистанция <= `ActiveRadiusMeters`, поэтому `SpawnRock` материализует тот же камень в той же точке (`Index` из layout не меняется).
- **Риск:** в реальных боях этапа 7 и при добыче астероид не исчезает, а респавнится через 0.25 с; укрытие и руда не истощаются, растёт churn `totalSpawned/totalRemoved`. Зазор `:201` подавляет респавн только в радиусе `SpawnRadius + 300` м (~315..620 м) от корабля игрока, остальные уничтоженные камни возвращаются.
- **Фикс:** per-world `HashSet<(int FieldId, int RockIndex)>` уничтоженных камней (сброс вместе со сменой seed/radius), пропуск этих ключей при отборе кандидатов; для совместимости сейвов можно хранить их в состоянии или помечать тегом wreck.

### [major] M2. Giant-слоты рудных астероидов пересекаются с обычными камнями, радиус занижен, а код LOD/adopt полностью исключает giant

- `D:\work\cosmoteer-global-war\src\GlobalWar.Core\World\AsteroidFieldLayout.cs:167-188`: 1–2 giant-спека добавляются в конец на `rNorm = 0.05..0.2` с `RuleId="cosmoteer.megaroid_l"`, `SpawnRadiusMeters = GiantSpawnRadiusMeters = 120f` (`:62`) и **без** вызова `OverlapsAny` (сравнить `:136-139` для обычных камней); `Index = specs.Count` (`:177`), то есть после всех обычных индексов.
- Ванильные правила `D:\Games\cosmo\Cosmoteer\Data\doodads\asteroids\megaroid\doodad_megaroid_l.rules:16`: `SpawnRadius = sqrt(MaxParts=1600) * ShipScale(4.0) = 160 м` (800–1600 деталей, `:30-31`), то есть layout занижает радиус на 40 м; `D:\Games\cosmo\Cosmoteer\Data\ships\megaroid\megaroid.rules:9` имеет `IsAsteroid = true`, поэтому проверка `ship.Rules.IsAsteroid` в `AsteroidFieldLod.cs:268` для него пройдёт.
- Проверка по точному алгоритму `AsteroidFieldLayout.Generate` (сид `5287687102695221974`, радиус поля 4600 м, поля 1000..1033): 32 из 49 giant-слотов пересекают 1–6 обычных камней даже при заниженном радиусе 120 м (максимум 6 пересечений). Тест `D:\work\cosmoteer-global-war\tests\GlobalWar.Tests\AsteroidFieldLayoutTests.cs:94-106` проверяет зазоры только между `regular` и исключает giants; `:282-285` прямо требует,`TryMatchTaggedRock` giant не адоптирует.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:187-190` пропускает `spec.IsGiant`; `D:\work\cosmoteer-global-war\src\GlobalWar.Core\World\AsteroidFieldLayout.cs:323` (`TryFindNearbyRock`) и `:369` (`TryMatchTaggedRock`) тоже пропускают giants.
- **Риск:** латентно до этапов 7.6/8.1: сейчас giant не материализуются и не адоптируются (`AsteroidFieldLod.cs:187-190`, `AsteroidFieldLayout.cs:323,369`), но при реализации «спавна твёрдых крупных рудных астероидов-месторождений» (`roadmap.md:177`) крупный рудный астероид материализуется внутри 1–6 обычных камней; адопция/тегирование giant не работают; один megaroid до 1600 деталей не учитывается в бюджете `MaxActiveRocks=80` как тяжёлый объект.
- **Фикс:** генерировать giant-слоты до обычных камней и поднять `GiantSpawnRadiusMeters` до 160f, проверять `OverlapsAny` для обычных камней против giants (или вычищать regular-слоты в радиусе giant + зазора); снять фильтры `IsGiant` в LOD/`TryFindNearbyRock`/`TryMatchTaggedRock` и обновить тесты; добавить отдельный бюджет/вес для megaroid при материализации.

### [major] M3. Нет пути физической материализации станций рядом с игроком

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:321-362` (`RunPass`) собирает `PlannerRecord` только из `strategy.Fleets` и `strategy.Convoys`; `:435-468` (`MaterializeRecord`) обрабатывает только `StrategyRecordKind.Fleet`/`Convoy`; `D:\work\cosmoteer-global-war\src\GlobalWar.Core\Strategy\StrategyMaterializationPlanner.cs:8-12` enum содержит только `Fleet`/`Convoy`; бюджет `RealShipBudget=200` (`D:\work\cosmoteer-global-war\src\GlobalWar.Core\Strategy\StrategySim.cs:34`) не учитывает станции.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\WorldSpawner.cs:91-150` спавнит только небесные тела, ring-POI полей и (в MP) 3 камня/поле; 120 `StrategicPoints` остаются чистыми данными.
- **Риск:** пункт 1 этапа 7 (`roadmap.md:172`: «спавн/материализация флотов, станций, конвоев») не имеет точки входа: добавление физических станций рядом с игроком обходит якоря, бюджет, дематериализацию, адопцию по тегам и сохранение.
- **Фикс:** расширить planner/runtime/adopt или завести отдельный station-LOD на том же `WorldAnchors` с тегом, адопцией, бюджетом и строгой привязкой к `StationRecord`/`StrategicPoint`, не вытесняя флоты из `RealShipBudget`.

### [major] M4. Пиратские базы и флоты закладываются внутри астероидных полей без зазоров

- `D:\work\cosmoteer-global-war\src\GlobalWar.Core\Strategy\StrategyInitializer.cs:93-112`: 8 пиратских баз на расстоянии 3000..6000 м от центра выбранного поля (при радиусе поля 4250..5100 м база может оказаться внутри поля); `:250-273`: 16 пиратских флотов в 2000..4000 м от центра поля (всегда внутри поля, в плотной внутренней зоне `rNorm <= 0.55` при 4250..5100 м).
- Дополнительно `D:\work\cosmoteer-global-war\src\GlobalWar.Core\Strategy\StrategyInitializer.cs:402-435`: `SampleStationPosition` не проверяет небесные тела ни в цикле `:402-433`, ни в fallback `:434`, который возвращает случайную точку `0.2..0.8R` без проверки 5-км зазора до станций и полей.
- **Риск:** в связке с B1 пиратские убежища и отряды при материализации рядом с игроком накладываются на LOD-камни; fallback может поставить процедурную станцию на тело/поле/другую станцию.
- **Фикс:** либо вынести пиратские базы за `field.RadiusMeters + отступ`, либо передавать зарезервированные точки баз/флотов в `AsteroidFieldLayout.Generate` и исключать камни в этих кругах; добавить проверку небесных тел и убрать «голый» fallback в `SampleStationPosition` (продолжить поиск/расширить число попыток с проверкой всех зазоров).

### [minor] m1. MP-fallback камней не соответствует layout, руде и LOD-тегам

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\WorldSpawner.cs:42-45,107,122-155`: при `NetManager.IsMultiplayer` спавнится не более 3 камней/поле (всего <=150) из отдельного RNG `state.Seed ^ ((ulong)field.Id * 0x9E3779B97F4A7C15UL) ^ 0xD1B54A32D192ED03UL`, без тегов `globalwar.rock.*`, без ore/giant-слотов; `AsteroidFieldLod.cs:67-75` в MP отключён.
- **Риск:** в коопе (этап 13) физические камни не совпадают с данными `AsteroidFieldLayout`, нет рудных/гигантских месторождений, LOD/adopt не управляет ими. Для одиночного G2 этапа 7 не блокирует.
- **Фикс:** привести MP-спавн к единому layout с тегами и детерминированной стриминг-логикой (или реализовать MP-LOD).

### [minor] m2. Сброс мира в `AsteroidFieldLod` не удаляет старые камни из сима и скрывает ошибку адопции

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:78-99`: при смене `state.Seed`/`WorldRadiusMeters` clears `_active`, `_layouts`, `_candidates`, `_toRemove`, но не вызывает `sim.Ships.Remove` для активных камней; их удаление delegationено в `AdoptExisting` (`:370-386`).
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:102-111`: при исключении в `AdoptExisting` ошибка логируется `LogOnce`, но `_initialized = true` выставляется безусловно → адопция не повторяется, а старые тегированные камни могут остаться в симе (или при совпадении позиций в допуске 500 м быть адоптированы к чужому layout).
- **Риск:** в обычном цикле игры смена seed/radius внутри одного менеджера не происходит (менеджер создаётся на игру), при успешной адопции старые тегированные камни удаляются `:370-386`; риск реализуется при исключении в `AdoptExisting` или при переиспользовании менеджера/сима с другим миром, оставляя осиротевшие камни или адоптируя их к чужому layout.
- **Фикс:** при сбросе мира явно удалять все `_active`-камни из `sim.Ships`; выставлять `_initialized = true` только при успешной адопции; ключ кэша раскладок `(seed, fieldId)`.

### [minor] m3. Частичный спавн мира при ошибке `SpawnAt`

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\WorldSpawner.cs:65-81` валидирует rule id наперёд, но `:98-101`, `:116-119`, `:143-146` бросают исключение в середине циклов после добавления части тел/полей/камней в `sim`.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:154-158` выставляет `State.WorldSpawned = true` только после успешного возврата из `Spawn`, а `WorldSpawner.cs:58-61` запрещает повторный вызов при `WorldSpawned=true`.
- **Риск:** при отказе `SpawnAt` новая игра прерывается с полузаспавненным миром.
- **Фикс:** откатывать уже заспавненные doodads/ships при исключении или делать preflight постера `SpawnAt`.

### [minor] m4. `RadarScouting.IsCovered` пересобирает источники на каждый Unknown-сектор

- `D:\work\cosmoteer-global-war\src\GlobalWar.Core\World\HexSectors.cs:399-400` вызывает `IsCovered` в цикле по секторам; `D:\work\cosmoteer-global-war\src\GlobalWar.Core\Radar\WorldRadarSources.cs:116-128` при каждом вызове строит `WorldRadarSources.Build` (словарь по 120 точкам + список ~216 станций). `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:354-367` запускает обновление раз в 1.0 с.
- **Риск:** лишние O(S × R) аллокации каждый секундный тик, усиливающиеся с ростом числа физических станций на этапе 7.
- **Фикс:** строить список `StaticRadarSource` один раз на проход видимости и передавать в `IsCovered` (уже отмечено в `013-06-world-geometry.md:12` и отложено в `audit.md:75`, не исправлено).

### [minor] m5. Стриминг не поспевает за разгоном и резкими прыжками камеры наблюдателя

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:24-28`: `ActiveRadiusMeters=2500`, `Hysteresis=300`, `MaxActiveRocks=80`, `SpawnBatchPerTick=4`, `TickIntervalSeconds=0.25` → максимум 16 камней/с, ~5 с на заполнение 80 слотов; при скорости разгона x5/x10 (сотни м/с) поле впереди игрока может быть пустым, а позади дематериализованным.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:202,377-383`: не более одной целой записи за проход 0.25 с; просадка кадра на Large-флоте 1.6–2.3 с зафиксирована в `AGENTS.md`.
- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\WorldAnchors.cs:19-50`: в Observer единственный якорь это `Sim.Camera.WorldLocation` без гистерезиса/ограничения скорости; панорама по всей карте вызывает непрерывную дематериализацию/материализацию записей и камней.
- **Риск:** просадки FPS и пустые зоны при полёте на разгоне через поля и при наблюдении за боями (пункт 4 этапа 7, `roadmap.md:175`).
- **Фикс:** масштабировать batch/радиус LOD от скорости якоря, добавить анти-Churn гистерезис для камеры Observer, дробить материализацию Large-записей по кадрам (пожелание владельца из `AGENTS.md`).

### [minor] m6. Проба FPS LOD стартует только на плато 80 камней

- `D:\work\cosmoteer-global-war\src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:227-232`: `WorldPerfProbe.Begin("asteroid-field", ...)` вызывается только при `_active.Count >= MaxActiveRocks`.
- **Риск:** при перф-гейте G2 этапа 7 не измеряются пролёт через поле на разгоне, край поля и бой с материализованными пиратами в поле (компромисс 005 зафиксирован в `docs\Tech_World.md:121`).
- **Фикс:** отдельные пробы `field-traverse`, `field-edge`, `field-combat` для этих сценариев.

## Что проверено

- Привязка к миру/сейву: `WorldSpawner.Spawn` проверяет `WorldSpawned` и rule id (`WorldSpawner.cs:50-81`); `GlobalWarStateCodec.IntegrityHash` включает `WorldGenerator.StaticHash` и `WorldSpawned` (`GlobalWarState.cs:906-927`); `AsteroidFieldLod` сбрасывает кэш при смене seed/radius (`AsteroidFieldLod.cs:78-99`); `WorldGenerator.Validate` проверяет конечность туннелей/центров секторов, положительные id, зазоры тел/полей/точек/туннелей (`WorldGenerator.cs:691-1124`): находки `013-06` в HEAD закрыты.
- Якоря: единый `WorldAnchors.Collect` для видимости секторов, LOD и стратегии, Observer = камера, иначе все живые локальные корабли + fallback камера (`WorldAnchors.cs:19-85`, `GlobalWarModeManager.cs:359-368`, `StrategyRuntime.cs:303-308`).
- Границы: `Limits.WallTranspiler` подменяет две константы 100000 в `SimShipsManager.FixedUpdate` и одну в `PathfinderState.IsPassable` на `GlobalWarWorld.WorldRadius`, камера клампится тем же радиусом (`Limits.cs:68-86,142-168`); `WorldPatches.PathfinderSelfCheck` (`WorldPatches.cs:36-60`) и `ApplyRuntimeRules` (`:17-34`) на месте. `MaxObjDistFromCenter` (`D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation\SimRoot.cs:125`) в игровом коде не используется.
- Сектора: `HexSectors.Populate` покрывает диск `R + hexRadius`, `WorldGenerator.Validate` сверяет центры и принадлежность точек (`HexSectors.cs:113-179`, `WorldGenerator.cs:1020-1122`); `UpdatePlayerVisibility` multi-anchor не demotes чужие якоря (`HexSectors.cs:342-405`, тест `HexSectorsTests.cs:167-203`).
- Наблюдатель: старт без корабля, камера в `HomeSpawn`, деньги принудительно 0 в `FinishInitNewGame`/`OnGameStarting`/`Update` (`GlobalWarModeManager.cs:160-170,296-299,403-415`), стратегия и LOD работают от камеры.
- Тесты и покрытие: `AsteroidFieldLayoutTests`, `WorldGeneratorTests`, `HexSectorsTests`, `GlobalWarStateTests` проверяют Core-геометрию; `WorldSpawner`, `AsteroidFieldLod`, `WorldAnchors` юнит-тестов не имеют (только игровые логи в `docs\Tech_World.md` §8.3/§8.5).
- Самопроверка: один read-only проверяющий (`reviewer`) сверил все 10 пунктов с исходниками и подтвердил `path:line`; оговорки учтены в тексте находок (M3/M4/B1 по станциям, M1 по зазору `:201`, M2 по латентности до 7.6/8.1, m2 по жизненному циклу менеджера). Расчёт «32 из 49» для M2 проверяющим не пересчитывался.

## Что не проверено

- Игровое поведение B1/M1/M4 при реальной материализации флотов/пиратов в полях (сборка и SimHarness по условию не запускались).
- Точное число пересечений giant с обычными камнями для всех 34 реальных радиусов полей: расчёт выполнен по точному алгоритму `AsteroidFieldLayout.Generate` для репрезентативного радиуса 4600 м (сид `5287687102695221974`, 32 из 49 giant-слотов), а не по сгенерированному `WorldModel` из сборки.
- MP-режим (`WorldSpawner` fallback, отключение LOD), Observer/DevShow в живой игре, 300k/600k и старые v1/v2-сейвы с LOD: только по коду и данным `docs\Tech_World.md` §8.3/§8.5.
- Производительность `m4`/`m5` замерами не подтверждена (оценка по сложности кода и ранее записанным замерам).
