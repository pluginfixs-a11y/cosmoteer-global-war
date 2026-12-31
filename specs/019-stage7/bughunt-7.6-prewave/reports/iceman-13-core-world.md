# Bughunt 7.6 prewave: Core world/geometry (iceman-13-core-world)

База: `b696ce8` (только чтение через `git show b696ce8:*`). Код не менялся.
Проверено (факты из исходника): `WorldGenerator.cs` (1139), `AsteroidFieldLayout.cs` (606), `HexSectors.cs` (413), `WorldMath.cs` (112), `WorldModel.cs` (105), `MapCamera.cs` (169), `MapHitTest.cs` (295), `MapSelectionInfo.cs` (571), `MapDescription.cs` (204), `MapOrder.cs` (182), `MapLabelLayout.cs` (106), `docs/Tech_World.md` (180). Сверено с `specs/019-stage7/bughunt-7.5/audit.md` и `reports/INDEX.md` (дубли не найдены).

## Находки

[major] [src/GlobalWar.Core/World/WorldGenerator.cs:1018] — `Validate` проверяет повтор endpoint'ов туннеля через `if (!tunnelEnds.Add(t.AId) || !tunnelEnds.Add(t.BId)) ...`; из-за short-circuit при уже использованном `AId` второй `Add(t.BId)` не выполняется, поэтому `BId` не помечается использованным. → Сценарий: повреждённый/ручной `WorldModel` с парами (10,20), (10,30), (30,40): ошибка reuse будет для (10,30), но reuse endpoint'а 30 парой (30,40) `Validate` пропустит и вернёт модель без этой ошибки. → Минимальный фикс: `bool aNew = tunnelEnds.Add(t.AId); bool bNew = tunnelEnds.Add(t.BId); if (!aNew || !bNew) errors.Add(...);`. → Риск фикса: низкий, только валидация. → Проверка: код; гипотеза о реальном проявлении только на битых данных (генератор такие пары не создаёт).

[minor] [src/GlobalWar.Core/World/MapDescription.cs:86-96] — для видимого сектора с непустым control выбирается top share (включая нейтральную фракцию `-1`) и текст всегда `DescSectorControlled/DescSectorContested` по `sectorClass`; `HexSectors.Classify` при этом игнорирует отрицательные faction id. → Сценарий: сектор, где все стратегические точки нейтральные (`FactionId=-1`, control `{ -1: 100% }`), классифицируется как Neutral (`HexSectors.cs:178-206`), но описание станет «Controlled by Neutral» (противоречие класс/текст) в инспекторе карты. → Минимальный фикс: если `top.FactionId < 0` (или `sectorClass == SectorClass.Neutral` при отсутствии позитивного контролёра) возвращать нейтральное описание/формулировку без «Controlled». → Риск фикса: низкий, меняется только текст описания. → Проверка: код; UI не запускался (гипотеза визуального проявления).

[quickwin] [src/GlobalWar.Core/World/WorldGenerator.cs:1018] — фикс major выше = 2 строки, убирает тихий пропуск невалидного мира. → Сценарий: тот же, повреждённый сейв/JSON модели. → Минимальный фикс: раздельные `Add` с двумя bool. → Риск фикса: низкий. → Проверка: код.

## Не подтверждено / не баг

- Детеминизм генерации, sun-safe/home spawn/границы, размещение тел/полей/точек/туннелей, hex-покрытие, `WorldToHex/CubeRound/Neighbors`, камера/хит-тест/выбор/подписи, `SimplifyPath`/`TryResolveTarget` — явных багов не найдено при чтении b696ce8.
- Рассогласование Validate vs генератора по sun-safe для старых сейвов выглядит намеренным (в коде/Tech_World есть пометка о legacy v4).

## Проверка
- Команды: `git show --name-only b696ce8 -- ...`, `git show b696ce8:<path>` для всех 11 файлов + `docs/Tech_World.md`, чтение audit/INDEX.
- Тесты/сборка/запуск не выполнялись (read-only аудит). Внешний проверяющий: см. ниже.

## Внешняя проверка
- reviewer (subagent ses_d36442a5effeVw7czcpdfBf816, model opencode-go/iceman-contributor-free): CONFIRMED #1 (short-circuit на b696ce8:1018, BId не добавляется) и CONFIRMED #2 (neutral-only -> class Neutral, текст Controlled; tie-break тоже в пользу -1). Расхождений нет.
