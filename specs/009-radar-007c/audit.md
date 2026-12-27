# Аудит 007c (27.12.2026): отчёты субагентов

Сохранено до compact. Отзывы владельца: 10:59 (радар/этап 5), 11:11 (скрывать панель в редакторах), 11:13 (СПО не работает, кнопки панели не работают). Отчёт по СПО дописывается ниже по мере поступления.

## Bug-hunt 1: синхронизация с миникартой

- blocker: `RadarGui.cs:125-137` панель без `WidgetFader`; `Minimap.cs:128-137` при открытии карты двигает миникарту на (0,200) и гасит (`ShowWhenMapHidden`). Панель остаётся.
- major: `RadarGui.cs:599-601` СПО на миникарте по внешнему `Minimap.ScreenRect`; ванильные иконки/мир - по внутреннему `Minimap.Children.RectProvider.ScreenRect` (`Minimap.cs:118,188-221`).
- major: жёсткие offset-ы панели `(-184,-366,-10,-192)` не привязаны к фактическому rect миникарты (на случай сдвига/скейла).
- major: `RadarGui.cs:872-902` центр СПО из `observer.BestPosition` (10 Гц) - лаг 0.1 с от иконки корабля.
- minor: `RadarGui.cs:664` оверлейный RWR с `bearingOffsetDeg=0`, миникарта с `-rotation`; при повороте расходятся.
- minor: clamp центра СПО с margin radius+8 отрывает кольцо у края.

## Bug-hunt 2: вторая линия развёртки

- major: `RadarGui.cs:809-821` `DrawFov`: кроме луча `sweepDeg` рисуется второй `sweepDeg - 14°` (0.8 px, alpha 0.7) - владелец видит «вторую линию».
- minor: луч оверлея по текущему `LogicalTime`, снимки контактов на `stepTime` шага 10 Гц (`RadarRuntime.cs:218-224`) - расхождение до 0.1 с (~6°).

## Bug-hunt 3: дёрганье

- `RadarView.cs:21-27` `ContactJitterDegrees`: `sin(time*2.1)` до 12° + повторный `SnapshotBearingErrorDeg`; вызывается в панели (`RadarView.cs:38`) и оверлее (`RadarGui.cs:951`) каждый кадр.
- `RadarSystem.cs:254-277,315-343`: снимок раз в 6 с, каждый раз новый шум (`rangeFactor` 0.35-2.5, пеленг ±2/q) - прыжки.
- `RadarRuntime.cs:765-769`: дальние записи 1 Гц.
- `RadarGui.cs:433-447,733-759`: жадный деклаттер подписей может мигать.
- `RadarGui.cs:468-482`: `SilhouetteSignature` хэширует все части каждый кадр (нагрузка, не визуал).
- `RadarView.ContactAlpha` от `Quality` (10 Гц) - ступенчатая альфа.

## Bug-hunt 4: контакты в космосе

- `RadarGui.cs:945-970` `TryGetContactPos`: мировая точка = `observer.BestPosition + polar(bearing,range)` каждый кадр; маркер едет за своим кораблём, дрожит; `RadarContact` (`RadarTypes.cs:72-101`) не хранит мировую позицию; `RadarSystem.Snapshot` (`:315-335`) хранит только пеленг/дальность от наблюдателя.
- Решение: хранить в контакте шумную мировую точку снимка + скорость цели, мёртвое счисление/плавный переход; проекция через `Sim.Viewport.TransformScreenPointFromWorld` + `Gui.TransformToUI` (`TryWorldToUi`, `RadarGui.cs:1149-1156`), BearingOnly - линия от корабля.

## Bug-hunt 5: уничтоженные корабли и обломки

- `RadarRuntime.cs:420-426`: `Sim.Ships` включает корабли с живыми частями (`Ship.cs:1370 ExistsInSim`); мёртвый корабль остаётся сущностью.
- `RadarRuntime.cs:435,667`: фракция из `PlayerIndex`; после убийства `SimModeManager.cs:878 GetAllegianceForReducedShip` может дать `-3` (junk) или старый индекс; `RadarSystem.cs:213,223` не синхронизирует `FactionId/Identity` - висит угрозой до `DecaySeconds=20`.
- Остатки: split/выжившие части - новый корабль `PlayerIndex=-3` (`Ship.cs:535 IsJunk`), `FactionForPlayerIndex` -> Neutral -> жёлтый нейтрал; сканер даёт сигнал по размеру.
- Поля: `Ship.IsJunk`, `Metadata.PlayerIndex==-3`, `Ship.IsSignificant`, `Part.IsDestroyed`, `ExistsInSim`.
- Фикс: `RadarTargetKind.Wreck`, классифицировать `IsJunk` как Wreck (серый, карточка «Обломки»), синхронизировать Kind/Faction/Identity, убрать лок/RWR/эмиссию.

## Bug-hunt 6: ядро радара (жизненный цикл)

- major: `RadarSystem.cs:184-202` исчезнувший/мёртвый таргет не удаляется сразу, живёт до 20 с; `FindEntity` возвращает мёртвый объект.
- major: `RadarRuntime.cs:498` `IsAlive=true` для любого корабля в `Sim.Ships`; мёртвый/обломок - живая цель/источник СПО.
- major: `RadarSystem.cs:496-505` чистка `EnemyTracks` только при `Count > activeKeys.Count`.
- major: `:255-278` beam crossing обновляет снимок без проверки `IsAlive`.
- minor: `:218-230` classified refresh без `IsAlive`.
- minor: `:141-179` миграция обновляет Identity только у классифицированного.
- minor: `:386-421` `TryTogglePlayerLock` не проверяет живость.
- minor: `RadarRuntime.cs:363-377` far records при устаревшем кэше materialized могут дублироваться.
- minor: `RadarGui.cs:945-970` BearingOnly: оверлей на `Max(BestRange, Range)`, панель на краю круга.
- minor: `SelectedContactKey` не ремапится при миграции record->ship.
- nit: новый контакт `Detected=false` на один тик; тестов на эти случаи нет.

## Bug-hunt 7: этап 5 runtime

- major: `StrategyRuntime.cs:150-154` при откате времени не сбрасывается `_tickAccumulator`.
- major: `StrategyRuntime.cs:676-709` `SyncRegistry` не считает `IsJunk` мёртвым; запись остаётся, `STRAT shiplost` не вызывается, возможна повторная материализация/усыновление junk.
- minor: `:693-696` позиция `ShipLost` берётся после удаления (disposed -> 0,0).
- minor: `SyncRegistry` не чистит `_failedMaterializations` для потерянной записи.
- minor: `:390-392` `MaterializeRecord` возвращает true для пустого списка.
- nit: `PruneStateBytes`/кэш могут ссылаться на удалённые записи.

## Bug-hunt 8: этап 5 Core

- major: `StrategySim.cs:424-433` пустые `Ships.Count==0` попадают в `TickContacts` units; `:525-545` pending-ветка не проверяет пустоту.
- minor: `:63-75` пустые записи живут до конца тика; `:434-450` `PendingPairs` не чистятся при расхождении > ContactMeters; `:611-649` `NotifyShipLost` не чистит pending, summary tick от параметра; `StrategyMaterializationPlanner.cs:78-88` нет дедупа; `AutoBattle.cs:95-115` при обеих силах 0 A «побеждает».
- nit: `SimHarness` Validate не проверяет LastEventId/сортировки/пустые/детерминизм.

## Консультанты со стороны

- UX: мировые маркеры да; панель оставить с точками/дистанциями; обломок серый, карточка «Обломки», без lock/threat/RWR/СПО, кликабелен; показывать только крупные обломки; убрать afterglow и jitter; синхронизировать панель и RWR; не сломать миграцию по RecordKey, паузу/x4, сводку событий и бюджет тика.
- Архитектура: шумный снимок + dead reckoning + сброс на pause/rewind/time jump; bearing-only линия от корабля; мигрировать SelectedContactKey; `IsJunk` надёжен; удалять контакт при отсутствии цели, но только после миграции по RecordKey; must-have этапа 5 - пустые записи, rewind accumulator, позиция до удаления, очистка failed; риск - Permanent на пустой записи, ничья AutoBattle, partial materialization вне скоупа.

## Goldfish плана 009 (3 линзы)

- полнота: добавить §3.7 с рекомендациями консультантов; пояснить Permanent для пустой записи; зафиксировать BearingOnly как ограничение; критерии приёмки этапа 5.
- правда о коде: `ContactJitterDegrees` вызывается в `RadarGui.cs:381,951` и `RadarView.cs:38` - убрать все; в плане нет `SnapshotTime`; `ContactWorldPosition` fallback для Tracked без снимка; удаление мёртвых после миграции; Wreck-ветка; `Tags.Remove`; в permanent-условие `"empty record"`; валидация новых полей Tuning; pending cleanup по дистанции; NotifyShipLost summary tick.
- исполнимость: не дублировать `WidgetFader` и ручной sync (двойной сдвиг); `Children.RectProvider` может быть null; `PanelPosition`/тесты jitter; порядок migrate -> remove; Permanent в вызывающем; pending cleanup по дистанции; SyncRegistry junk; хит-боксы при sync; разбить на 2 коммита (радар, затем этап 5); временный хук убрать; первые снимки Prev=New; новые поля в Validate/конфиг-тесты; строки TitleWreck/ClassWreck; тесты edge cases WorldPosition; AGENTS ≤60 строк.

## Bug-hunt 9: как игра скрывает миникарту/режимы

- `Minimap.cs:137` `WidgetFader.ShowWhenMapHidden`; `ShipGui.cs:513-525` `OnUpdatingUIState`: если `BuildToolbox`/`PaintToolbox`/`CrewToolbox`/`ResourcesToolbox` активны (`SelfActive && ColorScale.A>=1f && !ShowShipCardWhenVisible`) -> `Minimap.SelfActive=false`.
- Классы: `Cosmoteer.Game.Gui.Build.BuildToolbox`, `.Paint.PaintToolbox`, `.Crew.CrewToolbox`, `.Resources.ResourcesToolbox`; удобно `ShipGui.HasOpenToolbox`/`CurOpenToolbox` (`ShipGui.cs:80-111`), `HasOpenFullScreenToolbox` (`:114-122`).
- Галактическая карта: `WidgetFader.ShowWhenMapHidden` (`WidgetFader.cs:100-114`), `MapDisplayFactor` (`GameRoot.cs:337-348`); `ShowMap` (`:303-326`).
- Диалоги/меню: любой `DialogBase` поверх `GameRoot`; `App.Director.States.FirstOrDefault() != game` (`Director.cs:96-105`); `war map` - DialogBase.
- В редакторе sim не паузится, выбранный корабль остаётся, меняется viewing rect, input context `BUILD/PAINT/CREW/RESOURCES` (`InputContexts.cs:42-54`), событие `ShipGui.ToolboxOpened` (`ShipGui.cs:196`).
- Предикат: `ShouldShowRadar(game)`: `Gui != null`, `App.Director.States.FirstOrDefault() == game`, `minimap != null && minimap.SelfActive && minimap.RenderSettings.ColorScale.A > 0`, `!ShipGui.HasOpenToolbox` (и `!HasOpenFullScreenToolbox`).

## Bug-hunt 10: утечки видимости/ввода

- blocker: `RadarGui.cs:324` DrawPanel и `:584` DrawOverlay без проверки режима/редакторов/меню.
- major: `:599-601` DrawMinimapRwr всегда; `:872` не проверяет `minimap.IsRenderingActive`; `:148` TickInput ловит клики даже при скрытой панели; `RadarRuntime.cs:202` HandleHotkeys срабатывает в редакторе/вводе текста.
- major (из агента C): `GlobalWarModeManager.cs:309` Update безусловно вызывает radar/strategy update (включая редактор/паузу - проверить необходимость).
- minor: `Install` добавляет виджеты без режимных проверок; hit-тесты не учитывают скрытую панель.
- Предложение: один `RadarVisibility.ShouldShow(game,runtime)` в DrawPanel/DrawOverlay/перед DrawMinimapRwr (+ `minimap.IsRenderingActive`)/TickInput/HandleHotkeys; panel.SelfActive=visible; WarMapGui не трогать.

## Bug-hunt 11: кнопки панели радара

- Факт лога владельца: `RADAR init ... name="Model-S" blocks=0 range=5km mode=Sphere`; ноль строк `RADAR mode`/`RADAR passive`, при этом overlay-клик работает (`RADAR select ... on=1`).
- Причина: `RadarRuntime.cs:288` `CycleMode()` и `:303` `TogglePassive()` early-return при `_observer.BestRadarBlocks <= 0` -> кабина молча ничего не делает.
- `RadarSystem.cs:118-120`: для best с 0 блоков `Active` учитывается (пассив отключает эмиссию 5 км, контакты пропадают).
- Фикс: `TogglePassive` - убрать guard `BestRadarBlocks <= 0`, оставить `BestShip == null || !HasBestShip`; `CycleMode` - guard оставить (кабина фиксирована Sphere 5 км), но логировать `RADAR mode ignored ship=... reason=cabin_fixed`; режимная кнопка в GUI disabled при `!runtime.BestHasRadar` (без hover), пассивная всегда активна. Тест Core: cabin active=true даёт контакты 5 км, active=false - нет.

## Bug-hunt 12: СПО не работает

- Факт лога владельца: `rwr=0` во всех `RADAR tick ms`, 6-15 контактов, включая Tracked Enemy вблизи; убитые материализованные корабли (`STRAT shiplost ship=101882`). Best - Model-S blocks=0 (кабина).
- `RadarSystem.UpdateRwr` (`:425-429`): ранний выход `if (best.IsStation || best.RadarBlocks <= 0) { observer.EnemyTracks.Clear(); return; }` -> корабль без `sensor_array` (кабина, Model-S) вообще не получает СПО (по ответу 13 «спо там нет»). Но владелец 11:13 считает СПО неработающим: последнее требование сильнее - кабина должна принимать СПО (пассивный приёмник не требует излучающего блока).
- Источники СПО (`:440`): только враждебные, активные, `RadarBlocks > 0` (или станции). Для врагов без `sensor_array` (кабина 5 км) СПО не срабатывает; если датчики неоперационны/без экипажа, тоже. Решение: активный враг с 0 блоков излучает кабинный радар 5 км (Sphere, clarity 0.5) - даёт Illuminated/Detected вблизи, но без лока (`slots = isStation ? 1 : max(0, blocks)`); пассивные/нейтралы/союзники/обломки не дают.
- `EnemyTracks` чистится только при `Count > activeKeys.Count` - чистить всегда.
- Лок врага: только при реальных блоках (1 блок = 1 лок), кабина не лочит.
- Тест `Cabin_HasFiveKmCircle_NoRwr` переименован в `Cabin_HasFiveKmCircle_ReceivesRwr`; `Rwr_EnemyOnly...` дополнен проверкой кабинного врага (без лока); проверить в игре `RADAR rwr source=...` и `rwr>0`.

## Iceman-аудиты (27.12.2026, read-only; файлы не писались - сохранено здесь)

### stage 5 lifecycle

- major `StrategyRuntime.cs:184-203` + `GlobalWarModeManager.cs:124-128`: `RebuildCache` при ошибке сериализации логирует и делает `throw`; `PrepareStrategySaveCache()`/save-prefix не ловят -> сбой сериализации роняет путь сохранения; фикс: catch+лог в `PrepareStrategySaveCache`, прошлый `_cachedStateJson` остаётся.
- major `StrategyRuntime.cs:279-309,466,554-590,757-789`: позиция флота/конвоя не синхронизируется с живыми материализованными кораблями (обновляется только при дематериализации); planner/prune/retention решают по устаревшей позиции при дрейфе.
- major `StrategyRuntime.cs:397-473,516-598`: возможна частичная материализация/дематериализация при рассинхроне реестра (уже зарегистрированные корабли пропускаются без нормализации StateBytes/IsPinned/Position); нарушает whole record.
- major `StrategyRuntime.cs:676-709`: `SyncRegistry` идёт по `Dictionary` в неопределённом порядке; несколько погибших за кадр дают недетерминированный порядок `NotifyShipLost`/event id; фикс: сортировать id погибших.
- minor `:352,516-535`: `decode returned null` считается transient (вечные ретраи раз в 5 с); при ошибке encode демат логируется без счётчика.
- Тесты рантайма/реальной загрузки сим-кораблей отсутствуют.

### WarMapGui

- major `src/GlobalWar.Core/World/MapSelectionInfo.cs:82-88` (+`MapDescriptions.cs:103,170`): `FactionKey` мапит только 0/1; пираты (2) и торговцы (3) показываются как `FactionNeutral` в инспекторе/описаниях; в `WarMapGui.FactionDisplayName` (`1236-1246`) верно. Фикс: `Faction2/Faction3` (ключи есть) + тесты `MapSelectionInfoTests` на 2/3.
- major `WarMapGui.cs:178,193-204`: подписка `((IFrameEvents)this).BeforeFrameInput += OnBeforeFrameInput` не снимается в `PoppedDelayed`; закрытый диалог может продолжать ловить ввод. Фикс: отписать в `PoppedDelayed` (и при повторном открытии не дублировать).
- major `WarMapGui.cs:846,911,938,1414-1593`: выбор/снятие инвалидируют весь статический кэш (полный RebuildCache с MeasureLabel) - perf-риск. Фикс: разделить кэш мира и layout/лейблов (007d+ если не влезет).
- minor `WarMapPatches.cs:54-76`: карта открыта, но не верхний state - клик по кнопке ничего не делает; replay/spectator/`NetManager==null` блокируют ванильную карту.
- minor `WarMapGui.cs:715-718`: превью маршрута берёт `PickRouteShip`, но передаёт `commands[0]` (чужая команда) - теги обхода могут не совпасть.
- minor `WarMapGui.cs:1602-1649`: selected/order кандидаты лейблов не фильтруются по видимому `rect`.

### radar GUI leftovers

- major `RadarRuntime.cs:855-869` `FriendlyCoverage()` берёт observer-owned корабли без `e.Active`: пассивный корабль всё равно даёт круг покрытия тумана. Фикс: `if (!e.Active) continue;`.
- minor `:871-904` `UpdateContactLog`: `_contactLog` обновляется только при `changed && logged < 8` -> при >8 изменений спам; всегда обновлять словарь, лимит только на лог.
- minor `RadarGui.cs:945-969,199-229,686-696`: offscreen tracked клампится к краю и выбирается по клампнутой позиции (фантомная точка на краю) - не выбирать offscreen/рисовать только edge-маркер.
- minor `RadarGui.cs:498-521`: метки панели не резервируют `modeRect/passiveRect` в `occupied`.
- minor `RadarRuntime.cs:174-183`: ветка multiplayer-disable возвращается до `UpdateVisibility` - старый `SelfActive` может остаться; вызвать `UpdateVisibility` (+скрыть) перед return.
- `RadarView`/строки: TitleWreck отсутствовал (добавлен в 007c), `CardTitleKey` Wreck и `ContactWorldPosition` не были покрыты тестами (добавлены в 007c).

### strings/tests

- major `MapSelectionInfo.cs:82-87` (см. WarMapGui) + нет теста faction 2/3 в `MapSelectionInfoTests.cs`.
- major тест: не было `CardTitleKey` для Wreck - добавлено в 007c.
- minor: `WarMapGui.FormatStrategyEvent` не покрыт тестами на все 6 `StrategyEventKind` (риск неверных карточек событий).
- minor: не было тестов `ContactWorldPosition` и выбора best-ship/mode при нескольких радарах - `ContactWorldPosition` добавлен в 007c.
- Проверено: остальные ключи Radar/WarMap/Settings/Mode/Boost есть в RU+EN, плейсхолдеры `{n}` совпадают, запрещённых U+2014/U+00B7/emoji нет.
- AGENTS.md заявляет 214 тестов; актуальное число тестов - по прогону `build.ps1` (219 на момент аудита).

### mode/boost/world

- major `docs/Tech_Base.md:7,30`: пресеты/дефолт радиуса устарели (500k/1M/1.5M, 1M) против кода (300k/425k/600k, 425k) - обновить док.
- major `GlobalWarModeManager.cs:338-350` vs `StrategyRuntime.cs:239-255`: DevShow - видимость/туман по локальному кораблю, материализация стратегии по камере (Observer+DevShow исключены) -> возможен разъезд; единое правило.
- minor `WorldSpawner.cs:102-108` + `AsteroidFieldLod.cs:73-81`: `NetManager==null` расходится (спавнер SP, LOD off -> 0 камней).
- minor `GlobalWarModeManager.cs:191-204`: Observer при новой игре обнуляет деньги, при загрузке сейва нормализации нет.
- minor `BoostPatches.cs:101-115`: postfix `AllowMPInput` глобально разрешает `MPBoostInput`/`MPStrategyInputV1` во всех режимах.
- minor `docs/Tech_Mode.md:73-76`: stale шаги теста с `WorldRadiusMeters` в `globalwar.json` (поля нет, радиус - пресет сейва).
- Исправлено в 007c: `docs/Tech_Base.md` радиусы/дефолт (300k/425k/600k, 425k). Отложено: остальное.

## Ревью 007c (reviewer deepseek-v4.1-flash, 2 раунда)

- Раунд 1: major - обломок `Active=false` получал `PassiveSignalFactor` 0.5 (сигнал 0.15 -> 0.075, виден только с ~6 км) -> `RadarGeometry.EffectiveSignal` не применяет passive-фактор к `Wreck`, тест `Wreck_WithActiveFalse_KeepsSignalAndPassiveObserverStillReceivesRwr`. minor: неклассифицированный контакт после миграции красился цветом фракции -> `ColorForContact` белый до `Classified`; `RemovePendingForUnit` только при исчезновении записи (иначе пара пересоздавалась с дублем `BattlePendingReal`, тест `PendingPair_SurvivesShipLossWhileFleetHasShips_NoDuplicateEvent`); remap выбора только для `fleet:`/`convoy:`; `PrepareStrategySaveCache` пробрасывает ошибку при пустом кэше и логирует не `LogOnce`; `record missing` vs `empty record`; дедуп планировщика в исходном порядке. Отложено (minor): единая дистанция `own -> ContactWorldPosition` для подписи/карточки (панель уже живая); клик по offscreen-маркеру (сейчас не выбирается); тесты `SyncRegistry`/`AdoptExisting` runtime.
- Goldfish drift-check: пункты 1-10 закрыты после добавления `Step_NewContact_WithLargeDt_SetsDetectedImmediately`, `Step_StaleEnemyTracks_PrunedWhenEnemyLeaves`, `game-evidence.md`, коммита/установки (см. отчёт).
- Раунд 2 (после коммитов 186b720/33e129a): blocker/major нет; исправлены minor/nit: цвет заголовка карточки через `ColorForContact` (неклассифицированный после миграции - белый, обломок - серый); `nearPairs.Add` до проверки cooldown (pending-пара не теряется, пока юнит на кулдауне); `SyncContactTarget` сразу при создании контакта (Wreck/класс без задержки на тик); клик по отключённой кнопке режима кабины не вызывает `CycleMode` (хоткей O по-прежнему логирует `ignored ... cabin_fixed`). Отложены nit: remap выбора на соседний корабль того же `RecordKey` при нескольких ship-контактах; transient `record missing` оставляет ключ в `_failedMaterializations` до конца сессии.
