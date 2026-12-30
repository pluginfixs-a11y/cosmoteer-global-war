# Tech_Grid: лимиты постройки и тестовый корабль 2000+ деталей (7.1 / 7.0)

Обновлено: 30.12.2026. Итерация 019 (7.1, закрывает 7.0 из `docs/plans/roadmap.md:174`).
Спека: `specs/019-stage7/7.1-grid/{requirements,plan,audit}.md`. Разбивка этапа 7: `specs/019-stage7/breakdown.md`.

## Лимиты постройки (проверено по исходникам и данным игры)

| Что | Ваниль | Huge Ships (Standard Mods) | Наш мод | Проверено |
|---|---|---|---|---|
| `MaxBorders` (ShipRules) | `Left=-60 Right=60 Top=-60 Bottom=60` = 120x120 (`Data/ships/base_ship.rules:6-11`) | override ±500 = 1000x1000 (`Standard Mods/huge_ships/mod.rules:13-24`) | override ±500 = 1000x1000 (`mod/mod.rules:11-24`, `MaxBorders` 16-22); действует на ShipRules, наследующие `base_ship.rules` (модовые правила без наследования сохранят свои границы) | в игре: `DEVGRID limits maxBorders=(-500,-500,500,500) width=1000x1000 minIncluded=1 maxCellIncluded=1 outside501=0`; `IntRect` полуоткрытый: ячейки -500..499 |
| Кому действует | всем ShipRules, наследующим `base_ship.rules` | глобально, не только игроку | глобально, **игроку и NPC** (решение владельца 30.12.2026 «Huge и для npc тоже»; не сужаем) | в игре: `DEVGRID rules npc=Enforcer maxBorders=1000x1000 valid=1` |
| `MaxDiagonalBorders` | вычисляется из `MaxBorders` (`ShipRules.cs:477`), отдельного override нет | ромб ±1000 | ромб ±1000 | в игре: `diag=2000x2000` |
| `CategoryLimits` / `CategoryNouns` | пусто (`base_ship.rules:3-4`) | не заданы | не заданы | исходники; отдельных лимитов категорий нет |

Проверка blueprint (`BlueprintPart.cs:408-456`, `BlueprintPartsManager.cs:83,89,343-379`, `Ship.cs:818-829`):
`UpdateValidity(ship)` выставляет `InvalidReasons`: `NotContiguous` (связность по `PhysicalRect` с учётом `PartRules.AllowedContiguity` в обе стороны, `CommonBaseContiguityManager.cs:560-605`), `ProhibitedZones` (`Rules.ProhibitedBy` × `PhysicalRect` против запретных клеток всех частей, `PartRules.cs:1242-1290`), `MaxBordersExceeded` (`!ship.Rules.MaxBorders.Contains(Rect)`, `Rect` - нормальный габарит части), `RequiredCategoriesNotMet`, `CategorySlotsExceeded`, `PartNotBuildable`, `PartLocked`; `AreBlueprintsValid = BlueprintParts.IsValid && BlueprintDoors.IsValid`. `BlueprintPartsManager.LoadSaveData` (`:137-174`) отбрасывает часть, если её нормальный `Rect` пересекает уже занятую нормальную клетку (`HasPartAt(rect)`), и считает `flipX` только при `IsFlippable`, `rot` - только при `IsRotateable`.

Импорт PNG в редакторе (`BuildToolbox.cs:3604-3612`): если PNG шире `MaxBorders`, редактор предупреждает, но по согласию копирует форму (`CopyShapeFromTextureData`) - это не валидация blueprint.

## Тестовый корабль `globalwar.heavy_grid`

Требование 7.1: 2000+ деталей, не mother-ship (этап 11), шире ванильных 120x120 (проверяет Huge и NPC-спавн), меньше 1000x1000, валидный blueprint, грузится/летает/поворачивает, держит сейв/загрузку, FPS сцены с одним кораблём.

- Регистрация: `mod/mod.rules:34-39` `Action = AddMany`, `AddTo = "<builtin_ships/builtins.rules>/Ships"`, `{ ID = "globalwar.heavy_grid"; File = "ships/heavy_grid/heavy_grid.ship.png"; }`. `BlueprintCatalog` (44 id) не менялся: тестовый корабль намеренно вне каталога и `VerifyBlueprints` (44/0), но материализуется по зарегистрированному builtin ID (7.1 F233).
- Генератор: `scripts/build_heavy_grid_ship.py` (Python + Pillow, вне `build.ps1`): декодирует ванильный `Data/builtin_ships/Starter/Model-L.ship.png` (PNG LSB-first по R/G/B, 4 байта длины big-endian, `COSMOSHIP` + gzip + OBNode), клонирует 2 core по сдвигу X=146.
  - `Parts`: 40+40 деталей; `Doors`: 26+26 дверей со сдвигом; `Roles` = 1 роль `Redshirt` не дублируется (дубль ID ломает `RoleManager.ReadFrom`, `:265`).
  - Filler: прямоугольник `cosmoteer.structure` x=6..139, y=-6..9 (134x16=2144) минус запретные клетки (12 шт., все `thruster_small_2way`: `(6..8,3..4)` и `(137..139,3..4)`) = 2132, плюс 2 пути прикрепления по 4 клетки на y=-5 (x=2..5 и x=140..143). Всего `2*40 + 2132 + 8 = 2220` деталей, 52 двери.
  - Габарит (нормальные `Rect`): x=-6..151, y=-7..9 (158x17 тайлов; `min_x=-6,max_x=152,min_y=-7,max_y=10` в полуоткрытых координатах). Ширина 158 > 120, обе стороны < 1000. Filler не заходит в нормальные/физические/запретные клетки core; связность и `ProhibitedZones` проверяются в генераторе копией игровой логики для частей `Model-L` (категория `default`, боковые `AllowedContiguity` с учётом `rot/flipX` в обе стороны; угловая контигуальность и категория `tall` в генераторе не реализованы, для текущих деталей не нужны).
  - Ключ к форме: `Model-L` содержит `structure_1x2_wedge`/`armor_*_wedge` с флагами `IsFlippable`/`AllowedContiguity = [Right, Bottom]`; после поворота/флипа нижние клетки core не принимают соседа снизу, поэтому сетка пристыкована сбоку через `laser_blaster_small` (ячейки `(2,-5)`/`(143,-5)`), а не снизу.
- Выход: `mod/ships/heavy_grid/heavy_grid.ship.png` (15385 Б, 512x512, sha256 `7a3d67e236e61efdf10a08b413100a3c9b0658d82cf821b67a99e4173e24e01b`) + `heavy_grid.meta.json` (2220 деталей, 52 двери, 158x17, min/max, sha256). Повторная генерация даёт тот же SHA-256 (проверено).
- Масса в игре 886.7 т; экипаж 16/16; тяга/поворот от двигателей двух core, соединённых структурой.

## Проверка в игре (`.test-run`, 30.12.2026)

Профиль: `scripts/prepare-test-profile.ps1`, запуск `D:\steam\steam.exe -applaunch 799600 --rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`, новая игра Global War Observer 425k. Временный dev-хук `DevGridProbe` + `dev-grid*.txt` после замеров удалены (в финальной сборке и чистом смоуке строк `DEVGRID`/`grid-ship` нет).

Доказательства (лог `.test-run/save/Mods/globalwar/global-war.log`, копии `D:\Temp\gw71_log_run2.txt`, `gw71_log_run3_limitcheck_partial.txt`, `gw71_log_materialize.txt`, `gw71_log_clean_smoke.txt`):

- Загрузка чертежа: `DEVGRID blueprint found=1 id=globalwar.heavy_grid file=heavy_grid`; `DEVGRID blueprint parts=2220 doors=52 valid=1 invalid=0 reasons=None maxBorders=1000x1000`; `DEVGRID doorsValid=1 invalidPartsShown=0`.
- Лимиты/NPC: `DEVGRID rules npc=Enforcer maxBorders=1000x1000 valid=1`; `DEVGRID limits maxBorders=(-500,-500,500,500) width=1000x1000 minIncluded=1 maxCellIncluded=1 outside501=0 diag=2000x2000` (полуоткрытый `IntRect`: -500..499, ширина 1000).
- Спавн: `DEVGRID spawn ok=1 error=none restored=0 parts=2220 partsLive=2220 doors=52 mass=886.7 crew=16 crewCap=16`.
- Движение/поворот (`MoveCommand` на +15 км/+5 км): t=2 c `speed=4.42 rotDeg=13.6 angVel=0.2401 nan=0`; t=5 c `speed=7.49 rotDeg=73.0 nan=0`; t=10 c `speed=18.72 rotDeg=108.6 nan=0`; t=15 c `speed=23.40 rotDeg=108.6 nan=0`. Порог `speed>1`, поворот >=10°, NaN=0 выполнен.
- Roundtrip состояния: `DEVGRID roundtrip ok=1 partsBefore=2220 partsAfter=2220 raw=624222 bytes=43044` (`StrategyAdapter.EncodeShipState`/`DecodeShipState(base64, MaxStateBytesVersion=2)`; `raw` - длина сырого OBNode, `bytes` - длина base64).
- Сейв/загрузка: сохранение штатным меню (`STRAT save bg bytes=1816035 ms=12.6`, файл `heavytest.savedgame` 84362 Б), выход, перезапуск, загрузка: `MODE loaded ... schemaVersion=4 seed=13532951802464763116 ... Observer`; `WORLD loaded radius=425000 doodads=65 ships=1 sectors=151`; `DEVGRID reload found=1 parts=2220 partsLive=2220 doors=52 crew=16 pos=(81652.0,31507.0)`. Детали и экипаж сохранились.
- Материализация через штатную запись стратегии (без временного флага clean): в `StrategyState.Fleets` добавлена запись `F233` с одним `ShipRecord` (`BlueprintId=globalwar.heavy_grid`, `Crew=-1` чтобы не срезался экипаж), рантайм сам материализовал: `STRAT materialize record=F233 ships=1 spawned=1 restored=0 player=300 ms=88.5`; `DEVGRID materialize spawned=1 parts=2220 partsLive=2220 doors=52 crew=16`. То есть путь `StrategyRuntime.MaterializeJob -> StrategyAdapter.CreateShip -> BuiltinShips.TryGetShip -> ShipFile.LoadFullShip` для 2220 деталей работает.
- FPS (изолированная сцена: чистое окно 30 с после спавна/roundtrip, 1 тяжёлый корабль, 65 doodad, Observer; на время окна временным флагом `dev-grid-clean.txt` пропускались `_asteroidLod`/`_strategy.Update`/`_radar.Update`, то есть замерена стоимость самого корабля + мира без стратегии/радара/LOD): `WORLD perf label=grid-ship radius=425000 fpsAvg=162.1 fpsMin=46.9 frameMsAvg=6.17 frameMsMax=21.32 frames=4863 elapsedSec=30.0 ships=1 doodads=65`. Порог `fpsAvg>=60`, `fpsMin>=30` выполнен. Стартовое окно (спавн мира/корабля) содержит разовый спайк 232.6 мс (`fpsMin=4.3`), в чистое окно не входит. FPS полного игрового тика со стратегией/радаром/LOD на 2000+ деталях не измерялся (отдельная сцена перф-гейта - 7.7).
- Финал (снимок итерации 7.1 на 30.12.2026; актуальные числа - `docs/Tech_Perf.md`, 546+ тестов и `PATCHES applied=30`): 461/461 xUnit (включая 3 `HeavyGridBlueprintTests`); `SimHarness` 50 ч: `stateHash=60a271252146656e`, `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`, avg 0.107 / p99 0.298 мс; чистый смоук `.test-run`: `PATCHES applied=18 failed=0`, `BOOT ok`, `STRAT blueprints ok=44 missing=0`, `MODE new ... Observer`, `WORLD spawn ... ships=0`, ошибок 0, следов dev-хука нет; `ships/heavy_grid/heavy_grid.ship.png` есть в `build\mod` и `.test-run\save\Mods\globalwar\ships\heavy_grid\`.

## Что не проверено и риски

- Отдельный чертёж >1000 тайлов для фактического срабатывания `InvalidReasons.MaxBordersExceeded` в игре не собирался; путь проверен по исходнику (`BlueprintPart.cs:426-429`), лимиты и валидность `heavy_grid` (158x17) проверены в игре.
- `CrewSourceRoles` в чертеже оставлен от первого core (2 записи `crew_quarters_*`); сетка filler из 2140 `cosmoteer.structure` непроходима для экипажа (`CrewSpeedFactor=0`, `InternalWalls=[All]`, `NoAutoDoors=true`), поэтому экипаж и ремонт локализованы внутри каждого core (коридоры только там), а два core не соединены путём экипажа. В игре `crew=16 crewCap=16`, корабль летает и поворачивает; если понадобится общий проход/ремонт сетки или отдельный экипаж второго core, генератор нужно дополнить (замена хребта filler на `cosmoteer.corridor` + двери либо сдвиг ключей `CrewSourceRoles`, меняет PNG SHA-256/meta/тесты - отложено).
- Тестовый корабль не является mother-ship и не проверялся в бою/10v10 (этапы 7.2/7.7/7.8 и 11c); FPS замерен для одного корабля в Observer с отключёнными стратегией/радаром на время окна, не для боя.
- `globalwar.heavy_grid` не входит в `BlueprintCatalog` (44 id) и `VerifyBlueprints` - это тестовый корабль, не флот стратегии; ручная стратегическая запись с дефолтным `ShipRecord.Crew` теперь `-1` (экипаж чертежа не срезается; явный `0` по-прежнему обнуляет экипаж).
- Лимиты вне Global War: стена/камера/pathfinder = 2 000 000 м и снятие `MaxAbsLinearVelocity` глобальны при включённом моде (не только в GW); конфликт с другим модом на те же `ldc.r4 100000f` даёт fail-closed ошибку транспилера. `MaxBorders` override действует на правила, наследующие `base_ship.rules`.
- `xUnit` проверяет PNG-сигнатуру, `meta.json` и SHA-256; декодирование встроенного OBNode выполняет генератор (`decode_ship(png) == bytes(out)` + точная проверка валидности), тест на это ссылается, отдельного C#-декодера в тесте нет.
- 300k/600k и MP не проверялись (вне 7.1); на 18 патчах кооп остаётся ручной проверкой владельца.

## Воспроизведение

1. `python scripts\build_heavy_grid_ship.py` (нужен Pillow и ванильный `Model-L.ship.png`; при необходимости `--game`, `--out-dir`).
2. `pwsh -File scripts\build.ps1`.
3. Финальная проверка: `dotnet test`, 50 ч `SimHarness`, чистый смоук `.test-run` (без dev-следов).
4. Игровые замеры 7.1 (чертёж, движение, roundtrip, сейв/загрузка, materialize, FPS): временный `DevGridProbe` в репозитории не сохранён (удалён после замеров; исходник не коммитился), доказательства - выдержки логов в `specs/019-stage7/7.1-grid/audit.md` и копии `D:\Temp\gw71_log_*.txt`. Для повторного замера нужно временно воссоздать хук по описанию `specs/019-stage7/7.1-grid/plan.md` решение 5 и после удалить его и `dev-grid*.txt`.

Ссылка для этапа 11a: лимиты 1000x1000 (ромб 2000x2000) действуют и на NPC; blueprint 2220 деталей / 158x17 принимается, материализуется штатной записью и сохраняется/загружается.
