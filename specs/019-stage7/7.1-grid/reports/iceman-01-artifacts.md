# 019 / 7.1 heavy_grid artifacts — iceman-01 (read-only)

Дата: 2026-12-30. Модель: opencode-go/iceman-contributor-free. Код не менялся.

## Область
- `scripts/build_heavy_grid_ship.py`
- `mod/ships/heavy_grid/heavy_grid.ship.png` + `mod/ships/heavy_grid/heavy_grid.meta.json`
- `mod/mod.rules` (AddMany)
- `tests/GlobalWar.Tests/HeavyGridBlueprintTests.cs`
- `docs/Tech_Grid.md`, ссылки в `docs/Tech_Base.md` и `docs/plans/roadmap.md`
- Сверка с декомпилом: `D:\Temp\decomp\cosmoteer/Cosmoteer.Ships.Blueprints/BlueprintPart.cs`, `BlueprintPartsManager.cs`, `D:\Temp\decomp\cosmoteer/Cosmoteer.Ships/ShipRules.cs`, `D:\Temp\decomp\cosmoteer/Cosmoteer.Ships.Parts/PartRules.cs`; `D:\Temp\decomp\halfling/Halfling.IO/TextureDataStream.cs`, `Halfling.ObjectBits/OBNode.cs`, `OBNodeType.cs`; ваниль `D:\steam\steamapps\common\Cosmoteer\Data/ships/base_ship.rules`, `Data/builtin_ships/Starter/Model-L.ship.png`.

## Уже закрыто (не повторял)
Все пункты `specs/019-stage7/7.1-grid/audit.md` (код-ревью reviewer + Goldfish drift-check): sorted ChildMap, самопроверка только default/боковой contiguity, sha256 в тесте, сортировка os.walk, устаревшие ссылки, CrewSourceRoles второго core, отсутствие C#-декодера PNG в xUnit.

## Проверено (факты)
- Декод PNG генератором (`decode_ship` + `parse_node`) дал 2220 parts / 52 doors, bounds -6..152 x -7..10 (158x17); sha256 PNG = `7a3d67e236e61efdf10a08b413100a3c9b0658d82cf821b67a99e4173e24e01b`, png_bytes=15385. Все поля `heavy_grid.meta.json` совпали с фактическим PNG (parts/doors/bounds/wh/sha/png_bytes) — проверено скриптом read-only.
- Формат битового потока генератора совпадает с `TextureDataStream` (R/G/B=1, A=0, 4-байтовая длина big-endian в виртуальных байтах -4..-1, LSB-first, row-major): `TextureDataStream.cs:62-213`, использование в игре `Ship.cs:1746/1784/3007` (1,1,1).
- OBNode varuint/типизация/ChildMap sort совпадают с `OBNode.cs:1235-1415` и `Extensions.ReadVariableLengthUInt32/WriteVariableLength` (`Extensions.cs:18-120`); ChildMap сортировка в игре есть (`OrderBy key`) — не баг.
- Ванильный шаблон Model-L: 40 parts / 26 doors, root содержит CrewSourceRoles (list len 2), Version/ShipRulesID, остальные перечисленные поля Unset/Null — подтверждено декодом.
- `mod.rules` AddMany в `<builtin_ships/builtins.rules>/Ships` c `{ID="globalwar.heavy_grid"; File="ships/heavy_grid/heavy_grid.ship.png"}` присутствует (`mod/mod.rules:33-40`).
- `docs/Tech_Base.md:10` и `docs/plans/roadmap.md:170` ссылки/числа по 7.1/Tech_Grid/2220/sha соответствуют факту.

## Находки

### [minor] scripts/build_heavy_grid_ship.py:524-545 — двойной сдвиг маски занятых/запрещённых клеток core
- Суть: `core_normal/core_prohibited` накапливаются из ВСЕХ `placed` (оба core уже со сдвигом 0 и `CORE_SHIFT_X`, строки 509-532), затем этот объединённый набор ещё раз сдвигается на 0 и `CORE_SHIFT_X` и объединяется в `all_normal/all_prohibited` (533-537). Результат содержит фантомные клетки core на x ~ 286..297 (проверено read-only симуляцией).
- Риск: сейчас безвредно, т.к. filler ограничен x=6..139 (фантом вне диапазона), а финальная проверка валидности идёт отдельно по реальным `placed` (555-622) и в игре прошла (`valid=1`). Но логика завышает занятость: при изменении геометрии/сдвига может ложно отвергнуть валидные клетки прикрепления или скрыть реальную ошибку расчёта.
- Фикс: не сдвигать повторно объединённый набор. Вариант А: `all_normal, all_prohibited = set(core_normal), set(core_prohibited)`. Вариант Б: собирать `core_normal/core_prohibited` только из shift==0 и один раз размножить на (0, CORE_SHIFT_X).
- Проверка: факт из кода/трассировки (read-only python, без записи файлов).

### [minor] scripts/build_heavy_grid_ship.py:160-166,191-199 — null-Link (0xFE) ломает round-trip сериализации
- Суть: `parse_node` превращает байт 0xFE в `Node('null', None)` (160-166). Для Link (4) значение присваивается как `node.value = c` (191-192) — получается `Node(4, Node('null',None))`, а не `Node(4, None)`. `serialize_node` для Link пишет 0xFE только если `node.value is None` (192-194), иначе рекурсирует в `serialize_node(node.value)` (195-196) и падает на неизвестном типе `null` (198-199). В игре 0xFE валиден только как цель Link и означает `null` (`OBNode.cs:1360-1415`, ReadNewNodeFrom возвращает null; ChildList/ChildMap null запрещают).
- Риск: текущий шаблон `Model-L.ship.png` не содержит null-link узлов (проверено: `null nodes count 0`), поэтому текущая генерация не ломается. Но генератор падает на любом шаблоне с null Link.
- Фикс: при парсинге Link интерпретировать дочерний null как `None`: `c,_=parse_node(...); node.value = None if c.typ == 'null' else c`; (опционально) поддержать сериализацию `typ=='null'` как `b'\xfe'`.
- Проверка: факт из кода + проверка шаблона Model-L (read-only).

### [minor] tests/GlobalWar.Tests/HeavyGridBlueprintTests.cs:60-72 — тест не фиксирует точные поля meta/doors/размеры
- Суть: `HeavyGridBlueprintTests.HeavyGrid_PngAndMeta_MatchLayoutAndHash` проверяет PNG-сигнатуру, `id/file`, bounds (`parts>=2000`, `width>120`, `<=1000x1000`) и sha256. Не проверяются `doors==52`, точные `parts==2220`, `width_tiles==158`, `height_tiles==17`, `min_x/max_x/min_y/max_y`, `png_bytes==15385`, `image_size==512`, `embedded_bytes==8117`.
- Риск: при ручной правке/рассинхроне meta.json (неверные doors/размеры/границы/байты) при неизменном sha тест пройдёт, а метаданные будут вводить в заблуждение (док/диагностика опираются на meta).
- Фикс: добавить точные assert по известным значениям (или хотя бы doors + точные bounds/parts/bytes).
- Проверка: факт из кода теста; актуальная meta сейчас корректна (сверено с декодированным PNG).

### [minor] docs/plans/roadmap.md:384 — устаревшая формулировка статуса этапа 7
- Суть: строка 384 утверждает «код этапа 7 не начат», но строка 170 в том же файле фиксирует «Статус 7.1 (закрывает 7.0) на 30.12.2026: закрыт...» и в репозитории есть артефакты 7.1 (`mod/ships/heavy_grid/*`, `scripts/build_heavy_grid_ship.py`, `tests/.../HeavyGridBlueprintTests.cs`, запись в `mod/mod.rules`, `docs/Tech_Grid.md`).
- Риск: противоречивый статус этапа 7 в дорожной карте.
- Фикс: заменить хвост строки 384 на «код 7.1 закрыт, 7.2+ не начат» (или эквивалентно).
- Проверка: факт из `roadmap.md:170` и наличия файлов.

## Не проверено
- Повторный запуск `python scripts/build_heavy_grid_ship.py` не выполнялся (задача read-only, среда/Pillow не проверялись исполнением).
- Загрузка PNG игрой/валидность в Cosmoteer не перепроверялись (есть только зафиксированные логи в `audit.md`).
- Не искались баги вне перечисленной области (Core/Strategy/World/Radar и др.).
- Не проверялось соответствие генератора всем возможным формам PartRules (только формы, встреченные в логике/использованные Model-L+structure); это уже частично отмечено в audit (default/tall/угловая контигуальность).

## Итог
Новых blocker/major не найдено. 4 minor (2 латентных дефекта генератора, 1 пробел теста, 1 устаревшая строка roadmap). Текущий артефакт heavy_grid и meta консистентны фактическому PNG.