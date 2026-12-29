# Iceman 04 - world / hex / LOD / spawner (final bughunt)

Scope: `src/GlobalWar.Core/World/*`, `src/CosmoteerGlobalWar/World/*`, seams in `GlobalWarModeManager.cs` / `GlobalWarState.cs` / `GlobalWarStateCodec`. Read: WorldMath.cs, WorldModel.cs, HexSectors.cs, WorldGenerator.cs (all), AsteroidFieldLayout.cs (all), AsteroidFieldLod.cs (all), WorldSpawner.cs (all), WorldPatches.cs, WorldAnchors.cs, WorldPerfProbe.cs, MapCamera/HitTest/Order (NaN/guard scan), GlobalWarModeManager.cs (spawn/load/update/visibility), GlobalWarState.cs (radius/presets/migration/codec). Compared with `docs/Tech_World.md`, `docs/Tech_Base.md`, `specs/016-stage1-6-hardening/audit.md` (T16/T18/T19/T22 context), `specs/012-stage6/audit.md` (world refs only). Not re-reported: deferred T02/T04/T26/T35/T36/T55/T56/T66/T70/T75/T81, этап 7+.

## Findings

[major] [src/CosmoteerGlobalWar/World/WorldAnchors.cs:28-41] — `WorldCenter` читается вне try/catch, который проверяет alive/disposed. → `ship.ExistsInSim` может вернуть true, а чтение `WorldCenter` бросить (disposed/race/частично удалённый объект); в `GlobalWarModeManager.UpdateWorldVisibility` вызов `WorldAnchors.Collect` не защищён (`GlobalWarModeManager.cs:380-389`, `Update()` 349-359 без catch вокруг visibility), поэтому обновление видимости hex-секторов может упасть на тике/сломать update-цикл режима; LOD ловит это выше (`AsteroidFieldLod.cs:188-195`), но visibility нет. → Минимальный фикс: перенести `Vector2 c = ship.WorldCenter; result.Add(...)` внутрь того же try/catch (или обернуть тело цикла). Тот же паттерн в перегрузке `WorldAnchors.cs:55-68`. → Риск низкий: пропуск одного битого ship. → Проверка: код; гипотеза о конкретном исключении движка (нужен runtime forced-dispose).

[minor] [src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:441-476] — после успешного `SpawnAt` и проверки тега камень позиционируется/регистрируется без защиты от исключения. → если `RefreshShipPosition`/сеттор бросит после спавна, исключение уйдёт в `Update` (`AsteroidFieldLod.cs:188-195`, логируется один раз), корабль останется в симе с нашим тегом, но не попадёт в `_active` и не увеличит `_activeSlots`; до перезагрузки/adopt это осиротевший LOD-камень (не деспавнится по радиусу, не учитывается в бюджете слотов). → Минимальный фикс: обернуть post-spawn (set WorldCenter + RefreshShipPosition + регистрация) в try/catch; при ошибке удалить заспавненный ship и вернуть false. → Риск низкий. → Проверка: код; гипотеза (нужен искусственный throw).

[minor] [src/CosmoteerGlobalWar/World/WorldPatches.cs:38-59] — pathfinder self-check жёсткий, а допустимый радиус мира шире pathfinder-safe диапазона. → `ValidateRadius` принимает 100k..100M (`WorldGenerator.cs:65-74`, `GlobalWarStateRules.ValidateRadius` `GlobalWarState.cs:119-127`), но self-check гонит путь `-0.8R..+0.8R` с фиксированным `MaxPathfindIterations=4000` (`WorldPatches.cs:15-58`); при треугольнике 2000м путь ~1.6R/2000 узлов, т.е. ~3200 узлов для 4M (ок) и ~4800 для 6M (провал). Сценарий: мод/сохранение с легальным по валидации радиусом >~5M создаётся/мигрирует, но падает на старте/загрузке `World pathfinder self-check failed`. GUI-пресеты 300/425/600k и старые 500k..4M безопасны. → Минимальный фикс: сузить max radius до pathfinder-safe или делать selfcheck пропорциональным/предупреждением для очень больших радиусов. → Риск: может отрезать гипотетические большие миры; менять только с владельцем. → Проверка: код + арифметика (гипотеза порога, без runtime-пруфа).

[quickwin] [src/CosmoteerGlobalWar/World/WorldAnchors.cs:28-41] — одинаковый try/catch для alive-check и чтения позиции. → Убирает major выше (2 строки на перегрузку, тот же паттерн в `55-68`). → Риск низкий. → Проверка: код.

## Проверено, явных багов не найдено

- Детерминизм генерации: `SplitMix64` + отдельный field RNG stream (`WorldGenerator.cs:111-115,398-447`), rock seed `AsteroidLodRules.RockSeed` (`AsteroidFieldLayout.cs:453-461`), сортировка canonical (`WorldGenerator.cs:592-605`).
- Границы/NaN: `ValidateRadius` 100k..100M, `FitsInside` отбрасывает NaN/Inf (`WorldGenerator.cs:65-74,576-585`), sector hex radius/visibility NaN guards (`HexSectors.cs:52-60,67-75,364-369`), tunnel finite checks (`WorldGenerator.cs:915-920`).
- Старые радиусы 500k..4M: проходят ValidateRadius/WorldGenerator и миграции; v1->v2 генерирует world по сохранённому radius и ставит `WorldSpawned=false` (`GlobalWarState.cs:821-835,940-990`).
- Спавн: preflight правил, rollback doodads/ships при ошибке, `WorldSpawned` ставится только после успешного `Spawn` (`WorldSpawner.cs:65-214`, `GlobalWarModeManager.cs:160-162`).
- LOD: слот-бюджет/giant weight, дедбенд Observer 1000м только в LOD, reset на смену seed/radius, детерминированный порядок adopt/candidates, retry adopt при ошибке (`AsteroidFieldLod.cs:24-35,110-195,210-235,312-368,479-611`).
- Швы: visibility раз в 1с и по тем же якорям, что LOD/strategy (`GlobalWarModeManager.cs:367-389`, `WorldAnchors.cs:17-84`); legacy load не спавнит физику (`GlobalWarModeManager.cs:300-314`).

## Не проверено / гипотезы

- Runtime-поведение при реальном disposed ship между ExistsInSim и WorldCenter (нужен инструментированный прогон).
- Точный pathfinder-порог по радиусу/форме карты (арифметика подтверждает риск, игра не запускалась).
- Мультиплеерный путь (LOD отключён, fallback 3 rocks/field) на живой MP-сессии.