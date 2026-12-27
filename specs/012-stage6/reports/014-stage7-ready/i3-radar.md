# 014-stage7-ready / i3 radar (СПО, радар, реальные бои)

## Scope
- Read-only аудит готовности радара/СПО к этапу 7 (много физических кораблей, лок/наведение, вражда после капитуляции, производительность).
- Код: `src/GlobalWar.Core/Radar/RadarGeometry.cs`, `RadarSystem.cs`, `RadarTuning.cs`, `RadarTypes.cs`, `RadarView.cs`, `WorldRadarSources.cs`; `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs`, `RadarGui.cs`, `RadarHotkey.cs`, `RadarEnvironment.cs`, `RadarShipScanner.cs`.
- Тесты/доки: `tests/GlobalWar.Tests/RadarTests.cs`, `docs/Tech_Radar.md` (+ контекст `docs/Tech_War.md`, `AGENTS.md`).
- Сборка/тесты/SimHarness не запускались. Ничего не менялось.

## Что проверено
- Динамическая вражда после капитуляции проведена в Core и runtime: `RadarSystem.Step` принимает `ctx.IsHostile` и прокидывает в `IdentityFor`/RWR/lock (`src/GlobalWar.Core/Radar/RadarSystem.cs:136-139,208-212,253-266,294-347,390-393,556-560,632-657`); `RadarRuntime` передаёт `WarSystem.IsHostile(strategy,a,b)` (`src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:603-613`). Тест `DynamicHostility_CapitulatedCoalitions_AreNeutralAndSilentInRwr` подтверждает нейтральность/тишину RWR (`tests/GlobalWar.Tests/RadarTests.cs:460-489`).
- Источники/цели: статические станции/вышки строятся из `StrategyState.Stations` + нейтральных world points, живость по `DestroyedAtTick<=0 && Health>0` (`WorldRadarSources.cs:31-104`); enemy station RWR идёт через обычный путь сущностей (IsStation active), own stations не источники контактов - задокументированное отклонение 007a (`RadarRuntime.cs:395-424`, `docs/Tech_Radar.md:16`).
- Кабина: 0 блоков = сфера 5 км/clarity 0.5 (`RadarGeometry.cs:92-103`, `RadarTuning.cs:25-26,142-151`), получает RWR (`RadarSystem.cs:634-706`), лок игрока требует `BestRadarBlocks>0` (`RadarSystem.cs:595-631`), пассив кабины переключается (`RadarRuntime.cs:326-348`).
- Лок/СПО: лок только активного радара, только Classified Enemy Tracked, слоты = blocks (станция 1), decay при потере валидности (`RadarSystem.cs:546-593,627-631`); RWR объединяет бурсты по bearing+range, лимит 8, чистит stale tracks (`RadarSystem.cs:707-770`).
- Кэши/сессия: `OnGameStarting` чистит контакты/логи/кэши/режимы/пассив/сканы/far/state (`RadarRuntime.cs:116-175`); скан частей кэшируется на 0.5 с (`RadarRuntime.cs:695-707`).

## Находки

### [major] Лучший радар выбирается без приоритета активного над пассивным
- `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:529-548` - выбор `bestShip` сравнивает `blocks/clarity/cameraDistance/key`, но не учитывает `_passive`/`Active`. Пассивный свой корабль может победить активный при равных блоках/ясности (например, ближе к камере).
- Риск (этап 7): при нескольких физических кораблях игрока «лучшая» картинка может переключиться на пассивный корабль, у которого `entity.Active=false` (`RadarRuntime.cs:467,522`) и источник не освещает цели (`RadarSystem.cs:199-203`), хотя рядом есть активный радар. Игрок теряет контакты, остаётся только RWR.
- Фикс: при выборе best предпочитать активный (не passive) радар при равенстве/наличии альтернативы; либо выбирать лучший среди активных, а к пассивному падать только если активных нет.

### [major] Утечки кэшей в долгой сессии (рост числа кораблей)
- Не чистятся при исчезновении сущностей: `_scanCache` (`RadarRuntime.cs:34,695-707` только добавление), `_recordPositions` (`35,981-994`), `_modes` (`32,321`), `_passive` (`33,343`).
- Очищаются только на `OnGameStarting` (`119-147`) или частично (`_shipEntities` prune при `Count > seen + 64`, `552-560`; `_contactLog/_rwrLog` по размеру, `983-1012`).
- Риск: этап 7 с частой материализацией/дематериализацией даёт неограниченный рост словарей по ship/record ключам за сессию; лишняя память и лишние записи/поиски на 10 Гц.
- Фикс: удалять ключи не из `_seenShipKeys`/неактуальные record keys при prune/пересборке; либо периодический sweep (как для `_shipEntities`) для `_scanCache/_modes/_passive/_recordPositions`.

### [minor] Дальние стратегические записи (Fleet/Convoy) могут вести себя как 5 км cabin-RWR источник
- `RadarRuntime.cs:888-964` создаёт far-record entity: `Active=true, RadarBlocks=0, IsStation=false, Kind=Fleet/Convoy`. В RWR такие сущности не отбрасываются (`RadarSystem.cs:648-657`, проходит non-station active), профиль 0 блоков даёт cabin 5 км (`RadarGeometry.cs:92-103`).
- Риск: редкий ложный RWR, если игрок окажется в пределах 5 км от нематериализованной враждебной стратегической записи (до materialized ship). На обычных дистанциях этапа 7 это маловероятно; на контакты/illumination не влияет (источники контактов должны быть IsObserverOwn, `RadarSystem.cs:199-203`).
- Фикс: не делать far-record entity активным RWR-источником (`Active=false` для абстрактной записи) или помечать отдельным флагом, исключаемым в RWR.

### [minor] Faction наблюдателя/локального корабля зашита в CoalitionA
- `RadarRuntime.cs:27` `_observer.FactionId = 0` никогда не обновляется; `RadarRuntime.cs:746-754` `FactionForShip` возвращает `CoalitionA` для `IsLocalPlayerShip` и вообще не использует параметр `recordInfo`.
- Риск: сейчас соответствует дизайну (игрок = CoalitionA), но при смене стороны/кооп-роли контакты/RWR/лок будут считаться от неверной фракции. Дополнительно мёртвый параметр скрывает намерение.
- Фикс: выставлять `_observer.FactionId` по faction выбранного best local ship (или явно документировать инвариант «player is CoalitionA only») и убрать/использовать `recordInfo`.

### [minor] Нет теста на RWR от enemy Station/Tower entity и на отсутствие own-station contact source
- `RadarTests.cs` покрывает dynamic hostility, cabin RWR, destroyed station source build, wreck/contact migration (`RadarTests.cs:182-239,336-374,417-489,504-520` grep), но нет явного кейса «враждебная Station/Tower как RadarEntity даёт RWR/видимость по тем же правилам», и нет runtime-теста на отклонение 007a (own stations не illuminate).
- Риск: регрессия в этапах 7/8 (станции/вышки становятся реальными боевыми объектами) останется незамеченной.
- Фикс: добавить Core-тесты: enemy tower/station entity -> RWR burst; own station entity не должна создавать contacts при IsObserverOwn=false; friendly/neutral station visibility.

## Не проверено
- Реальный бой этапа 7 с большим числом materialized ships/фракций (нагрузка, сканы частей, GC) - только чтение кода.
- Поведение в игре после капитуляции (визуально), кооп (код выключает радар в MP: `RadarRuntime.cs:183-194`).
- GUI отрисовка/клики/оверлей (`RadarGui.cs`) просмотрены точечно, не построчно на все 1500+ строк.
- Совместимость с реальными station-ships в Sim (если появятся на этапах 7/8) - текущий код добавит их как обычные ship-entities.
- Интеграция лока игрока с оружием/ИИ (помечена 007b+ в доках).
