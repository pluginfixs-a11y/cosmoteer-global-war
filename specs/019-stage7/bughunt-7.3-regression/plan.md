# План: регрессионный багхант 7.3 + критичные участки, закрытие находок 7.4 (30.12.2026)

База: `365d4bb` (7.4 + багфикс 7.1-7.3). Отчёты: `specs/019-stage7/bughunt-7.3-regression/reports/` (`iceman-01..04`), сводка - `reports/INDEX.md`. Прошлые аудиты (закрытое/отложенное не дублировать): `specs/019-stage7/7.4-stations/audit.md`, `specs/019-stage7/bughunt-7.1-7.3/audit.md`.

## Требования заказчика (дословно)

> Отправь малый багхант на этап 7.3 и пару хантеров на критичные участки мода. Сам же полностью сделай 7.4 этап. Находки багхантеров проверяй и чини если это правда.

## Контекст

7.4 уже реализован в `365d4bb` (552/552 тестов, 50 ч `stateHash=e912d90cd260c1f3`, смоук build7, профиль обновлён). Этот план закрывает только подтверждённые исходником находки повторного малого багханта; новые фичи, 7.5, 7.7, этап 8/13 и ранее отложенное - вне объёма.

## Разбор находок (сверено с исходником)

| ID | отчёт | severity | путь | решение |
|---|---|---|---|---|
| R01 | iceman-02 | major | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:251-270` | гибель живого корабля: mark-destroy в try/catch после unbind/strip; при исключении запись остаётся живой -> возможен дубль станции. Ввести fail-closed helper: при ошибке `MarkStationDestroyedByShip` (или `world==null`) ставить `Health=0`, `DestroyedAtTick=max(1,tick)`, лог `LogOnce`; успешный путь не менять. |
| R02 | iceman-02 | major | `StationLod.cs:290-295` | нулевой HP живого корабля: mark-destroy без catch после unbind -> зомби-запись. Тот же helper до/после unbind. |
| R03 | iceman-02 | minor | `StationLod.cs:236-241` | внешний `Health<=0 && DestroyedAtTick==0`: despawn без пометки гибели -> зомби. Вызывать helper перед unbind; при `DestroyedAtTick>0` только despawn. |
| R04 | iceman-02 | minor | `StationLod.cs:139-150` | adopt junk: ошибка mark проглатывается, тег снимается -> тот же дубль. Использовать helper. |
| R05 | iceman-02 | minor | `StationLod.cs:278-289` (+ `AdoptExisting`) | NaN `record.Health` не лечится: сравнения с NaN ложны, запись остаётся NaN. Нормализовать non-finite `record.Health` в `1f` и сразу выставить `binding.LastHealth = record.Health`, чтобы не сработала ветка «record wins» и живой корабль не лечился до полного HP; затем ship-wins подтянет реальное HP. В adopt - до проверки `valid`. |
| R06 | iceman-03 | minor | `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:42,189-197,480-520` | `Reset()` не осушает `_invalidations` -> stale `Ship` refs до следующего drain. Осушить очередь в `Reset()` (dequeue all). |
| R07 | iceman-03 | quickwin | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2638-2642` | `CollectBytesRecords` аллоцирует `new HashSet<long>()` каждый prune-pass. Отдельный переиспользуемый scratch `_collectPendingKeysScratch` (clear внутри `BuildPendingKeySet`). |
| R08 | iceman-04 | minor | `src/CosmoteerGlobalWar/CombatPatches.cs:274-276` | ThreadStatic `_rayLocalStart/_rayLocalEnd` не сбрасываются в `finally`. Сбрасывать в `default` вместе с `_rayShip`. |
| R09 | iceman-04 | nit | `src/CosmoteerGlobalWar/BoostManager.cs:850-856` | Двойной human-лог отмены заряда уроном: явный лог + `SyncPhase`/`OnTransition`. Убрать явный лог, оставить переход `SyncPhase`; потеря `part=` в диагностике - принятый риск (ship id и переход остаются). |
| R10 | iceman-04 | hypothesis | `CombatPatches.cs:139-146` | Ранний выход до crew-kill при `RaycastsPerDiameterPerSecond<=0`/`EffectsRadiusFactor==null`. Не дефект: ванилла `PlanetDoodad.cs:621-629` возвращается там же до crew-kill (проверено декомпилом). Отклонить, зафиксировать в audit. |
| R11 | iceman-01 | minor | `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:816` | `AdoptExisting` без null/disposed-guard на `ship.Rules`/`WorldCenter`: битый корабль валит adopt, `_initialized=false` и retry каждый тик. Guard `ship==null || ship.IsDisposed || ship.Rules==null || ship.Tags==null`; обернуть обработку одного корабля в try/catch (skip). |
| R12 | iceman-01 | minor | `src/CosmoteerGlobalWar/World/WorldSpawner.cs:182` | MP fallback проверяет только наш тег, без version tag и `IsAsteroid` -> редкий лишний re-LOD при загрузке в SP. Проверять `Rules != null && Rules.IsAsteroid`, `Tags.Contains(versionTag)` и `ourTag` (как SP `SpawnRock`). |
| R13 | iceman-01 | nit | `src/GlobalWar.Core/Strategy/StrategyInitializer.cs:276` | Комментарий «Pirates spawn inside their field» неверен для малых полей 100k (`maxDist` > радиуса). Исправить комментарий на «near their field (inside on large radii; small 100k fields are smaller than minDist)». |

Ранее отложенное (не трогать): destroyed rocks в сейве (v5/7.5/8), MP LOD/старые unversioned камни (13), перф-рефакторы 7.7 (static-кэш карты, InNebula, GUI-батчи радара, TickContacts/RebuildCache/AdoptExisting-индекс, SettingsGui JSON, BoostGui params, RunPass scratch, Thruster.Force/ClampCoverage), `HasStationTag` ToString alloc, adopt сверх бюджета, `Ship.Load` на пуле потоков.

## Шаги (чеклист)

- [x] 1. `StationLod.cs` (мод): helper `MarkStationDestroyedSafe(strategy, world, record, id, context)`; применить в R01-R04; нормализация non-finite HP в `SyncLive` (с `binding.LastHealth = record.Health`) и `AdoptExisting` (R05). Проверка: `dotnet build`/`build.ps1`, чтение диффа, смоук `.test-run` (adopt/materialize/demat, 0 ошибок). Пути исключений R01/R02/R04 и NaN R05 в смоуке не воспроизводятся без dev-хука - отметить в audit как «не проверено в рантайме, проверено кодом/reviewer»; успешный путь `MarkStationDestroyedByShip` и события не меняются. Риск: меняется только путь ошибки/NaN. Откат: revert коммита.
- [x] 2. `RadarRuntime.cs`: `Reset()` осушает `_invalidations` (R06). `StrategyRuntime.cs`: поле `_collectPendingKeysScratch` и использование в `CollectBytesRecords` (R07). Проверка: `build.ps1` (552/552), чтение диффа. Риск: низкий, очередь и scratch не разделяются между потоками/вызовами.
- [x] 3. `CombatPatches.cs`: сброс `_rayLocalStart/_rayLocalEnd` в `finally` (R08). `BoostManager.cs`: убрать явный дублирующий лог в `OnPartDamaged`, оставить `SyncPhase` (R09). Проверка: `build.ps1`, смоук (нет `TELEMETRY`/AI-логов, ошибок 0). Риск: низкий.
- [x] 4. `AsteroidFieldLod.cs`: guard и per-ship try/catch в `AdoptExisting` (R11). `WorldSpawner.cs`: проверка version tag + `IsAsteroid` + `Rules != null` в MP fallback (R12). `StrategyInitializer.cs`: комментарий (R13). Проверка: `build.ps1`, смоук (giant adopt/spawn), `SimHarness` 50 ч. Риск: низкий, поведение успешного спавна/adopt не меняется.
- [ ] 5. Верификация: `pwsh -File scripts\build.ps1` (0 ошибок, ожидается 552/552); `SimHarness --hours 50 --seed 123456789 --radius 425000 --determinism` (ожидается `stateHash=e912d90cd260c1f3`, `DETERMINISM ok`, `invariants=0`); смоук `.test-run` (`PATCHES applied=30 failed=0`, `station blueprints ok=16 missing=0 ai=1/1`, `station adopt`, 0 ошибок/исключений); `git diff --stat`.
- [ ] 6. Ворота: Goldfish drift-check (1 `reviewer` на `opencode-go/hy4-flash`) по плану и диффу; `reviewer` на `opencode-go/hy4-flash` (1 проход; blocker/major чинить, minor не перегонять); создать `specs/019-stage7/bughunt-7.3-regression/audit.md`, обновить `reports/INDEX.md`, `docs/Tech_*.md`/`AGENTS.md` при смене фактов/хэшей; `install-mod.ps1` (профиль владельца, бэкап settings.rules); коммит/push только изменённых исходников и `specs/019-stage7/bughunt-7.3-regression/` (не коммитить служебный untracked `.opencode/goals/`; без AI-атрибуции).
- [ ] 7. Итог: строка `багхант: ...`, `ревью: ...`, `goldfish-drift: ...`, `git: ...`, `spec-kit: уже есть`, факты сборки/смоука; явно перечислить непроверенное в рантайме (R01/R02/R04 exception path, R05 NaN).

## Критерий готовности

Все R01-R09, R11-R13 закрыты в коде; R10 отклонён с доказательством из декомпила; сборка/тесты 552/552; 50 ч хэш не изменился; смоук без ошибок; drift-check и reviewer без blocker/major; аудит и INDEX обновлены; профиль владельца обновлён; коммит запушен.
