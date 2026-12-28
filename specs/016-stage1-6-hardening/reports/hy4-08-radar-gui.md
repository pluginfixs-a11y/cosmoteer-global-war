# 016 hy4-08: радар/СПО GUI (этап 5.5, швы 3/4/5/6)

Read-only анализ исходников (сборку/тесты/игру не запускал). Самопроверка: 1 вложенный `reviewer` (read-only), запускалась; его правки учтены (первоначально завышенная оценка `_observer.LastStepTime` снижена до minor).

## 1. major | `src/CosmoteerGlobalWar/Radar/RadarGui.cs:155,454-624,797-816,1104-1145`
Сценарий: открыть карту галактики/войны (MapDisplayFactor 0→1) или закрыть её при живом радаре. `Install` вешает на панель `WidgetFader.ShowWhenMapHidden(..., controlActiveState: false, controlOpacity: true, new Vector2(0,200))`, а ванильная `Minimap` (Minimap.cs:137) вешает тот же фейдер. `WidgetFader.OnBeforeInput` (WidgetFader.cs:74) задаёт `RenderSettings.ColorScale.A = pow(1-MapDisplayFactor,10)`, `RenderTreeRoot.cs:414` → `DelegatedRenderNode.cs:45` передаёт этот `colorScale` в `WidgetDelegatedRenderer`, но `DrawPanel(GraphicsManager, ..., Color colorScale, ...)` и `DrawOverlay(...)` **нигде его не используют** (все цвета константы). Плюс `DrawMinimapRwr` вызывает `DrawRwrAround(..., fade: 1f)` (RadarGui.cs:1144), не умножая на `minimap.RenderSettings.ColorScale.A`.
Риск: нарушено принятое в 007c «панель синхронна с миникартой, синхронный уход при карте» (Owner_Feedback 11:11, Tech_Radar.md:62-64, roadmap 150): миникарта Nearly прозрачна уже при MapDisplayFactor≈0.3, а панель радара остаётся полностью непрозрачной (0.78/0.95) и резко исчезает только при `ColorScale.A == 0` (`ShouldShowRadar:196`); дуги СПО на миникарте горят полной альфой 0.45 поверх уходящей миникарты.
Набросок фикса: ввести `Scale(Color, float a)` и домножить все raw-цвета и цвета текста в `DrawPanel` на `colorScale.A`; в `DrawOverlay` перед `DrawMinimapRwr` передавать `fade = minimap.RenderSettings.ColorScale.A` (в `DrawRwrAround` уже есть множитель fade). Риск фикса: средний/низкий — нужно не забыть ни один примитив/текст и не домножить дважды (graphics-manager сам не умножает delegated-вывод); регрессий при `colorScale.A == 1` нет.
Проверено: `RadarGui.cs:155,172-213,454-624,797-816,1104-1145,1150-1180`; `D:\Temp\decomp\cosmoteer\Cosmoteer.Game.Gui\WidgetFader.cs:65-80,102-114`, `Minimap.cs:137,188-230`; `D:\Temp\decomp\halfling\Halfling.Graphics.RenderTrees\RenderTreeRoot.cs:414`, `DelegatedRenderNode.cs:43-46`, `WidgetDelegatedRenderer.cs:142-149`.

## 2. minor | `src/GlobalWar.Core/Radar/RadarView.cs:55-72`
Сценарий: откат `LogicalTime` ниже `contact.SnapshotTime` (перезагрузка/откат времени в одной сессии) при видимом `Tracked`-контакте. `t = Math.Max(time, SnapshotTime)` даёт `t == SnapshotTime`, `u = 0`, и функция возвращает `PrevSnapshotWorld*` + `PrevSnapshotVelocity*oldAge` (точку предыдущего снимка), а не последний подтверждённый снимок.
Риск: маркер, подписи дистанции и карточка на кадре отката прыгают назад на один снимок (до 6 с * скорость цели), хотя `RadarSystem` при `timeRewind` не обновляет снимки.
Набросок фикса: если `time < contact.SnapshotTime`, брать `u = 1` и `newAge = 0` (замороженная точка текущего снимка), не откатываясь к `Prev*`. Риск фикса низкий, затрагивает только откат; нужен Core-тест `ContactWorldPosition_TimeRewind_KeepsLastSnapshot`.
Проверено: `RadarView.cs:48-73`, `RadarSystem.cs:336-339,549-560`, `RadarGui.cs:548-558,970,1291`.

## 3. minor | `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:206-289,312-326`
Сценарий: откат `Sim.LogicalTime` или новая игра в том же экземпляре `RadarRuntime` (без пересоздания менеджера). Rewind-ветка `Update` сбрасывает `_accumulator/_farLastTime/_recordPositions/_scanCache`, но не `_observer.LastStepTime`, `SweepDegrees`, `PreviousSweepDegrees`; `OnGameStarting` их тоже не трогает. `RadarSystem.Step` (`:276,332-339`) на первом после отката шаге видит `timeRewind`, обнуляет `dt` → один лишний шаг 0.1 с без создания контактов/прогресса RWR/лока и без обновления снимков.
Риск: не «глухота на часы» (`RadarSystem.cs:562` всё равно перезаписывает `LastStepTime = ctx.Time` в конце шага), а однократная потеря шага и кратковременная рассинхронизация фазы развёртки после отката; на принятое поведение влияет слабо.
Набросок фикса: в rewind-ветке `Update` и в `OnGameStarting` сбрасывать `_observer.LastStepTime = double.NaN; _observer.SweepDegrees = 0f; _observer.PreviousSweepDegrees = 0f;`. Риск фикса минимальный (один корректный пересчёт prevSweep на первом шаге).
Проверено: `RadarRuntime.cs:259-285,312-326`; `RadarSystem.cs:276,331-339,562,323`.

## 4. quickwin | `src/CosmoteerGlobalWar/Radar/RadarGui.cs:172-229,813`
Сценарий: переход карты, когда `0 < minimap.RenderSettings.ColorScale.A <= 0.01` (почти невидимая миникарта). `ShouldShowRadar` проверяет `> 0f`, а `DrawOverlay:813` — `> 0.01f`; при этом `UpdateVisibility` держит `Overlay.SelfActive = true` и hotspot'ы кликов/хоткеев остаются активными на невидимом HUD.
Риск: клик по почти исчезнувшей панели/оверлею может переключить режим/пассив/выбор вместо карты.
Набросок фикса: единый порог `> 0.01f` в `ShouldShowRadar` / `UpdateVisibility` и `DrawOverlay`. Риск минимальный; вместе с п.1 даёт синхронное исчезновение.
Проверено: `RadarGui.cs:172-229,456,799,813,249`.

## Вне объёма (проверено, дефектами 1-6 не считал)
Свои станции как контакты (`RadarRuntime.cs:554-561`), влияние лока на оружие/ИИ, ложные контакты `FalseContactChance`, звуки, кооп-радар (`RadarRuntime.cs:299-309` MP отключён), полный перф-рефакторинг GUI — отложено 007a-007e/013/015 (этап 7/13); `Reacted` при клике по панели и кэш 1 Гц при живой смене `Cfg` уже зафиксированы в `hy4-15-quickwins-gui.md` и `hy4-13-seams-456.md`, `_lastVisibilityUpdateSeconds` — в `hy4-04-stage4-world-map.md`, NaN `Snapshot` — в `iceman-07-radar-core.md` (дубли не привожу).
