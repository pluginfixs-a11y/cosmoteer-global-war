# 016: сводка волны 1 (17 read-only отчётов, 28.12.2026)

База: `main` = `origin/main` = `075a85c`. Модели: 8 `iceman-contributor-free` + 9 `hy4-flash`. Все отчёты в этом каталоге. Спорные факты перепроверены главной сессией по исходникам (`BoostGui.Hide`, `AllowMPInput`, `PruneStateBytes`, `MapDescription`, `RecordPlayerAction`, `Part.OnHealthChanged`, `canonical unit key`).

## Triage-таблица

| ID | Отчёт | Sev | Место | Решение |
|---|---|---|---|---|
| T01 | iceman-01 #1/#4 | major/quickwin | `BoostGui.cs:241-276` | **Не дефект:** `BoostGuiWidgets` - struct со ссылками на объекты; `Hide` мутирует реальные `ToggledImageButton`/`Label`/`ProgressBar`, копия struct не мешает. Код не меняем (для ясности не трогаем). |
| T02 | iceman-01 #2 | minor | `mod/ships/super_engine/super_engine.rules`, `docs/Tech_Base.md:23` | В правилах остаются vanilla overclock heat-компоненты унаследованной детали; тепло *сверх-разгона* удалено из рантайма. Деталь не меняем (принятый этап 1), уточняем `Tech_Base.md`. |
| T03 | iceman-01 #3 | minor | `BoostManager.cs:748-767,517-528` | Чиним: пере-применять идемпотентный `ApplyTurnCap` каждый тик в Active. |
| T04 | iceman-01 #5 | nit | `BoostManager.cs:330-339` | Оставляем: поведение 015 (команда без Location -> Idle) задокументировано и принято. |
| T05 | hy4-02 F1 | **blocker** | `BoostPatches.cs:228-234`, `BoostGui.cs:62`, `BoostNetwork.cs:74-87` | Чиним: `MPBoostInput` разрешён для `CareerGameModeManager`/`CreativeGameModeManager`/`GlobalWarGameModeManager` (G1-транспорт этапа 2 снова жив в SP/MP Career/Creative); стратегический input остаётся GW-only. |
| T06 | hy4-02 F2 | **major** | `ModEntry.cs:46-75`, `GlobalWarSettingsGui.cs:237-242`, `BoostNetwork.cs:15-27` | Чиним: подпись boost-тюнинга в `MPBoostInput` + reject при расхождении; запрет живого применения настроек в MP (локализованное сообщение). |
| T07 | hy4-02 F3 | **major** | `docs/Tech_Coop.md:3,15,21,48` | Чиним доки: G1 на 14 патчах, на 18 не перепроверялся; чеклист 18 патчей/425k. |
| T08 | hy4-02 F4 | minor | `BoostPatches.cs:211-217,228-234`, `MPStrategyInputV1.cs:40-73` | Чиним: проверка sourcePlayerIndex/playerID в boost-postfix, `TryGetHumanPlayerIndex`+`Seq>=0` в strategy. |
| T09 | hy4-02 F5 | quickwin | `BoostNetwork.cs:31-68` | Чиним: логи отказов `BOOST net rejected reason=...`, дедуп id (в общем парсере). |
| T10 | hy4-02 F6 | quickwin | `tests/GlobalWar.Tests/GlobalWar.Tests.csproj` | Чиним частично: чистый `BoostNetRules` (парсер/подпись/лимиты/id) в тестах. |
| T11 | iceman-03 #1 | **major** | `GlobalWarModeManager.cs:103-118,336-370` | Чиним fail-closed: отсутствие `StateJson` -> `InvalidDataException` (без молчаливого сброса профиля и пустого мира) + понятный лог. |
| T12 | iceman-03 #2 | minor | `GlobalWarState.cs:206-217`, `GlobalWarModeManager.cs:381-434` | Чиним: `ValidateState` требует money==0 для Observer/DevShow; старые сейвы нормализуются при `Deserialize`; рантайм форсит 0 для обоих. |
| T13 | iceman-03 #3 | minor | `BoostConfig.cs:155-221` | Чиним: миграция v0/v1 сохраняется на диск в `LoadOrCreate` (атомарно). |
| T14 | iceman-03 #4 + hy4-15 #2 | nit/minor | `GlobalWarSettingsGui.cs:166-191,271-350` | Чиним: локализованный `SettingsLoadError` без сырого текста; общий `SettingsInvalidGeneric` в диалоге, детали в лог. |
| T15 | iceman-03 #5 | quickwin | `GlobalWarModeManager.cs:105-113` | Чиним вместе с T11 (явный лог причины). |
| T16 | hy4-04 #1 | quickwin | `GlobalWarModeManager.cs:354-368` | Чиним: сброс `_lastVisibilityUpdateSeconds` в `FinishInitNewGame`/`OnGameStarting`. |
| T17 | hy4-04 #2 | **major** | `MapDescription.cs:40-47,94-118`, `MapSelectionInfo.cs:329` | Чиним: вражда через `WarSystem.IsHostile`/`FactionModel.BaseHostile` (3..5 и B после капитуляции - не враги) + тесты. |
| T18 | hy4-04 #3 | minor | `AsteroidFieldLod.cs:534-619` | Чиним: детерминированная адопция в пределах слота 80 (лишние тегированные удаляются). |
| T19 | hy4-04 #4 | minor | `AsteroidFieldLod.cs:199-233,621-642` | Чиним: скорость по тем же (дебанденным) якорям, dt clamp. |
| T20 | hy4-04 #5 | quickwin | `WarMapGui.cs:2426-2467` | Чиним: предзагрузка глифов инспектора 14/15/16/20 px. |
| T21 | hy4-04 #6 + hy4-15 #4 | quickwin/minor | `WarMapGui.cs:206,587-634,1353-1514` | Чиним: подписка на `Strings.LanguageLoaded` -> `_inspectorDirty/_inspectorUrgent` + preload; отписка в `PoppedDelayed`. |
| T22 | hy4-04 #7 | quickwin | `HexSectors.cs:354-362` | Чиним: guard `sightRadiusMeters` (finite, >=0), тест. |
| T23 | hy4-04 #8 | nit | `WarMapGui.cs:2518-2539` | Чиним: без локального корабля не рисовать корабельный маркер. |
| T24 | iceman-05 #1 | minor | `StrategySim.cs:1492-1516` | Чиним: `PendingUnitExists` через канонический `TryParseUnitKey`. |
| T25 | iceman-05 #2 | quickwin | `StrategySim.cs:34-45,650-658` | Чиним: переиспользование bucket-ов `GridScratch` (clear list, редкий сброс словаря). |
| T26 | iceman-05 #3 | quickwin | `StrategySim.cs:606-676` | Отложено: per-tick `List` аллокации не ломают поведение; 50h перф в норме. |
| T27 | iceman-05 #4 | nit | `StrategyMaterializationPlanner.cs:70-88` | Чиним: канонический выбор дубля (сортировка до дедупа). |
| T28 | iceman-05 #5 | nit | `StrategySim.cs:1403-1441` | Чиним: guard нефинитных координат в `MoveToward`/`ClampToDisk` (тест). |
| T29 | hy4-06 #1 | **major** | `StrategyRuntime.cs:2831,2838`, `StrategyRuntimeRules.cs:61-64` | Чиним: жёстко защищены только pinned/pending; CoalitionA - приоритет (чистится последним при cap, не исключение из 2 МБ). Тест правил. |
| T30 | hy4-06 #2 | minor | `StrategyRuntime.cs:1643-1681,290,1729` | Чиним: в `CommitMaterializeJob` мёртвый корабль не биндится; try/catch вокруг `AdvanceMaterializeJob` со сбросом job. |
| T31 | hy4-06 #3 + hy4-12 #2/#3/#5 | major/minor | `BoostPatches.cs:220-226`, `GlobalWarModeManager.cs:131-146`, `StrategyRuntime.cs:363-443` | Чиним: ранний выход prefix при blocked/saving/!AllowSaveGame/MP; catch ошибок в prefix -> fail-closed `Task.FromResult(false)`; `EnsureSaveJson` без task - ошибка (не stale кэш). |
| T32 | hy4-06 #4 | quickwin | `StrategyRuntime.cs:1148-1396,1984-2133` | Чиним: удалить мёртвые `MaterializeRecordSync`/`DematerializeRecordSync` (0 вызовов). |
| T33 | hy4-06 #5 | quickwin | `StrategyRuntime.cs:582,2518,2269` | Чиним: `FillPlayerAssets`/`SyncRegistry` берут запись из `_bindings` (fallback `FindShipRecord`). |
| T34 | hy4-06 #6 | minor | `StrategyAdapter.cs:269-275,368-426` | Чиним: `AvoidAsteroidOverlap` клампится в `0.9R` (передать maxR). |
| T35 | hy4-06 #7 | nit | `StrategyRuntime.cs:121-131` | Отложено: `Bind` с `FlushJobs` недостижим (вызывается из конструкторов с `_gameRef == null`); не трогаем. |
| T36 | hy4-06 #8 | nit | `StrategyRuntime.cs:1925-1958` | Отложено: счётчики лога дематериализации, воскрешения нет. |
| T37 | iceman-07 #1 | minor | `RadarSystem.cs:611-696` (`Snapshot`) | Чиним: нефинитное `time` -> `c.SnapshotTime`, в снимок не пишется NaN; тест. |
| T38 | iceman-07 #2 | minor | `RadarRuntime.cs:1111-1127` | Чиним: null-ветка чистит `_recordPositions/_farLastTime/_seenRecordKeys`. |
| T39 | iceman-07 #3 | nit | `RadarSystem.cs:255-266` (`BeamCrossed`) | Чиним: span >= 360° -> true; тест. |
| T40 | iceman-07 #4 | quickwin | `RadarRuntime.cs:300-311` | Чиним: при MP-disable один раз чистим observer-коллекции/выбор. |
| T41 | hy4-08 #1 | **major** | `RadarGui.cs:155,454-624,797-816,1104-1145` | Чиним: `DrawPanel` множит альфу всех цветов на `colorScale.A`; `DrawMinimapRwr` получает fade миникарты; порог 0.01f. |
| T42 | hy4-08 #2 | minor | `RadarView.cs:55-72` | Чиним: откат ниже `SnapshotTime` замораживает текущий снимок (`u=1`, `newAge=0`); тест. |
| T43 | hy4-08 #3 | minor | `RadarRuntime.cs:206-289,312-326` | Чиним: сброс `_observer.LastStepTime/SweepDegrees/PreviousSweepDegrees` на ревинде и `OnGameStarting`. |
| T44 | hy4-08 #4 | quickwin | `RadarGui.cs:172-229,813` | Чиним: единый порог `>0.01f` в `ShouldShowRadar`. |
| T45 | iceman-09 #1/#5 | **major**/quickwin | `GlobalWarState.cs:329-334` | Чиним: `OwnerFactionId` только `{-1,0,1}` и сверка с `ComputeOwner`; тест. |
| T46 | iceman-09 #2 | minor | `StrategySim.cs:1068-1080` | Чиним: `RecordPlayerAction` валидирует finite/в пределах мира до мутации; тест. |
| T47 | iceman-09 #3 | minor | `WarState.cs:119-145,233-253` | Чиним: при нуле контрольных точек `ControlShare` не провоцирует капитуляцию; тест. |
| T48 | iceman-09 #4 | nit | `FactionModel.cs:212-243` | Оставляем: неизвестные отрицательные индексы недостижимы в игре; поведение уже возвращает false для <0 кроме Barbarian. |
| T49 | hy4-10 #1 | **major** | `StrategicAI.cs:144-150` | Чиним: `hostileToPlayer` через `WarSystem.IsHostile`; после капитуляции победитель не охотится на игрока; тест. |
| T50 | hy4-10 #2 | **major** | `StrategicAI.cs:45-64,262-300` | Чиним: после завершения войны (O-8) победитель атакует живые пиратские станции (включая бывшие станции проигравшего); до капитуляции динамика не меняется; тест. |
| T51 | hy4-10 #3 | **major** | `StrategyRuntime.cs:2548-2558` | Чиним: `AttackedFaction` только при атрибуции урона локальному игроку (`Part.OnHealthChanged` -> `DamageAttribution`, источник - `Sim.CurrentActionSourcePlayer`). |
| T52 | hy4-10 #4 | minor | `TerritoryState.cs:310-330` | Чиним: при `share <= 0` нет спама `SectorResettled`/`SectorResettles`, счётчик сбрасывается; тест. |
| T53 | hy4-10 #5/#6, hy4-13 #5, hy4-17 #1 | nit/minor/major | `docs/Tech_War.md:11,22,39,86`, `docs/Tech_Factions.md:24,47`, `docs/Tech_Radar.md:125` | Чиним доки: динамическая вражда после 013, `PlayerAssets` заполняется runtime, инвалидация скана по любому изменению HP. |
| T54 | hy4-10 #7 + iceman-14 #1 | quickwin | `StrategySim.cs:956-957,1038-1039` | Чиним: `AddEventAt`/`AddNewsAt` с явным tick. |
| T55 | hy4-10 #8 | nit | `TerritoryState.cs:170-172`,strings | Отложено: формулировка события при уходе в `-1` (косметика, нужны новые строки/шаблоны; не ломает этап). |
| T56 | iceman-11 #1 | minor | `RealBattleTracker.cs:196-204` | Отложено: намеренный выбор одного канонического боя на вайпнутый юнит (015-контракт); пара чистится `NotifyShipsLost`. |
| T57 | iceman-11 #2 | minor | `StrategyRuntime.cs:2629-2643` | Чиним: лог `STRAT realbattle rejected pair=...` при false от `ResolveRealBattle`. |
| T58 | iceman-11 #3 | quickwin | `GlobalWarStateTests.cs:500-628` | Чиним: тесты v4 unknown pending rejected, JSON null summary/blueprint/collection, MaxStateBytesVersion. |
| T59 | iceman-11 #4 | nit | `SimHarness/Program.cs:504-523` | Чиним: stage7-loop при false Resolve не продолжает как успех (лог/инвариант). |
| T60 | hy4-12 #1 | **major** | `ModEntry.cs:102-114` | Чиним: `harmony.UnpatchAll("globalwar.cosmoteer_mod")` перед throw при `report.Failures > 0`. |
| T61 | hy4-12 #4 | minor | `StrategyRuntime.cs:382`, `GlobalWarModeManager.cs`, `Tech_Sim.md` | Чиним документированием инварианта (World read-only, `PlayerVisibility` atomic enum) в `Tech_Sim.md` §15. |
| T62 | hy4-12 #6 + hy4-17 #5 | minor | `docs/Tech_Mode.md:60,63,117,123` | Чиним доки (v4, история пресетов). |
| T63 | hy4-12 #7 | quickwin | `mod/mod.rules:7` | Чиним: описание мода про «Глобальную войну». |
| T64 | hy4-12 #8 | nit | `BoostPatches.cs:18,74`, `Limits.cs:39,170`, `BoostState.cs:38` | Чиним: удалить мёртвые поля/счётчики. |
| T65 | hy4-13 #1 | **major** | `StrategyRuntime.cs:290-308,1729-1740,739-748` | Чиним: общий хэндлер decode-failed (одноразовый сброс StateBytes + снятие failed) для Update/FlushJobs/RunPass. |
| T66 | hy4-13 #2 | minor | `StrategyRuntime.cs:2453-2467` | Отложено: порядок Sync/RecordLoss связан с переоткрытием pending-пары; узкое окно, менять рискованно без игры. |
| T67 | hy4-13 #3 | minor | `StrategyRuntime.cs:2767-2820` | Чиним: `PruneStateBytes` поднимает `_liveRevision` при реальной чистке. |
| T68 | hy4-13 #4 | quickwin | `RadarRuntime.cs:499,522,1121` | Чиним: при смене ссылки `Cfg` сбрасываем 1 Гц кэши и пересоздаём `RadarSystem`. |
| T69 | iceman-14 #2 | quickwin | `MapSelectionInfo.cs:437-466` | Чиним: `remaining < 0` уменьшает доли до суммы 100; тест. |
| T70 | iceman-14 #3 | nit | `StrategyEventText.cs:17-30` | Отложено: явного дефекта нет; тесты добавим на representative kinds (T71). |
| T71 | iceman-14 #4/#5 + hy4-15 #5 | nit/quickwin | `StrategyProtocol.cs:103-152`, `tests/GlobalWar.Tests/*` | Чиним тесты: полный паритет ru/en + плейсхолдеры + слоп-символы; `StrategyEventText` representative kinds; `ValidateDelta` guard `Seq > BaseSeq` + тест. |
| T72 | hy4-15 #1 | minor | `RadarGui.cs:231-335`, `RadarRuntime.cs:372` | Чиним: обработка клика радара в `AfterFrameInput`, при обработке `game.Gui.Reacted = true`. |
| T73 | hy4-15 #3 | minor | `BoostGui.cs:58-82,115-141` | Чиним: подписка на `Strings.LanguageLoaded` -> `RefreshHotkey()`. |
| T74 | hy4-15 #6 | quickwin | `WarMapGui.cs:1446-1499`, `RadarGui.cs:347-357` | Чиним: при ошибке формата/ключа не показывать сырой enum/ключ (пустая строка/локализованный fallback). |
| T75 | hy4-15 #7 | nit | `WarMapGui.cs:773-794` | Отложено: `WORLD map heading` - диагностические улики смоука; не глушим. |
| T76 | hy4-15 #8 + hy4-17 #3..#16 | minor/quickwin | `README.md`, `AGENTS.md`, `docs/*`, `specs/015/plan.md`, `specs/012-stage6/audit.md` | Чиним доки по списку hy4-17 (включая Observer-смоук в 015 и ключи 210/210, числа 50ч, статусы этапов 5/6, Vision §11, Tech_Base/Tech_World/Tech_Radar/Tech_War, audit 012). |
| T77 | iceman-16 #1 | **major** | `scripts/build.ps1:11-25` | Чиним: быстрый smoke-гейт `SimHarness --quick --determinism` и `--stage7-loop --hours 0.1 --determinism` в build.ps1 (50 ч/1000 остаются ручными и фиксируются в доках). |
| T78 | iceman-16 #2 | **major** | `tests/GlobalWar.Tests/GlobalWar.Tests.csproj:16-22` | Чиним частично: расширяем Core-тесты на все новые/затронутые правила (BoostNetRules, prune, AI, validation, RadarView/RadarSystem, MapDescription, Territory, strings); полный runtime-wiring с Ship/Sim - ручной смоук/этап 7. |
| T79 | iceman-16 #3 | **major** | `tests/GlobalWar.SimHarness/Program.cs:372-516` | Чиним честно: помечаем `--stage7-loop` как synthetic-contract smoke в выводе/доках; реальный runtime-контур не выдаём за проверенный. |
| T80 | iceman-16 #4 | minor | `tests/GlobalWar.SimHarness/Program.cs:342-348` | Чиним: сравнить second Negative/Nan/Outside/Pending* в determinism. |
| T81 | iceman-16 #5 | minor | `.github/**` | Отложено: CI не может собрать мод без DLL игры; локальный build.ps1 - гейт (причина в отчёте). |
| T82 | iceman-16 #6 | nit | `docs/plans/roadmap.md` | Чиним: в `audit.md`/`Tech_*` размечаем авто/ручные проверки (частично уже есть). |

## Счёт

- Всего отчётов: 17 (8 iceman + 9 hy4-flash). В таблице учтены дубли (T14, T21, T31, T33, T53, T62, T71, T76).
- Отклонено как не дефект: T01, T48 (и T04/T35/T36/T55/T56/T66/T70/T75/T81 отложены с причиной).
- Blocker: 1 (T05). Major: 15 (T06, T07, T11, T17, T29, T41, T45, T49, T50, T51, T60, T65, T77, T78, T79; плюс major-части T31/T53 в составе minor/major групп) - все в плане правок.
