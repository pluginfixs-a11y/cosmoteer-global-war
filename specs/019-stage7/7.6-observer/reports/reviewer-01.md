# Ревью 7.6 (diff на `b696ce8`)

## Находки
- minor | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1810` | `_dematFailureCounts` накопительный, а не «подряд»: сбрасывается только при успешном демате (`:2276`,`:2306`) и не при откате времени (`:281`); 2 старых сбоя + 1 в breaking сразу вызывают fail-closed без 3 попыток, теряя `StateBytes`/груз. Фикс: обнулять счётчик при входе в `PendingBreaks`/rewind и при неудаче, считать только подряд.
- minor | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1852` | `FailClosedBreakingRecord` после `CaptureSummary` не клампит `record.Position` в 0.9R (в отличие от `CommitDematerializeJob:2292`); живой корабль за `0.9R` у стены даёт `InvalidDataException` при сохранении. Фикс: `record.Position = StrategyInitializer.ClampToDisk(record.Position, maxR)`.
- minor | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:515` | `FlushJobs` вызывает `AdvanceMatJob` без `anchors`, поэтому отмена по out-of-zone не действует на сохранении/Bind: in-flight станция может до-спавниться после ухода камеры. Фикс: передавать `_anchors` (или хранить якоря в `StationLodRuntime`).
- nit | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2252` | `RecordDematerializeFailure(..., job.Now)` берёт время старта job; при долгом кодировании backoff 5 с уже истёк и 3 попытки fail-closed проходят за 3 кадра. Фикс: передавать текущее `now`.

## Чего нет в тестах
- Runtime-пути с живым `GameRoot`: отмена `MaterializeJob` вне зоны/при исчезнувшей записи, fail-closed после 3 ошибок демата, silent-close трекера с последующим новым pending после кулдауна.
- `StationLod._matJob` cancel при breaking/out-of-zone и `FlushJobs` на сохранении; v5-сейв с непустыми `pendingGrace`/`pendingBreaks` после миграции v4 и roundtrip posреди grace.
- `AutoBattle`: сохранение сводки HP/экипажа/груза при ремате после очистки `StateBytes`; 7.5-регрессия при пустых `PlayerAnchors` в рантайме (в Core покрыто `Stage76Tests`).

## Проверки
- `dotnet test`/`build.ps1` не запускал (пишут bin/obj в рабочее дерево); проверено чтением diff, вызывающих путей, `Stage76Tests`, `SimHarness`, `GlobalWarState`/`StrategyHash` и плана `7.6-observer/plan.md`. Blocker/major не найдено.
