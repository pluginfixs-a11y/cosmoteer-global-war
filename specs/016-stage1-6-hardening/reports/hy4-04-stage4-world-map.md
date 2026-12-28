# Багхант hy4-04: этапы 4 / 4.5 / 4.5++ (мир, генератор, карта, астероиды, LOD, спавн, видимость)

Область: исходники и тесты этапов 4/4.5/4.5++ + стык с 5/5.5/6. Не проверял сборку, тесты и игру (read-only по заданию).
Самопроверка: запущен 1 read-only `reviewer` с абсолютными путями и выводами; №2-8 подтверждены, расхождение по №1 разрешено исходником (`GameRoot.cs:546-623`) в пользу проверяющего, поэтому №1 понижен до quickwin.

1. **quickwin** `src\CosmoteerGlobalWar\GlobalWarModeManager.cs:354,364,368` (`OnGameStarting` :280-332)
   Сценарий: гипотетический откат `Sim.LogicalTime` на том же экземпляре менеджера (например, переключение симуляции без пересоздания `GameRoot`).
   Риск: `_lastVisibilityUpdateSeconds` не сбрасывается, поэтому `now - last < 1` блокирует обновление тумана до восстановления старого времени; в реальном QuickLoad/новой игре не воспроизводится, т.к. `OnGameStarting` вызывается только из конструкторов `GameRoot` (`D:\Temp\decomp\cosmoteer\Cosmoteer.Game\GameRoot.cs:546-554,560-623`), создающих новый `GlobalWarGameModeManager` с инициализатором `-1000.0`; FTL-переход (`GameRoot.cs:1030`) в GlobalWar не используется. Это защитная зачистка, не актуальный дефект.
   Фикс: сброс `_lastVisibilityUpdateSeconds = -1000.0` в `OnGameStarting` для симметрии с `_asteroidLod`/`_strategy`/`_radar`. Риск фикса: один лишний проход видимости при загрузке, дешёвый.
   Проверено: `grep _lastVisibilityUpdateSeconds`, `GlobalWarModeManager.cs:280-332`, декомпил `GameRoot.cs:546-623,1028-1033`.

2. **major** `src\GlobalWar.Core\World\MapDescription.cs:40-47,94-118`, `src\GlobalWar.Core\World\MapSelectionInfo.cs:329`
   Сценарий: игрок (Коалиция A) выбирает точку/станцию торговцев (3), добывающих компаний (4), наёмников (5) или Коалицию B после капитуляции.
   Риск: `Relation` помечает любой `ownerFactionId >= 0` != игрок как `Other` -> `DescPointEnemy` («Станция (Добывающие компании)»), что противоречит этапу 6 (`FactionModel.BaseHostile` :199-210, `AreEnemiesByPlayerIndex` :236-241: 3/4/5 нейтральны; `WarState.IsHostile` :95-110: A/B не враги после капитуляции) и требованию владельца 26.12 о человеческих выводах из описания; радар/СПО уже используют динамическую вражду.
   Фикс: в `ForPoint` принимать `StrategyState?` и брать `WarState.IsHostile(strategy, world.PlayerFactionId, factionId)` (без стратегии — `FactionModel.BaseHostile`), оставив перегрузку `Relation` для тестов. Риск фикса: низкий, меняется только формулировка для 3..5 и пост-капитуляции; тест `StrategyOverride...` (:362) на пиратов (2) остаётся зелёным.
   Проверено: `MapDescription.cs`, `MapSelectionInfo.cs:193-214,310-332`, `FactionModel.cs`, `WarState.cs`, `MapSelectionInfoTests.cs:166-181,340-370`.

3. **minor** `src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:534-619` (`AdoptExisting`), `src\GlobalWar.Core\World\AsteroidFieldLayout.cs:430,448-452`
   Сценарий: загрузка сейва, где тегированных камней больше 80 слотов (например, MP-fallback `3×34=102` камня в `WorldSpawner.cs:48` при открытии в SP, либо будущий сейв с большим числом активных камней).
   Риск: адопция не проверяет `AsteroidLodRules.ActiveRockSlots` и вес giant, `_activeSlots` становится >80, `RemainingSlots()==0`, LOD не материализует камни у игрока, пока не уйдёт лишнее; счётчик слотов расходится с бюджетом.
   Фикс: при адопции отбирать камни по бюджету слотов детерминированно (ближайшие к якорю / по ключу), остальные тегированные удалять или не регистрировать. Риск фикса: средний, нужна детерминированная политика и тест, чтобы не удалить валидные камни при обычной загрузке.
   Проверено: `AsteroidFieldLod.cs:588-591` (`_active[key]=...; _activeSlots += weight` без проверки), `AsteroidLodRules`, `WorldSpawner.Spawn` :82-104,157-189.

4. **minor** `src\CosmoteerGlobalWar\World\AsteroidFieldLod.cs:199-233,236-241,621-642`
   Сценарий: в Observer камера прыгает >1000 м (дедбенд применяется к `anchors` после замера скорости) или в Main появляется новый локальный корабль в другой точке.
   Риск: `ComputeAnchorSpeed` берёт максимум по несопоставленным спискам `rawAnchors`/`_prevAnchors`, даёт фиктивную скорость тысяч м/с -> `LeadRadiusMeters` +2500 м, батч ×4, ложный запуск пробы `field-traverse` и лишний проход кандидатов.
   Фикс: мерить скорость по тем же (уже дебанденным) якорям и только по совпавшим индексам/ближайшим парам при равной длине списков; ограничить `dt` сверху. Риск фикса: низкий, влияет только на упреждение LOD.
   Проверено: `Update` :199-233, `ComputeAnchorSpeed` :621-642, `AsteroidLodRules.LeadRadiusMeters`/`BatchMultiplier`.

5. **quickwin** `src\CosmoteerGlobalWar\Gui\WarMapGui.cs:2426-2467` (`PreloadLabelGlyphs`), `:1353-1400`
   Сценарий: первое открытие карты и первый клик по сектору/телу (инспектор 14/15/16/20 px).
   Риск: предзагрузка глифов делает только 12/13 px для подписей карты, размеры инспектора не прогреты; растеризация при клике даёт единичный спайк кадра (в `docs\Tech_World.md:93` зафиксирован `frameMsMax=248.99`, причина не локализована) — прямая жалоба владельца 26.12 на пролаги при кликах.
   Фикс: добавить `PreloadCharacters` для 14/15/16/20 px по набору символов инспектора (цифры, знаки, ключи `GlobalWar/WarMap/*`). Риск фикса: низкий, одноразовая работа при открытии карты.
   Проверено: `PreloadLabelGlyphs` :2465-2466, `AddInspectorLabel` :1356,1367,1374,1391 и вызовы размеров в `RebuildInspector`.

6. **quickwin** `src\CosmoteerGlobalWar\Gui\WarMapGui.cs:351,587-634,1583-1586`
   Сценарий: смена языка в настройках при открытой карте войны.
   Риск: язык входит в `CacheKey` (подписи карты пересоберутся), но `_inspectorDirty` не выставляется, поэтому заголовок/описание/сводка инспектора остаются на старом языке до выбора объекта или события.
   Фикс: хранить `_lastInspectorLanguage`, в `OnBeforeFrameInput` при изменении `CurrentLanguageId()` ставить `_inspectorDirty = _inspectorUrgent = true`. Риск фикса: минимальный.
   Проверено: `grep _inspectorDirty|_inspectorUrgent` (17 вхождений, ни одного на смену языка), `CacheKey.Equals` :3283.

7. **quickwin** `src\GlobalWar.Core\World\HexSectors.cs:354-362`
   Сценарий: нечисловой или отрицательный `sightRadiusMeters` в `UpdatePlayerVisibility`.
   Риск: `sightSq` становится NaN/отрицательным, все `Visible` сектора молча понижаются до `Explored` без исключения (тихая деградация, запрещённая инвариантами проекта).
   Фикс: `if (!(sightRadiusMeters >= 0f) || float.IsInfinity(sightRadiusMeters)) throw new ArgumentOutOfRangeException(...)` + тест. Риск фикса: минимальный (вызывающий всегда передаёт `0.12f * radius`, валидированный `WorldGenerator.ValidateRadius`).
   Проверено: `HexSectors.cs:326-407`, `GlobalWarModeManager.cs:372-377`.

8. **nit** `src\CosmoteerGlobalWar\Gui\WarMapGui.cs:2518-2539`
   Сценарий: режим Observer (нет локального корабля) или Main без живого корабля.
   Риск: маркер `FtlShip` рисуется в позиции камеры с `heading=0` (нос вправо), создавая ложное впечатление корабля и курса, которого нет.
   Фикс: в Observer/без `FindPlayerShip()` не рисовать корабельный маркер (или рисовать нейтральный перекрест камеры). Риск фикса: косметический.
   Проверено: `FindPlayerShip` :757-771, `GetPlayerPosition` :363-381, `DrawDynamicLayer` :2517-2539.

Не дефекты (вне объёма 4/4.5/4.5++ по требованиям 016): giant-руда/жар солнца/дальность оружия (7.6), применение планет (8/9), полные описания от разведки и UI фракций/новостей (12), кооп-синхронизация (13). Проверено по коду: rule ID астероидов `cosmoteer.asteroid_<ore>_<s|m|l>` и `cosmoteer.megaroid_l` существуют в `D:\Games\cosmo\Cosmoteer\Data\doodads\asteroids\`; ключи ru/en `210/210`, расхождений плейсхолдеров нет; `MapCamera` Y-вниз, курс и панорама согласованы; детерминизм генератора/раскладки и слотовый бюджет LOD в новых тестах покрыты.
