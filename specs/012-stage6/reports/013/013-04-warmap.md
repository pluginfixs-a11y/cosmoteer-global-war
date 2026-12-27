# 013-04: iceman — карта войны (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only.

**Проверено:** `WarMapGui.cs` (2799 строк), `WarMapPatches.cs`, Core: `MapSelectionInfo.cs`, `MapDescription.cs`, `MapHitTest.cs`, `MapCamera.cs`, `MapLabelLayout.cs`, `MapOrder.cs`, `HexSectors.cs`, `WorldRadarSources.cs`; `mod/strings/{ru,en}.rules` (WarMap); тесты `MapSelectionInfo/HitTest/LabelLayout/Order/View/HexSectorsTests.cs`.

## Находки (по важности)

- [major] `Gui/WarMapGui.cs:443-457,969-975,1177-1188` — инспектор/заголовок выбора не обновляются при изменении стратегии (контроль A/B, владелец сектора, владелец/уничтожение станции). На `LastEventId` ставится только `_inspectorDirty`, `RebuildInspector` рисует старый `_selectionInfo`; `ApplySelection` пропускает обновление при том же `MapHit`. Карта перекрашивается, а панель показывает старые проценты/владельца. Фикс: при смене `eventId`/`strategyHash` делать `BuildInfoForHit`+`BuildTitle` для текущего `_selected`.
- [major] `Gui/WarMapGui.cs:1395-1407,1463-1684,401-429` — `StrategyMapHash` считается каждый кадр рендера и входит в ключ кэша; любое изменение `ControlA/ControlB` инвалидирует кэш => полный `RebuildCache` (Dispose/Create `GraphicsArray`, звёзды/сектора/тела/точки/подписи). Плюс `VisibilityHash` считается каждый кадр ввода. Риск: просадки/GC при активной войне. Фикс: кэшировать strategy-hash по `Tick/LastEventId`/dirty-флагу; отделить статическую геометрию от динамической раскраски.
- [major] `Gui/WarMapGui.cs:551,1397-1407,1465` — pan/zoom/resize меняют ключ кэша (center/zoom/viewport), поэтому при перетаскивании идёт полный rebuild каждый кадр (в т.ч. генерация звёзд и все батчи). Риск: рывки на большой карте. Фикс: не запекать камеру в screen-геометрию или не пересобирать звёздный слой/статику при чистом pan/zoom.
- [minor] `Gui/WarMapGui.cs:1660-1678,2145` + `Core/World/MapSelectionInfo.cs:206-223` — уничтоженная станция отображается как нейтральная, без признака «уничтожена». Фикс: отдельный статус/маркер (серый/перечёркнутый) и строка в инспекторе.
- [minor] `Gui/WarMapGui.cs:1571-1588` — слой «Радар» рисует только живые дружественные статические источники, но не учитывает `extra` корабельные круги покрытия (`RadarScouting.IsCovered/UpdatePlayerVisibility` принимают `extra`). Риск: туман разведан кораблями, а радар-кругов нет.
- [minor] `Gui/WarMapGui.cs:905,971,998,1410-1417` — при visibility-refresh ставится `_cacheValid=false` (избыточно: ключ уже содержит `visibilityHash`).
- [minor] `WarMapPatches.cs:49-83` — при карте, «похороненной» под другим состоянием, клик/ToggleMap глотается (`return false`) без открытия/закрытия; в replay/spectator глотается и ванильная карта, и war map. Фикс: закрывать верхнее состояние или показывать причину.
- [minor] `Gui/WarMapGui.cs:2017-2022,2394-2409` — `IsSectorExploredOrVisible` и `AddDashedCircleOutline` не используются (мёртвый код).

## Данные/стык stage 6

- События новых 9 видов присутствуют в enum и в ru/en.rules, `StrategyEventText.Format` их форматирует — ок. Контроль в live-режиме берётся только A/B. `WarState.News` в UI карты не выводится, только `StrategyState.Events`.

## Дешёвые улучшения

1. Фикс stale-инспектора + пересчёт по `strategyHash` (~15-25 строк).
2. Кэш `strategyHash` по `LastEventId/Tick` (~20-40 строк).
3. Разделить static/dynamic слои: геометрию/звёзды не пересобирать на pan/zoom (~60-100 строк).
4. Пометка уничтоженной станции/фильтр в инспекторе (~40-80 строк).
5. Показывать корабельные radar-coverage круги тем же источником, что и fog (~20-40 строк).

Не проверено: реальный FPS/аллокации под профайлером, MT-доступ к `Game/Sim/Strategy`, поведение `UIAltClick` как ПКМ в текущем биндинге Cosmoteer.
