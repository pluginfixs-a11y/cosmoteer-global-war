# Tech_World: мир и карта (Этап 4)

Обновлено: 25.12.2026 23:28. Источник фактов: код `src/GlobalWar.Core/World/`, `src/CosmoteerGlobalWar/World/`, `src/CosmoteerGlobalWar/Gui/WarMapBasicGui.cs`, тесты `tests/GlobalWar.Tests/`, логи изолированного профиля `.test-run` (мод копируется в `.test-run\save\Mods\globalwar`), декомпил `D:\Temp\decomp`.

## 1. Модель мира (Core, schema v2)

- Проект `src/GlobalWar.Core/GlobalWar.Core.csproj` без ссылок на Cosmoteer/Halfling, сборка `A_GlobalWarCore.dll` (имя выбрано так, чтобы ModLoader грузил Core раньше `GlobalWar.dll`); DLL копируется `scripts/build.ps1` и `scripts/install-mod.ps1`. Файлы: `WorldMath.cs`, `WorldModel.cs`, `WorldGenerator.cs`, `RadarModel.cs`, `HexSectors.cs`.
- Сохранение: `GlobalWarSaveState` schema v2: `World` (`WorldModel`) и `WorldSpawned`. Миграция v1->v2 генерирует `World` по `Seed`/`WorldRadiusMeters`, ставит `WorldSpawned=false`; лог в `GlobalWarModeManager` при загрузке старой схемы: `STATE migrated v1->v2 world=generated spawn=false`. Старый сейв не спавнит объекты физически (`WORLD legacy spawn skipped (world model only)`), чтобы солнце в (0,0) не убило старый корабль.
- `IntegrityHash` (MP-синхронизация) включает только статику режима: schema, seed, difficulty, radius, playMode, `StaticHash(World)`, `WorldSpawned`. Профиль (`Owner/Money/Reputation/ShipSlots/FleetSlots`) исключён: это локальное зеркало `PlayerState`, и в коопе у пиров разные кошельки; деньги/команды уже хеширует `GameRoot.GetIntegrityHash` по всем `PlayerState`.
- `WorldGenerator.StaticHash` (FNV-1a по каноническому JSON) исключает `PlayerVisibility`, `ControlByFaction` секторов, `IsActive` источников радара (`IsActive=true` в проекции) и кэшируется на объект `WorldModel` (`ConditionalWeakTable`), чтобы не сериализовать мир каждый MP input-тик. `ControlByFaction` хранится в `SortedDictionary<int,float>` (детерминированный порядок ключей в `CanonicalJson`).
- Детерминизм: `SplitMix64`; одинаковый сид+радиус дают одинаковые `CanonicalJson` и `StaticHash`. Канонический порядок: тела/поля/точки/туннели/источники радара по `Id`, секторы по `(Q,R)`.

### Состав мира (сид 11333007679385531542, радиус 425 000 м, лог 23:14:38)

`WORLD spawn star=1 planets=12 moons=18 fields=34 fieldRocks=102 points=120 tunnels=3 sectors=151 radarSources=40 seed=11333007679385531542 radius=425000 doodads=65 ships=102`

- 1 солнце (`cosmoteer.planet_sun`) в (0,0), 12 планет + 18 лун (30 тел, `>= 30`), 34 астероидных поля, 120 стратегических точек (30 Station, 15 Base, 15 Shipyard, 20 Hub, 30 Deposit, 10 RadarTower; 5 ключевых: HomeHub, по ключевой базе и верфи каждой коалиции), 3 пары туннелей-кандидатов (концы `[0.2R..0.8R]`, только данные), 151 hex-сектор, 40 источников радара (10 вышек + 30 станций).
- Радиусы тел по ванильным масштабам (`WorldRulesTable`: солнце 3000, газ 2500, терра/вода/алиен 1500, рок/песок/лава 1250; `scaleFactor` 1.0 планета, 0.5 луна/солнце); проверка наложений по этим радиусам, поэтому 100k..100M проходят валидацию.
- `HomeSpawn` = 0.20R под углом 0.37 рад; `HomeHub` (`FactionId = PlayerFactionId = 0`) на 0.02R по касательной; стартовый корабль в `HomeSpawn`. Все центры `<= 0.84R`, края `<= 0.89R`, `SoftBorderRadius = 0.9R` (мягкая граница пока данные/карта).
- `PlayerFactionId = 0` (сторона HomeSpawn), коалиция 1, нейтралы -1; маппинг на реальные фракции - Этап 6.
- `WorldGenerator.Validate` проверяет минимумы, null-списки и null-элементы/вложенные `StrategicPointIds`/`ControlByFaction` (ошибка вместо NRE), конечность радиусов, отсутствие нулей/NaN/наложений, границы, HomeSpawn/HomeHub, ключевые точки, туннели (2..4, уникальные концы, `[0.2R..0.8R]`), радар (источники, 2..4 антирадарные вышки суммарно), секторы (точка ровно в одном секторе, сумма контроля 1.0, видимые есть). Тесты: `WorldGeneratorTests.cs` (86 тестов всего в наборе).

## 2. Спавн в игре (`src/CosmoteerGlobalWar/World/WorldSpawner.cs`)

- Превалидация правил ДО добавления объектов: тела - `PlanetDoodadRules`, поля - строго `RingedPOIDoodadRules`, астероиды - `GeneratedShipDoodadRules`; `SpawnAt == null` - исключение. Поля: `cosmoteer.poi_asteroid_field` + 3 реальных астероида (`cosmoteer.asteroid_s`/`m`, лимит 150, по факту 102); стратегические точки только модель/лог.
- Вызов: `GlobalWarGameModeManager.FinishInitNewGame`: `WorldPatches.ApplyRuntimeRules(true)` до `base`, затем `base`, затем `WorldSpawner.Spawn` для ВСЕХ режимов (Observer тоже), `WorldSpawned=true`; затем Observer (деньги 0, камера HomeSpawn) или `SpawnStarterShip` в `HomeSpawn`. Загрузка: `OnGameStarting(loaded=true)` -> `ApplyRuntimeRules(true)`, `RepairLegacySimMode`, `base`, `PathfinderSelfCheck`, `WORLD loaded ...`; повторного спавна нет.
- `SimRoot.MaxObjDistFromCenter` (`const 100000f`) в декомпиле не используется; реальные ограничения - 2 замены в `SimShipsManager.FixedUpdate` и 1 в `PathfinderState.IsPassable` (уже `ldsfld GlobalWarWorld.WorldRadius`), камера - prefix.

## 3. Pathfinder

- Ваниль: `DefaultTriangleSize = 2000`, `MaxPathfindIterations = 500` (`Data/nebulas/nebulas.rules`); читает `SimNebulasManager.PathfinderState.GetGroupAndIterationLimit`.
- `WorldPatches.ApplyRuntimeRules(true)` ставит 4000 в GlobalWar (`WORLD rule pathfinder maxPathfindIterations=4000 was=500 reason=globalwar`), `ApplyRuntimeRules(false)` из `Limits.GameModeOnGameStartingPostfix` возвращает 500 для не-GlobalWar.
- Самопроверка после старта/загрузки: `FindShortestPath(-0.8R..+0.8R)`: 425k `distance=340 nodes=341 maxIterations=4000 ok=True`; старый сейв 2M `distance=1600 nodes=1601 ok=True`. При `+Infinity`/0 узлов - исключение.

## 4. FPS пустого мира

- Проба `WorldPerfProbe` (без Harmony-патча, вызов из `GlobalWarGameModeManager.Update`): список независимых проб, прогрев 1.5 с, затем 600 кадров или 12 с реального времени; пробы `startup`, `map-open`, `map-closed` могут идти одновременно, каждая пишет свою строку `WORLD perf label=...` и удаляется. Повторный `Begin` с тем же label удаляет старую пробу (переоткрытие карты или новая игра не теряют замер).
- Критерий Этапа 4: `fpsAvg >= 60` и `fpsMin >= 30`. Замеры финальной сборки (радиус 425k):
  - чистый старт 23:14:38 (сид 11333007679385531542): `startup fpsAvg=75.3 fpsMin=37.4 frameMsAvg=13.25`; на сборке 22:50: `startup 85.5 / 45.8`.
  - карта: `map-open 77.2 / 47.7` (23:15), `76.2 / 47.8` (23:17), `77.9 / 56.0` (23:26); `map-closed 76.3 / 42.1` (23:18), `67.2 / 48.2` (22:51).
  - Если карту открыть в первые секунды `startup`, проба `startup` ловит разовый кадр открытия (`fpsMin=5.6..6.8`); это не критерий чистого старта.
- Критерий пройден на всех чистых точках, лестница `AsteroidsPerField` 3->1->0 не понадобилась (осталось 3). Фоллбэк 100k - только по решению владельца.
- Ограничение: `Mode.Update` в MP может вызываться несколько раз за отрисованный кадр (догон сети), поэтому `fpsAvg` пробы в MP может быть завышен; в SP замер корректен. Перемерить в MP - Этап 13.

## 5. Hex-секторы (`HexSectors.cs`)

- `HexRadiusMeters = RoundToNearest(R / 10, 500)` (425k -> 42 500; 600k -> 60 000; 300k -> 30 000; 100k -> 10 000; 2M -> 200 000); при 425k 151 сектор. При `hexRadius <= 0`/нечисловом радиусе `WorldToHex`/`HexToWorldCenter`/`Populate` бросают `ArgumentOutOfRangeException`.
- Контроль: доля весов точек фракции в секторе (включая нейтралов -1), сумма 1.0; `SectorControlRules`: `ControlledThreshold=0.6`, `ContestedThreshold=0.25`, `CaptureThreshold=0.6`, `CaptureRatePerHour=0.05`, `CaptureTickSeconds=3600` (дефолты Этапа 4 `*`). `CanFlipControl` >= 0.6; `CaptureProgressPerHour` +0.05 до 1.0.
- Туман: обзор `UpdatePlayerVisibility(world, pos, 0.12R)` -> `Visible`; вне обзора `Visible -> Explored`, `Explored` не понижается; радар переводит `Unknown -> Explored` (не `Visible`). Начальная видимость - из `HomeSpawn` с 0.12R. ИИ: `GetFullSectorInfo` без тумана.
- Обновление видимости в `GlobalWarGameModeManager.Update` не чаще 1 раза в 1 с по `Sim.LogicalTime`: Main - локальный корабль, Observer - `Sim.Camera.WorldLocation`.

## 6. Радар/разведка (`RadarModel.cs`)

- `RadarRules` (доли радиуса, дефолты Этапа 4 `*`): `TowerRange=0.12R`, `StationRange=0.08R`, `ShipRange=0.03R`, `TowerAntiRadar=0.06R`; антирадарных вышек 2..4 (по факту 4).
- Генерация вышек: первые 4 `RadarTower` жёстко принадлежат коалициям 2+2 (независимо от позиции), из остальных 6 ~20% нейтральны (-1), остальные делятся по сторонам (90/10). Поэтому в каждом новом мире есть минимум 2 вышки каждой коалиции, а антирадар получают ровно 2 вышки коалиции 0 и 2 вышки коалиции 1 (гарантия генератора, проверяется тестами). `Validate` проверяет суммарный антирадар 2..4 (не 2+2, чтобы старые v2-сейвы с прежним распределением вышек оставались загружаемыми). Регресс-тесты: сиды 1, 5, 5141, 193204 (ранее 5141 и 193204 падали с `anti-radar towers, got 1`).
- Источники: `RadarTower` (Kind=Tower) и `Station` (Kind=Station). `CoverageAt(world, point, observerFaction)` = точка в радиусе активного источника наблюдателя и НЕ внутри антирадара активного источника другой фракции; свой антирадар не подавляет; `RemoveSource`/`IsActive=false` убирают покрытие; `GetCoveredSectors` согласован с `CoverageAt`. UI разведки - Этап 12.

## 7. Базовая карта и строки (`Gui/WarMapBasicGui.cs`, `mod/strings/*.rules`)

- Кнопка «Карта войны» в панели команд корабля (`Install` из `CreateModeSpecificGui`; ошибка установки логируется и пробрасывается, не глотается). Карта - `DialogBase` с `UpdateParent=true`, закрывается «Закрыть» или Esc (`Inputs.General.Cancel`).
- Рисование: `WidgetDelegatedRenderer`; статическая геометрия (фон, граница, hex-сетка по контролю/туману, тела, поля, точки) кэшируется в `GraphicsArray<Quad>` и пересобирается по размеру/видимости; маркер игрока каждый кадр; память в кадре не выделяется. Панель 720px, виджет карты 560px; заголовок `Label` 56px, `VAlignment.Top`, padding top 10 (иначе верх букв режется маской). Файл один - Этап 12a развивает его в `WarMapGui.cs`.
- Строки: `GlobalWar/MapButton`, `MapTitle`, `MapClose`, `MapLegend` в RU/EN. **Обязательный заголовок файлов строк:** первые две строки `__Name = "Русский"` (или `"English"`) и `__DebugOnly = false` - без них игра не считает файл языковым. Проверено в изолированном профиле 23:13-23:26: режим «Глобальная война», форма (Режим/Сложность/Сид мира/Размер мира «Нормальный (425 000 м)»), кнопка «Карта войны», карта «Карта войны»/легенда/«Закрыть» - всё по-русски; скриншоты `D:\Temp\gw_v4_form.png`, `D:\Temp\gw_v7_map.png`.
- Исправлен `scripts/prepare-test-profile.ps1`: мод копируется в `.test-run\save\Mods\globalwar` и включается оттуда, потому что Cosmoteer читает папки модов только из `RootSavePath\Mods` (или Steam Workshop), а путь `build\mod` в EnabledMods видит только ModLoader (DLL грузились, а `mod.rules` и строки - нет).
- Отклонения от плана (приняты, зафиксированы): вместо 4 ключей легенды (`MapLegendControl/Fog/Player/Hint`) один `MapLegend`; на карте нет подписей объектов; панель фиксированная 720x560, а не ~70% экрана; `MapHint` не добавлен.

## 8. Результаты прогонов 25.12.2026 (изолированный профиль, мод из `Mods\globalwar`)

- Сборка: `dotnet test` 86/86, `dotnet build CosmoteerGlobalWar.sln -c Release` - 0 ошибок, `build.ps1` собирает `A_GlobalWarCore.dll` (61 440 Б) и `GlobalWar.dll` (109 056 Б); `PATCHES applied=15 failed=0`, `BOOT ok`.
- Новый мир 425k (23:14, сид 11333007679385531542): `NEWGAME request ... worldRadius=425000`, `LIMIT runtime ... reason=new game`, `WORLD rule pathfinder ... was=500 reason=globalwar`, `WORLD spawn ...` (см. §1), `NEWGAME spawned ship=B10E5B28 pos=(79247.8,30737.3)`, `WORLD pathfinder check ... ok=True`, `MODE START loaded=False ... schemaVersion=2`.
- QuickSave 23:27:18 (187 345 Б) + QuickLoad 23:27:25: `MODE loaded: schemaVersion=2 ... worldRadius=425000`, `WORLD pathfinder check ... ok=True`, `WORLD loaded radius=425000 doodads=65 ships=103 sectors=151`, повторного `WORLD spawn` нет, исключений нет. (Проба `map-closed` в этом прогоне испорчена паузой загрузки 7.8 с: `fpsAvg=32.5 fpsMin=0.1` - это не замер карты; чистый `map-closed` см. §4.)
- Старый сейв v1 (21-06-40, сид 7953910313656425151, радиус 2M), загрузка 23:28:08: `STATE migrated v1->v2 world=generated spawn=false`, `MODE loaded: schemaVersion=2 ... worldRadius=2000000`, `WORLD pathfinder check distance=1600 nodes=1601 ... ok=True`, `WORLD legacy spawn skipped (world model only) radius=2000000 doodads=0 ships=1`, без краша.
- Observer/DevShow в игре на финальной сборке не прогонялись (код спавнит мир для всех режимов до ветки Observer; при загрузке `WorldSpawned=true` идёт путь `WORLD loaded`; проверить владельцу). 300k/600k проверены тестами (`WorldGeneratorTests`, `HexSectorsTests`), в игре - за владельцем.

## 9. Фоллбэк границы 100 км (О-12, Q11/Q21)

- Условие: патч стены реально не работает на практике (корабль клампится на 100 км, ломается камера/pathfinder). Пока стена работает (спавн/selfcheck на 425k/2M; лог владельца 22:00: 179 431 м на Active) - фоллбэк НЕ применяется.
- Решение о 100 км принимает владелец (пресеты 300/425/600 утверждены 25.12.2026 22:03). Процедура: владелец подтверждает переход -> обновить `WorldRadiusPresets`/`DefaultWorldRadiusMeters` и тексты размеров, `Tech_Base.md`/`Tech_World.md`; `WorldGenerator` уже принимает `100_000`, тест `Generate(100_000)` зелёный; перегенерировать мир и перемерить FPS/pathfinder тем же `WorldPerfProbe`/`PathfinderSelfCheck`.

## 10. Что осталось владельцу

- Установлена сборка 23:28 (обе DLL + strings с заголовком `__Name`) в профиль владельца. Проверить: «Новая игра» -> «Глобальная война» (русские подписи), мир 425k, кнопка «Карта войны», полёт к планете/полю дальше 100 км (камера/pathfinder), загрузка своих старых сейвов (v1 мигрирует, `WORLD legacy spawn skipped`), Observer/DevShow, сохранение/загрузка нового мира.
- Не проверено агентом: MP-синхронизация Этапа 4 (IntegrityHash исправлен по ревью, но в коопе не перемерян; Этап 13), полное наполнение полей (Этап 7), физика мягкой границы (нет в Этапе 4), точный `fpsAvg` пробы в MP при догоне сети.
