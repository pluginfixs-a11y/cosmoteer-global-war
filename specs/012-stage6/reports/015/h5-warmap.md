# H5 WarMapGui / MapSelectionInfo, итерация 015 (read-only)

Дифф: `git diff HEAD 1a3651c` (рабочая копия), файлы:
`src/CosmoteerGlobalWar/Gui/WarMapGui.cs`, `src/GlobalWar.Core/World/MapSelectionInfo.cs`.
Проверено по исходникам; сборка/игра не запускались.

## Находки

1. **major** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1703-1706` (финал `:1860`).
   Риск: `RebuildStaticCache` вызывает `DisposeStaticCache()`, который НЕ сбрасывает `_cacheValid`, и сразу пишет `_cacheKey = key`; при исключении до `:1860` `OnRenderMap` (`:1634`) гасит его, но `_cacheValid` остаётся `true` при новом ключе и уже освобождённых `GraphicsArray` → статический слой (фон, звёзды, гексы, граница, туннели, поля, тела, подписи) навсегда пустой до следующей смены ключа. В 014 `RebuildCache` звал `DisposeCache()`, который сбрасывал `_cacheValid=false` до построения.
   Фикс: сбрасывать `_cacheValid=false` в `DisposeStaticCache()` (или в начале `RebuildStaticCache`) и ставить `true` только в конце после успеха.

2. **major** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1868-1872` (вызов `:1598-1603`).
   Риск: `RebuildDynamicCache` вызывает `DisposeDynamicCache()`, затем до построения выставляет `_dynamicCacheKey = key` и `_dynamicCacheValid = true`. Если `WorldRadarSources.Build`/`AddSector`/`AddBatch` бросает при смене только `strategyHash` (`geometryChanged == false`, `_dynamicGeometryValid == true`), следующий кадр видит валидный кэш с совпадающим ключом и никогда не повторяет сборку → контроль секторов, кольца радаров и маркеры станций навсегда пропадают до смены геометрии/стратегии.
   Фикс: присваивать `_dynamicCacheKey` и `_dynamicCacheValid = true` только в конце `RebuildDynamicCache` (при исключении оставить `false`), либо оборачивать сборку в `try/catch` со сбросом валидности.

3. **minor** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:606-620`.
   Риск: `_inspectorUrgent = false` и `_lastInspectorRebuildLogical = logicalNow` выставляются ДО `RebuildInspector()` в `try`; при исключении на паузе (`LogicalSeconds()` заморожен) срочный флаг потерян, `_inspectorDirty` остаётся, но `RefreshDue` не срабатывает до распаузы или нового выбора.
   Фикс: сбрасывать `_inspectorUrgent` и обновлять `_lastInspectorRebuildLogical` только после успешного `RebuildInspector()` внутри `try`.

4. **minor** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1640-1651`, `:457-466`, `:123-126`, `:96`.
   Риск: `DisposeCache()` (закрытие карты) не инвалидирует `_visibilityHashValid` / `_visibilityHashLogical`, `_lastSeenVisibilityHash` и `_lastInspectorRebuildLogical`. После загрузки другой игры с логическим временем >= предыдущего (особенно на паузе в той же точке) `EnsureVisibilityHash` возвращает хеш видимости прошлого мира, `RefreshDue` не срабатывает, и изменения тумана не вызывают перестроение кэшей неограниченно долго. В 014 `VisibilityHash` считался каждый кадр.
   Фикс: в `DisposeCache()` (или `Pushed()`) сбрасывать `_visibilityHashValid = false; _visibilityHashLogical = double.NaN; _lastSeenVisibilityHash = 0; _lastInspectorRebuildLogical = double.NaN;`.

5. **minor** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1620-1625`.
   Риск: `_dynamicRadarBatches` рисуется после `_worldBatches` (поля/пыль астероидов), тогда как в 014 кольца радаров добавлялись в `worldQuads` до полей; кольца теперь перекрывают пыль полей.
   Фикс: при необходимости перенести `DrawBatches(gfx, _dynamicRadarBatches)` перед `_worldBatches` (до полей, но после секторов).

6. **nit (перф)** `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1949-1973`, `:1971`.
   Инкрементальный `SectorVisual` экономит только генерацию `List<Quad>` на CPU: при любой смене стратегии все видимые секторы всё равно копируются в один новый `GraphicsArray<Quad>` через `AddBatch`, то есть полная загрузка GPU-буфера сохраняется. Для «только изменившиеся hex» нужно хранить по-секторные `GraphicsArray`/батчи или обновлять/range-записывать изменённые участки.

## Проверено без находок
- `MapSelectionInfo.cs:216-236` (`StrategyControl`): owner 2..5 (`FactionModel.Pirates=2`..`Mercenaries=5`) + `IsKnown` → `{owner: 1f}`, согласовано с `ClassifyStrategySector`, `MapDescriptions.ForSector`, `AddSector` (`WarMapGui.cs:2280-2304`) и тестами `MapSelectionInfoTests.cs:373-409`.
- `SectorVisual` (`:3108-3141`) покрывает все входные поля `AddSector` (`PlayerVisibility`, `OwnerFactionId`, `ControlA`, `ControlB`); `geometryKey` включает камеру, rect, радиус/сид, `_visibilityHash`, `_layers`; `_sectorQuads`/`_sectorVisuals` пересоздаются при смене числа секторов и в `DisposeCache`.
- `StrategyMapHashCached` (`:425-451`) инкрементирует `_strategyInstanceRevision` при смене объекта или уходе в `null`, поэтому подмена стратегии с коллизией хеша не оставляет динамический слой устаревшим; `WorldRadarSources.Build` зависит только от `World` + `StrategyState`, покрытых `StrategyMapHash`/`visibilityHash`.
- `RefreshDue` корректно ловит откат логического времени (`logicalNow < lastLogical`) при штатном тике видимости `GlobalWarModeManager.UpdateWorldVisibility` (1.0 с логического времени против порога 0.25 с).
