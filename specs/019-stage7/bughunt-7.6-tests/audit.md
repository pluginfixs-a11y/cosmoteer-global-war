# Багхант 7.6 (тесты и стыки): аудит

Дата: 31.12.2026. База: `5fa9a8f`. Отчёты: `reports/iceman-01..12-*.md`, сводка 62 находок — `reports/INDEX.md`. Агенты `opencode-go/iceman-contributor-free`, у каждого вложенный `reviewer` на той же модели (результаты в конце отчётов). Главная сессия сверила каждую находку с исходником перед правкой.

## Сделано (47 fixed)

- **Тесты стратегии (01, 02, 03, 05, 06):** `StrategyTests` — rename `CanonicalRoundTrip_WithStateBytes_AndPlannerDemat_KeepsState`, assert территории в `ResolveRealBattle`, no-anchor ветка `Tick_NearPlayer`, удалён `Assert.NotNull(a)`, удалён дубль `CanApply`, `StrategyEventText_FormatsLegacyAndStage6Kinds` + кейсы stage-6, удалён дубль planner, `Plan_PendingPair_NeverDeniedByBudget_NonPendingStaysWithin` (новый контракт 7.7); `Stage76Tests` — roundtrip `PendingGrace` и `PendingBreaks`, control-case `silentClosePairs`, убраны no-op pinned строки, новый `SchemaV5_MigratesV4_KeepsExistingPendingMeta`; `Bugfix76PrewaveTests` — `Assert.DoesNotContain("F1:F2", PendingPairs)`, anchor в зоне, пустые `PendingGrace/PendingBreaks`, `ValidateState` negative `LastEventId`; `GlobalWarStateTests` — rename `Production_Migrations_CurrentSchemaHasAllSteps` + цикл шагов, литерал `123L`; `Iteration015Tests` — изоляция `PendingGrace/PendingBreaks`; `StationLodTests` — точные ID 101..115/118; `WorldGeneratorTests` — fieldless `Validate` + rename StaticHash; `AsteroidFieldLayoutTests`/`GiantAsteroidRulesTests` — доп. поля, удалены тавтологии/дубль, rename giant; `BoostMathTests` — `Assert.True`, удалены дубли CanStart, новые тесты `BoostAiPolicy_Guards_PlayerShipAndManualBoost_AreRespected`; `WarTests` — split tie-break/lower-share; `TerritoryTests` — убраны NotNull; `MapSelectionInfoTests`/`MapHitTestTests` — дубль удалён/переименован.
- **Радар/карта (04):** `RadarTests` — наблюдатель в тумане (двусторонний кейп), точный `DetectionRange`, отдельный `SweepDegreesAt`; удалён дубль MapSelectionInfo.
- **Core 7.6 (07, 09, 10, 12):** `StrategySim.TickContacts` prune station-pair учитывает живую станцию без `IsMaterialized` (07-1); breaking-пары удерживаются в `nearPairs` из `PendingBreaks` независимо от hostility/order/cooldown; в материализованной ветке `TickStationSieges` guard `!PairInZone` против захвата в grace (10-2); `StrategyRuntimeRules.NextDematFailureCount`/`ShouldFailClosedBreakingDemat` + тест `Stage77Tests.DematFailureStreak_*` (12-2).
- **Runtime/StationLod 7.6 (08, 10, 12):** `StrategyRuntime.RecordDematerializeFailure` считает серию подряд независимо от backoff, сброс вне breaking; mixed demat и обычный catch обнуляют `_dematJob`; rewind откатывает `_matJob`, обнуляет `_dematJob`, чистит `_commandTargets`; отмена in-flight mat-job по `IsUnitInPendingBreak`; `StationLod.RecordStationDematFailure` — fail-closed breaking-станции после 3 ошибок (`STRAT station demat fail-closed`), очистка счётчиков; `BoostAiPolicy.CanStartForAiShip`/`ShouldCancelAiOnCombat` в `BoostManager` (12-1).
- **Доки/скрипты (11, 05):** `Tech_Sim.md` заголовок -> v5/§19; `Tech_Mode.md` §11-13 -> v5, 30 патчей (история помечена); `build.ps1` warning при `-SkipTests`; `SimHarness --observer-zones` считает `pendingBreaksEnd`, проверяет в отчёте/провале/детерминизме.

## Отложено (12; причины)

- 03-4 nit ручной camelCase токена playMode — тест и так проверяет enum, косметика.
- 04-3/04-4/04-5 nit RadarTests — поведение покрыто основными тестами, чистая косметика.
- 06-5 порядок ключей ru/en — намеренная конвенция (ловит случайную перестановку); ключи/плейсхолдеры проверяются по множеству отдельно.
- 06-6 нит required-keys тест — слабый по форме, но ловит ключ, отсутствующий в обоих файлах; заменить на data-driven — отдельная чистка StringParityTests.
- 09-1/09-2 breaking-пара при капитуляции/non-hostile станции — `BrokenPendingScratch` safety-net закрывает пару и без этого; менять поведение Core без сценария в игре рискованно.
- 10-3 пустые anchors: `PairInZone=true` (правило выключено), планеры дематериализуют/не материализуют — зафиксировать контракт в `Tech_Sim.md` (сделано в 7.7).
- 11-5 DevShow money нормализуется для любой версии — намеренная совместимость со старыми DevShow-сейвами, не баг.
- 12-3 `CombatPatches` Harmony-ветки без xUnit-стенда — чистые правила уже в `CombatRulesTests`, patch-ветки проверяются смоуком в игре; отдельный стенд требует игрового рантайма.
- 12-4 `StationLod` bump `LiveRevision` — mod-runtime без xUnit-стенда, проверяется смоуком/ревью.

## Ложные / снятые (3)

- 07-false: v5 mid-break save/load — runtime адоптирует `IsPinned`/`IsMaterialized` до тика, гипотеза не подтверждена.
- 11-retracted: `CloneForSave` null `PendingGrace` — копируется корректно, симметрично `PendingBreaks`.
- 12-8: `Stage76Tests:612` уже assert'ит grace roundtrip.

## Ворота

- `build.ps1` после фиксов тестов и 7.6/7.7-правок (включая багфикс 7.7-prep и раунд 2 финального ревью): 632/632 тестов, смоуки `--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`, `--observer-zones --hours 0.1 --determinism` зелёные (детали 7.7 — в `specs/019-stage7/7.7-g2/audit.md`).
