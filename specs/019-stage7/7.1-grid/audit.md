# 7.1 (019): лимиты постройки и тяжёлый тестовый корабль 2000+ деталей - аудит

Дата: 30.12.2026. База: `8a9a17e`. Требования: `requirements.md`; план: `plan.md`; итог: `docs/Tech_Grid.md`.

## Сделано

- `mod/mod.rules:34-39`: `AddMany` в `<builtin_ships/builtins.rules>/Ships` -> `globalwar.heavy_grid` = `ships/heavy_grid/heavy_grid.ship.png`.
- `scripts/build_heavy_grid_ship.py`: генератор из ванильного `Model-L.ship.png`; 2 core + structure-сетка, итог 2220 деталей, 52 двери, 158x17 тайлов, sha256 PNG `7a3d67e236e61efdf10a08b413100a3c9b0658d82cf821b67a99e4173e24e01b` (15385 Б). Встроенная проверка повторяет `BlueprintPartsManager` (нормальные `Rect`, `PhysicalRect`+`AllowedContiguity` в обе стороны, `ProhibitedZones`), повторный запуск даёт тот же SHA-256.
- `mod/ships/heavy_grid/heavy_grid.ship.png` + `heavy_grid.meta.json` (коммитятся).
- `tests/GlobalWar.Tests/HeavyGridBlueprintTests.cs`: 3 теста (AddMany/ID/File, PNG+meta+hash+2220/158x17, каталог 44 id без тестового корабля). `dotnet test`: 461/461.
- Временный dev-хук `DevGridProbe.cs` (+`GlobalWarModeManager.cs`, `WorldPerfProbe.cs`, `dev-grid*.txt`) использован для замеров и удалён/откачен; `git diff --stat` по `GlobalWarModeManager.cs`/`WorldPerfProbe.cs` пуст, в `build/mod/GlobalWar.dll` нет строк `DEVGRID`/`grid-ship`/`DevGridProbe`.
- Документы: `docs/Tech_Grid.md` (новый), `docs/Tech_Base.md` (ссылка), `docs/plans/roadmap.md` (статус 7.1), `AGENTS.md` (60 строк, статус 7.1).

## Ключевые находки и исправления по ходу

1. Первый вариант сетки (2x Model-L + прямоугольник 135x16 = 2240, сдвиг 146): игра приняла 2238 частей/50 дверей, `invalid=3 NotContiguous, ProhibitedZones`. Причины: (a) `HasPartAt(Rect)` считает нормальные `Rect`, а не `Size`/примерную сетку; (b) связность идёт по `PhysicalRect` и `AllowedContiguity` (у `structure_1x2_wedge`/`armor_*_wedge` после `rot/flip` нет приёма снизу); (c) `ProhibitRects` у `thruster_small_2way` многострочные, старый парсер их пропускал. Исправлено: точный парсер наследования `.rules` и `ProhibitRects`, прямоугольник x=6..139 y=-6..9 минус запретные клетки + боковые пути по 4 клетки на y=-5; `valid=1 invalid=0`, `parts=2220 doors=52`.
2. `strategyAdapter.CreateShip` с `Crew=0` давал `crew=0` и `speed=0`; `Crew=-1` (пропуск summary fallback) дал `crew=16 crewCap=16`, движение 4.42..23.40 м/с, поворот 13.6°..108.6°, `nan=0`.
3. Первый FPS-замер (30 с сразу после спавна) захватил стартовый спайк мира и roundtrip (`fpsMin=2.7..6.5`, `frameMsMax=154..376` мс). Чистое окно после спавна/roundtrip с одним кораблём (clean-флаг пропуска стратегии/радара/LOD на время окна): `fpsAvg=162.1 fpsMin=46.9 frameMsMax=21.32`, 4863 кадра, 30 с, `ships=1 doodads=65` - порог 60/30 выполнен. Это изолированная сцена (стоимость корабля и мира без стратегии/радара/LOD), не полный игровой тик; FPS полного тика - перф-гейт 7.7.

## Лог игры (выдержки)

Из `.test-run/save/Mods/globalwar/global-war.log` (копии: `D:\Temp\gw71_log_run2.txt`, `D:\Temp\gw71_log_run3_limitcheck_partial.txt`, `D:\Temp\gw71_log_materialize.txt`, `D:\Temp\gw71_log_clean_smoke.txt`):

```
12:39:52.608 PATCHES applied=18 failed=0
12:40:38.201 STRAT blueprints ok=44 missing=0
12:40:38.511 DEVGRID blueprint found=1 id=globalwar.heavy_grid file=heavy_grid
12:40:38.553 DEVGRID blueprint parts=2220 doors=52 valid=1 invalid=0 reasons=None maxBorders=1000x1000
12:40:38.553 DEVGRID doorsValid=1 invalidPartsShown=0
12:40:38.674 DEVGRID rules npc=Enforcer maxBorders=1000x1000 valid=1
12:45:44.729 DEVGRID limits maxBorders=(-500,-500,500,500) width=1000x1000 minIncluded=1 maxCellIncluded=1 outside501=0 diag=2000x2000
12:40:38.750 DEVGRID spawn ok=1 error=none restored=0 parts=2220 partsLive=2220 doors=52 mass=886.7 crew=16 crewCap=16 pos=(79247.8,30737.3)
12:40:40.757 DEVGRID motion t=2.0 pos=(79246.8,30733.4) speed=4.42 rotDeg=13.6 angVel=0.2401 nan=0
12:40:41.983 DEVGRID roundtrip ok=1 partsBefore=2220 partsAfter=2220 raw=624222 bytes=43044
12:40:43.983 DEVGRID motion t=5.0 pos=(79253.8,30715.4) speed=7.49 rotDeg=73.0 angVel=0.4151 nan=0
12:40:48.988 DEVGRID motion t=10.0 pos=(79309.1,30723.5) speed=18.72 rotDeg=108.6 angVel=0.0003 nan=0
12:40:53.985 DEVGRID motion t=15.0 pos=(79412.3,30758.2) speed=23.40 rotDeg=108.6 angVel=-0.0000 nan=0
12:40:54.985 DEVGRID done elapsed=16.0 perfStart=grid-ship
12:41:26.490 WORLD perf label=grid-ship radius=425000 fpsAvg=162.1 fpsMin=46.9 frameMsAvg=6.17 frameMsMax=21.32 frames=4863 elapsedSec=30.0 ships=1 doodads=65
12:42:51.849 STRAT save bg bytes=1816035 ms=12.6
12:43:59.372 MODE loaded: schemaVersion=4 seed=13532951802464763116 difficulty=NormalPlus worldRadius=425000 playMode=Observer ...
12:44:03.797 WORLD loaded radius=425000 doodads=65 ships=1 sectors=151
12:44:04.117 DEVGRID reload found=1 parts=2220 partsLive=2220 doors=52 crew=16 pos=(81652.0,31507.0)
```

Штатная материализация (отдельный прогон, без clean-флага, запись `F233` в `StrategyState.Fleets`):

```
12:48:31.173 DEVGRID materialize queued record=F233 ship=101931 pos=(79247.8,30737.3) strategyTick=0
12:48:31.511 DEVGRID materialize spawned=1 parts=2220 partsLive=2220 doors=52 crew=16 pos=(79247.8,30737.3)
12:48:31.516 STRAT materialize record=F233 ships=1 spawned=1 restored=0 player=300 ms=88.5
```

Финальная проверка (без хука):
- `build.ps1`: 0 ошибок, `SimHarness smoke ok`; `GlobalWar.dll` 340992 Б, `A_GlobalWarCore.dll` 262656 Б.
- `dotnet test`: 461/461.
- 50 ч `SimHarness`: `stateHash=60a271252146656e`, `DETERMINISM ok hash1=60a271252146656e hash2=60a271252146656e`, `invariants=0`, `negative=0 nan=0 outside=0`, avg 0.107 / p99 0.298 мс; отчёт `D:\Temp\gw_sim_50h_019_71.json`.
- Чистый смоук `.test-run`: `PATCHES applied=18 failed=0`, `BOOT ok`, `MODE new ... Observer`, `WORLD spawn ... ships=0`, `STRAT blueprints ok=44 missing=0`, ошибок 0, `DEVGRID|grid-ship` = 0 совпадений, `ships/heavy_grid/heavy_grid.ship.png` в `build\mod` и `.test-run\save\Mods\globalwar`.

## Goldfish плана 7.1 (3 линзы, `hy4-flash`) и что учтено

- block `Roles` дважды: не дублируем, 1 роль `Redshirt`; отражено в плане/Tech_Grid.
- major: `DecodeShipState(string base64, int version)` - план/факты исправлены; `Crew=-1`; снятие тега `globalwar.strat.*` после dev-спавна; `EncodeShipState` base64; фактические номера строк `ShipFile.cs:77-80`, `StrategyAdapter.cs:45-70`; `ship.Crew.Assigned.Count`; `WorldPerfProbe.Begin` уже имел дефолты 12 с/600 (перегруз всё же добавлен и откачен).
- major: декодирование OBNode/валидность - генератор сам проверяет `decode_ship(png)==bytes(out)` и точную валидность; в xUnit отдельного C#-декодера нет (отложено, зафиксировано в plan/Tech_Grid).
- major: список файлов отката (`DevGridProbe.cs`, `GlobalWarModeManager.cs`, `WorldPerfProbe.cs`, `dev-grid*.txt`), `git diff 8a9a17e`/финальный смоук без следа - выполнено.
- major: `STRAT materialize` через штатную запись - сделано (F233, 88.5 мс); сейв/загрузка - сделано (`reload found=1`, 2220 деталей).
- minor: `CrewSourceRoles` второго core не сдвигались (отложено, в игре `crew=16 crewCap=16`, полёт/поворот работают); доки пишутся после проверки API; `VerifyBlueprints` 44/0 - только регрессия, регистрация доказывается `DEVGRID blueprint found=1`.

## Не проверено / отложено

- Чертёж >1000 тайлов для фактического `MaxBordersExceeded` в игре (путь по исходнику `BlueprintPart.cs:426-429`, лимиты 1000x1000 и валидность 158x17 проверены в игре).
- `CrewSourceRoles` второго core (Goldfish minor).
- Бой/10v10 2000+ (7.2/7.7/7.8), mother-ship (11c), 300k/600k, MP на 18 патчах.
- `install-mod.ps1` выполнен 30.12.2026 13:01 при закрытой игре: бэкап `settings.rules.bak-globalwar-20261230-130107`, установлены `GlobalWar.dll` (340992 Б, sha256 `5F52982597E6DF1991548058CD50F2231AB010A08B03063F857D062D08A1ABE2`), `A_GlobalWarCore.dll` (262656 Б, sha256 `9594B8C37E9207CE5371E97735CB60DABB6978A467461253B8861829FC00143B`), `mod.rules`, `ships/heavy_grid/`.

## Код-ревью `reviewer` (`opencode-go/deepseek-v4.1-flash`)

Blocker/major нет. Minor/nit и что сделано:
- minor: самопроверка генератора покрывала только категорию `default` и боковые `AllowedContiguity` - сузили формулировку в `docs/Tech_Grid.md` (для частей `Model-L` этого достаточно); код не расширяли.
- minor: `ChildMap` сериализуется `sorted()` - для `Model-L`/итога `ref=0`, сейчас безвредно; оставлено (порядок ключей не менялся, SHA стабилен).
- minor: xUnit не декодирует PNG - добавлен эталонный sha256 литералом в `HeavyGridBlueprintTests` (защита от одновременно перегенерированных meta+SHA).
- minor: индекс `.rules` в генераторе зависел от порядка ФС - `os.walk` теперь сортирует `dirs`/`files`; повторная генерация дала тот же SHA-256 `7a3d67e2...e24e01b`.
- minor: устаревшие ссылки `roadmap.md:173` -> `174` (после вставки строки статуса), диапазоны `BlueprintPart.cs:408-456`, `BlueprintPartsManager.cs:137-174`, `mod/mod.rules:13-24` - исправлено в `Tech_Grid.md`/`requirements.md`/`plan.md`.
- Отложено: `CrewSourceRoles` второго core (см. выше); C#-декодер PNG в тесте.

## Малый багхант iceman 30.12.2026 (после закрытия 7.1)

Запрос владельца «прогони мелкий багхант только на iceman»: `bughunter` на `opencode-go/iceman-contributor-free`, отчёт `reports/iceman-01-artifacts.md` (0 blocker / 0 major / 4 minor, самопроверка вложенным `reviewer` на той же модели подтвердила все 4). Все 4 minor починены:
- `scripts/build_heavy_grid_ship.py:532-537`: двойной сдвиг объединённой маски core (фантомные клетки x~286-297) - `all_normal/all_prohibited` теперь просто копии `core_normal/core_prohibited` (placed уже содержит оба сдвинутых core). Повторная генерация дала тот же PNG sha256 `7a3d67e2...e24e01b` (15385 Б), meta тот же.
- `scripts/build_heavy_grid_ship.py:159-161,169-174`: Link на null (0xFE) теперь парсится в `None` и сериализуется обратно `0xfe` (round-trip синтетического null-Link `04fe` ок; текущий `Model-L` таких узлов не имеет).
- `tests/GlobalWar.Tests/HeavyGridBlueprintTests.cs:63-82`: точные проверки meta (parts 2220, doors 52, 158x17, bounds -6..152/-7..10, png_bytes 15385, image_size 512, embedded_bytes 8117) + эталонный sha256.
- `docs/plans/roadmap.md:384`: «код этапа 7 не начат» -> «код 7.1 закрыт, 7.2+ не начат».
Ревью `reviewer` (deepseek-v4.1-flash): blocker/major/minor нет (1 nit: лишние дублирующие >= asserts в тесте). `dotnet test` 461/461 (на базе 7.1 `80d524d`; 494/494 было ошибочной записью, 37 тестов 7.2 добавились в 020), `build.ps1` зелёный.

## Гейты

- Goldfish плана: 3 линзы завершены, находки внесены в план (см. выше).
- `reviewer` (deepseek-v4.1-flash): завершён, blocker/major 0; minor/nit разобраны выше.
- Goldfish drift-check (`hy4-flash`, 2 рыбки: чеклист против репо и доки против кода/логов): завершён, blocker/major 0. Исправлены minor: `BlueprintPart.cs:426-429`, список копий логов (добавлен `gw71_log_run3_limitcheck_partial.txt`), дата `AGENTS.md` 30.12.2026, оговорка «FPS изолированной сцены без стратегии/радара/LOD» в `AGENTS.md`/`roadmap.md`/`Tech_Grid.md`, `mod/mod.rules:11-24`/`MaxBorders` 16-22, шаг воспроизведения удалённого хука переписан честно; `scripts/__pycache__` удалён.
