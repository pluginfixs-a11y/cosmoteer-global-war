# Goldfish план 017, раунд 1 - правда о коде

Модель: `opencode-go/hy4-flash`, свежий `reviewer`, read-only. План: `specs/017-radar-feel/plan.md` (черновик 1).

## Находки (6 major, 4 minor)

- major | `plan.md:37` (Ш1/Ш2) | поля `SnapshotVelocity` нет: в `RadarTypes.cs:107-113` только `SnapshotVelocityX/Y`, `PrevSnapshotVelocityX/Y` | обнулять четыре компонента явно.
- major | `plan.md:37` (Ш2) | `est`/`Prev*`: `RadarView.ContactWorldPosition` (`:63-76`) блендит от `Prev* + PrevVel*(t-PrevSnapshotTime)`; без dead-reckoned `prevEst` и сохранения прошлого `PrevSnapshotTime` маркер откатывается/скачет | `prevEst` = prev-путь на `time`, `Prev*/PrevSnapshotTime` оставить от прошлого снимка.
- major | `plan.md:47` (Ш6) | строка «Захват» в карточке: `RadarGui.cs:1397` режет до 5 строк, у классифицированного врага уже 5 | лимит 6 или заменить `Status`.
- major | `plan.md:24,47,57` | дефолт `L` конфликтует: `Inputs.MissionLog = GAME+L` (`D:\Temp\decomp\cosmoteer\Cosmoteer.Input\Inputs.cs:302`), `SIM` потомок `GAME`, контекст не фильтрует `WasPressed` -> каждый захват открывает журнал миссий | свободный ключ/модификатор или гасить `MissionLog`.
- major | `plan.md:44` (Ш6) | `SweepDegreesFor` сам возвращает мировой градус, `observer.SweepDegrees` - уже результат Core на `LastStepTime` -> повторный heading+offset | брать `observer.SweepDegrees` напрямую; `internal`-поля открыть (InternalsVisibleTo только у тестов).
- major | `plan.md:37,47` (Ш2/Ш6) | `Snapshot` приватный static без `observer`; `CustomInput` в `RadarRuntime.EnsureInputs` (`:452-472`), `Validate`/проверки хоткеев в `BoostConfig.cs:206-250`, `ModEntry.cs:101-107`, `GlobalWarSettingsGui.cs:209-215`; `HandleHotkeys` выходит при `_modeInput==null && _passiveInput==null` (`:476`) | перечислить все точки правки, передать lockProgress в `Snapshot`.
- minor | `plan.md:36` (Ш1) | шум пеленга живёт только внутри `Snapshot` (`Noise01`, `noiseScale`, `bearingErr` `:673-680`) | вынести в общий хелпер.
- minor | `plan.md:40` (Ш5) | `TogglePassive`/`CycleMode` меняют только `_modes`/`_passive` ключа, не `BestShipKey` | указать, что пин фиксирует ключ.
- minor | `plan.md:40` (Ш5) | remap выбора 007d через `Migrations` (`:923-940`) теряется | сохранить порядок remap -> `IsClickable`.
- minor | `plan.md:42-45` (Ш6) | `TryGetContactPos` даёт синтетическую точку на `BestRangeMeters`; `ContactDraw` хранит только `Pos` | переделать оба для пеленжной дуги и исключения из hit-test.

## Итог

Все major и minor внесены в план (раунд 2).
