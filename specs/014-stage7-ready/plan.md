# План 014: готовность этапа 6 к переходу на этап 7 (правки по 12 отчётам багхантеров)

Статус: выполнен 27.12.2026 (T1-T9; 339/339 тестов, `build.ps1` зелёный, 50 ч `stateHash=c1a4316cee152963` DoD выполнен, `--records 1000` в бюджете, смоук `.test-run` без ошибок, `install-mod.ps1` в профиль владельца; ревью deepseek 2 раунда: blocker/major закрыты, отложенное - §6 и `specs/012-stage6/audit.md` «Итерация 014»; по ревью `IsCritical`/`IsPendingPair` разведены).

Дата: 27.12.2026. HEAD на начало: `c558c7b` (чистое дерево). Основание — слова владельца дословно: «окей. я хочу убедится что переход к 7 этапу будет без проблем. пусти 10+ багхантеров, половина на hy4.1 flash (не дипсик), другая половина на iceman. требования к багхантерам прежние.» (27.12.2026 18:01), затем «работай по ним» (27.12.2026 18:47). Материал — 12 отчётов багхантеров в `specs/012-stage6/reports/014-stage7-ready/` (6 на `opencode-go/hy4-flash`, 6 на `opencode-go/iceman-contributor-free`, все read-only, факты сверены по исходникам).

## 1. Цель и границы

- Цель: убрать дефекты фундамента этапа 6, которые ломают переход к этапу 7 (контракт реального боя, инварианты runtime, LOD астероидов, сейв v4, ИИ/война, радар, карта), и закрыть тестовые дыры, чтобы этап 7 стартовал с надёжной базы.
- Не входит (осознанно отложено в §6 с причиной): реализация самого этапа 7 (7.0/G2 артефакты `Tech_Grid.md`/`Tech_Combat.md`, ИИ флотов и приказы, Q113-разгон ИИ, жар солнца, оружие x4, материализация станций и giant, частичная материализация, перф-архитектура радара/карты/сейва, кооп), а также перечисленное в §6.
- Не ломать: детерминизм и roundtrip, формат сейва v4 (схему не поднимаем), старые сейвы (v3 мигрирует, v4 грузится), DoD 50 ч (смены контроля >=10, станции built/destroyed >=1/>=1, капитуляция не раньше 10 ч, invariants=0), 326+ тестов.

## 2. Задачи

### T1. Core: контракт реального боя и pending-пары (H1-B2, H2-B2, H2-M1..M4, H2-m1/m2)
Файлы: `src/GlobalWar.Core/Strategy/StrategySim.cs`, `StrategyEventText.cs`, `StrategyRecords.cs`, `mod/strings/ru.rules`, `mod/strings/en.rules`, тесты `StrategyTests.cs`, `StrategyEventTextTests.cs`.
- Публичные `TryParsePairKey(string, out kindA, out idA, out kindB, out idB)` и `PairKeyFor(kindA, idA, kindB, idB)` с каноническим порядком полных ключей (`string.CompareOrdinal(ka, kb)` — как приватный `PairKey`, `C` раньше `F`, `F10` раньше `F2`).
- `ResolveRealBattle(state, world, kindA, idA, kindB, idB, winnerFaction, tick, lostA, lostB)`: возвращает `bool`. Guards (без мутации состояния и `false`): null-аргументы, неизвестный вид записи, отрицательные id/tick/lostA/lostB, нет любого из двух юнитов (оба обязаны существовать), фракции участников совпадают, `winnerFaction` не совпадает с фракцией ни одного участника. Контракт порядка с потерями (H2-M1/M4): `lostA/lostB` — только информационные числа для события; `ShipRecord`-потери применяет вызывающий через `NotifyShipLost` **после** `ResolveRealBattle` (пока оба юнита ещё существуют; при гибели последнего корабля `NotifyShipLost` сам удалит юнит и пару). Успех: `NextBattleTick = tick + RealBattleCooldownTicks` (новый const 120) обоим участникам; удаляет каноническую пару из `PendingPairs` с сортировкой `OrderBy(...StringComparer.Ordinal)`; пишет событие `StrategyEventKind.RealBattleResolved = 15` (summary `real-battle tick=.. winner=F lostA=n lostB=m`); вызывает `TerritoryState.OnBattle`, `WarSystem.RecordBattle`; `RetreatIfBroken` для проигравшего (и победителя) по текущим `AutoBattle.RawStrength` их кораблей. `NotifyShipLost` остаётся единственным источником гибели кораблей (H2-M1).
- `BattlePendingReal` summary дополняется `pair=<pairKey>` (H2-M2).
- `StrategyEventText`: `RealBattleResolved` форматируется токенами `winner=/lostA=/lostB=` (как `BattleResolved`), но с отдельными строками `EventRealBattleResolved` в ru/en без слова «Автобой» (H2-M3); тест всех видов событий через реальные шаблоны.
- `RetreatIfBroken` (I1 minor): очищает `TargetStationId`, `HuntPlayer`, `LastOrderTick` при уходе в Retreat.
- `NotifyShipLost` использует переданный `tick` для событий (`AddEventAt`) — тест `NotifyShipLost_CleansPendingPairs_AndUsesStateTick` обновляется осознанно (H2-m1).
- Тесты: parse/canonical/невалидные ключи, `ResolveRealBattle` успех (pending снят, кулдаун, событие `RealBattleResolved`, территория/война/отход при слабом проигравшем), guards (нет юнита, чужой winner, отрицательный tick/lost), `BattlePendingReal` summary содержит `pair=`.

### T2. Core: ИИ и война (I1 major/minor)
Файлы: `src/GlobalWar.Core/AI/StrategicAI.cs`, `Strategy/StrategySim.cs`, `War/WarState.cs`, тесты `StrategicAITests.cs`, `WarTests.cs`.
- `TickFleets`: при прибытии `HuntPlayer`-флота к цели охота снимается (`HuntPlayer=false`, `State=Patrol`, `TargetPosition=null`, `LastOrderTick=0`), чтобы флот не парковался навсегда (I1-1).
- `WarSystem.ConvertToPirates`: у pinned-флотов проигравшей коалиции сбрасываются боевые приказы (`State=Patrol`, `TargetPosition=null`, `TargetStationId=0`, `HuntPlayer=false`, `LastOrderTick=0`) без смены фракции/кораблей (сохранение прогресса игрока, О-8) (I1-2).
- `StrategicAI.FindNearestFleet`: не отдаёт под оборону флот, уже ведущий осаду станции (`State==Attack && TargetStationId!=0 && !HuntPlayer`); для `allowHuntingPlayer=true` паттерн «сначала флоты без осады, затем (если совсем нет) осаждающие» — чтобы `PlayerThreat` не терял реакцию на игрока, но и не срывал осаду при наличии свободных (I1-3). Существующие 6 тестов `StrategicAITests` при fallback остаются зелёными (проверено ревьюером: тесты `:128-178,227-250` получают осаждающий флот по fallback, `:107-125` — Patrol-флот); если какой-то всё же упадёт — обновить осознанно с комментарием.
- Тесты: прибытие охотника, капитуляция с pinned-охотником, осада не перехватывается обороной и `PlayerThreat` при наличии свободного флота.

### T3. Runtime: инварианты материализации и планера (I2 major/minor, H1-M2/M3/M5/M6, H2-B1)
Файлы: `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs`, `StrategyAdapter.cs`, `src/GlobalWar.Core/Strategy/StrategyMaterializationPlanner.cs`, тесты `StrategyTests.cs`/`StrategyLifecycleTests.cs`.
- Ghost-pinned: перед сбором записей в `RunPass` записи с `IsPinned=true` без живого маппинга теряют pin (`ClearNonLivePins`), чтобы планер их видел (I2-1).
- Preflight `MaterializeRecord`: собрать id мёртвых живых маппингов в список, выйти из цикла; после цикла вызвать `StrategySim.NotifyShipLost` по каждому (не Fresh-спавн по чертежу) и вернуть `false` с отдельным reason, который `RunPass` не заносит в `_failedMaterializations` (retry на следующем проходе 0.25 с, без 5-секундного backoff) (I2-2).
- Ghost-registry (`encoded.Count==0`): снимать и `_failedMaterializations`/`_failedDematerializations` по ключу (I2-3).
- permanent-fail записи не исключаются из входа планера, если запись pinned (иначе она не дематериализуется) (I2-4).
- Единый детерминированный lead: `AdoptExisting`, `DematerializeRecord`, `SyncLivePositions`, `PromoteLead` используют `ships[0]`, иначе минимальный живой `ShipRecord.Id` (H1-M3).
- `RunPass`: отдельный `try/catch` на каждую запись демат/мат с транзитным backoff по ключу; откат созданных кораблей под `try/catch`; если выбранная для материализации запись упала транзиентно — в этом же проходе пробовать следующую retryable-запись из плана (не голодать остальные) (H1-M2, goldfish minor).
- `Bind` и `OnGameStarting` используют общий полный сброс состояния runtime (H1-n4).
- H2-B1 (закрыть механизм): в `RunPass` записи, входящие в `PendingPairs` (парсинг через `TryParsePairKey`), помечаются `IsCritical=true`; проверка pending-пары идёт ДО `CanRetryMaterialization`, поэтому запись из pending-пары не выпадает из планера по backoff/permanent-fail (при permanent `decode failed` у critical-записи `StateBytes/Version` очищаются, failed-ключ снимается — один fallback на чертёж с логом). `MaterializationPlanner`: (а) `IsCritical` исключается из шага 1 (не дематериализуется вне 35 км, если в pending); (б) в шаге 2 не вытесняется; (в) в шаге 3 candidates с `IsCritical` идут первыми, допускаются к материализации вне enter-радиуса (контакт у края hysteresis) и не отсекаются по бюджету, но суммарное превышение бюджета critical-записями ограничено `CriticalOverBudgetShips = StrategyConstants.MinRealShipBudget` (100 кораблей); (г) ключи, попавшие в `ToMaterialize`, не попадают в `ToDematerialize` в том же плане. Тесты планера: critical вне радиуса и сверх бюджета попадает в `ToMaterialize`, неcritical — нет; critical вне 35 км не в `ToDematerialize`; потолок превышения соблюдается. Пока обе стороны не материализованы, `TickContacts` держит пару pending (текущее `anyPinned`), автобой не мутирует pinned-записи.
- `ClearBytes`/`RecordLabel`/`RecordIdText`/`RecordLabel` (`StrategyRuntime`) и `FindShipRecord`/`TryFindOwnerKey` (`StrategyAdapter`) — явный `switch` по `StrategyRecordKind` с ошибкой на неизвестный вид (H1-M6).
- `AdoptExisting` запускается при любом входе в мир с нашим runtime, если в `Sim.Ships` есть теги `globalwar.strat.*` (не только `loaded`) (H1-M5).

### T4. Мир: астероиды, LOD, старт (H3-B1, M1, M2, M4, m2)
Файлы: `src/GlobalWar.Core/World/AsteroidFieldLayout.cs`, `Strategy/StrategyInitializer.cs`, `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs`, `Strategy/StrategyAdapter.cs`, тесты `AsteroidFieldLayoutTests.cs`, `WorldGeneratorTests.cs`.
- `AsteroidFieldLayout`: `GiantSpawnRadiusMeters=160f` (ваниль megaroid 160 м); giant-слоты генерируются первыми с проверкой `OverlapsAny` между собой; обычные камни проверяют пересечение с уже принятыми giant; `TryFindNearbyRock`/`TryMatchTaggedRock` не отбрасывают giant (тест `:282-285` обновляется осознанно). Материализация giant в LOD остаётся этапу 7.6.
- `AsteroidFieldLod`: проверка занятости слота по ВСЕМ живым `sim.Ships` (не только локальным кораблям игрока) с дистанцией `WorldBoundingRadius + spec.SpawnRadiusMeters + ShipSafetyMarginMeters`; занятый слот пропускается до следующего тика (без force-snap на корабль); `AdoptExisting` не снапит камень в занятую другим кораблём точку.
- Уничтоженные камни (`!ship.ExistsInSim`) заносятся в `_destroyedRocks` (сбрасывается при смене seed/radius и при новом `OnGameStarting`/загрузке сейва того же мира, чтобы QuickLoad возвращал камень) и больше не спавнятся до сброса; в лог — счётчик.
- Сброс мира: активные камни удаляются из `sim.Ships` явно; `_initialized=true` только после успешной `AdoptExisting`.
- `StrategyAdapter.CreateShip`: перед `Ships.Add` проверить ближайшие астероиды-корабли в `game.Sim.Ships`; если точка спавна пересекает камень (`WorldBoundingRadius` корабля + астероида + запас), сдвинуть корабль по радиальной линии от камня/поля на безопасное расстояние (клампить в 0.9R) и залогировать; это закрывает материализацию NPC в уже существующие LOD-камни (H3-B1 со стороны адаптера).
- `StrategyInitializer`: пиратские базы ставятся за границей поля (`field.RadiusMeters + 1500..3500`), пиратские флоты остаются в полях (владелец: «в полях пусть часто обитают пираты») — пересечение с камнями закрывается проверкой LOD/адаптера; `SampleStationPosition` проверяет зазоры до тел (позиция не ближе `RadiusMeters + 3000` к центру тела), полей и станций и не возвращает «голый» fallback без проверки (до 128 попыток, затем ошибка/последняя проверенная точка по кругу).
- Тесты: giant-зазоры/радиус, пиратские базы вне полей, станции не на телах/полях.

### T5. Сейв: fail-closed сохранение и валидация (H5-1, H5-2, H5-4, H5-5)
Файлы: `src/CosmoteerGlobalWar/GlobalWarModeManager.cs`, `GlobalWarState.cs`, тесты `GlobalWarStateTests.cs`.
- `PrepareStrategySaveCache`: при любой ошибке `RebuildCache` писать `STRAT cache error` и пробрасывать исключение (сохранение не должно молча писать прошлый `StateJson`); убрать ветку «keep previous» (H5-1).
- `ValidateStrategy`: `int before = errors.Count` на входе, ранний выход только по `errors.Count > before` (H5-4); добавить проверки `Station.Kind` (`Enum.IsDefined`), `RadiusMeters` finite > 0, `LastProductionTick >= 0`, `Fleet.PatrolCenter` в пределах 0.9R/finite, `Sector.LastBattleTick >= 0`, `Ship.RotationRadians` finite, `Event.Summary != null`, позиции событий/новостей в пределах `R + HexRadiusMetersFor(R)` (валидные v4-сейвы: `SectorCaptured/Resettled` пишут центр сектора до 1.1R), `FactionA/FactionB` в допустимом множестве (0..5 или -1 для событий/новостей), `WarNews.Position`/фракции (H5-2); явный `null` в `StrategyEvent.Summary` отклоняется (H5-5); соответствие множества `(Q,R)` `strategy.Sectors` множеству `world.Sectors` (H5-2, goldfish).
- Тесты: каждое новое нарушение отклоняется (при чистом списке ошибок и при уже накопленной чужой ошибке), валидный v4-сейв и цепочка v1→v4 проходят.

### T6. Радар (I3 major/minor)
Файлы: `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs`, `src/GlobalWar.Core/Radar/RadarTypes.cs`/`RadarSystem.cs` (флаг), `tests/GlobalWar.Tests/RadarTests.cs`.
- Выбор `bestShip` предпочитает активный (не passive) источник: пассивный не перекрывает активный радар; при отсутствии активных — пассивный (I3-1).
- Прунинг `_scanCache`, `_modes`, `_passive`, `_recordPositions` по исчезнувшим ship/record ключам (в проходе prune `_shipEntities` и при обновлении `_farRecords`) (I3-2).
- Far-record entity (`Fleet`/`Convoy` без живого корабля) не является RWR-источником: новый флаг `RadarEntity.IsAbstract` (или эквивалент в Core, default false), `UpdateRwr` пропускает `IsAbstract`; `Active`/сигнал контактов не меняются (goldfish minor).
- Core-тесты: вражеская станция/вышка даёт RWR; своя станция (`IsObserverOwn=false`) не создаёт контакты/освещение; `IsAbstract` не даёт RWR.

### T7. Карта войны и инспектор (I4 major/minor)
Файлы: `src/GlobalWar.Core/World/MapSelectionInfo.cs`, `src/CosmoteerGlobalWar/Gui/WarMapGui.cs`, тесты `MapSelectionInfoTests.cs`.
- Владелец сектора вне 0/1 (модель пока допускает -1/0/1, но код палитры/классификации не должен считать «не 0» красным B): палитра цветов по фракции (0/1 как раньше, для 2..5 — цвет фракции из палитры карты, для -1 — нейтраль), `ClassifyStrategySector` считает Controlled для любого известного владельца >=0; модель `SectorState`/`ComputeOwner`/валидатор не меняем (goldfish: не расширяем модель в 014).
- Инспектор: `_inspectorDirty` сбрасывается только после успешной перестройки; исключение форматирования события не оставляет инспектор пустым (I4 minor).
- Тесты: `MapSelectionInfo` для синтетического `OwnerFactionId=2` (контролируемый сектор, владелец 2) и палитра/класс; существующий тест владельца 1 зелёный.

### T8. Режим/буст: мелкие закрытия (H6-2, H6-9)
Файлы: `src/CosmoteerGlobalWar/GlobalWarModeManager.cs`, `BoostManager.cs`.
- `AllowMPInput`: `MPNewShipInput` разрешается только вне мультиплеера (`NetManager == null || !IsMultiplayer`) — закрывает дыру «любой клиент спавнит корабль любой фракции» в MP без поломки SP-редактора (H6-2). `MPUpdateShipInput`/`MPUpdatePaintInput` — как раньше. `AllowStartNewShip` не переопределяем; MP-проверка — этап 13 (не проверено в 014, отметить).
- `BoostManager.Tick`: guard отката времени до присваивания `state.LastNow = now` (`now < state.LastNow` → сброс фазы в Idle с восстановлением поворота по текущей логике); `LIMIT SPEED>600` только для кораблей игрока или `LogOnce` (H6-9).

### T9. Тесты и SimHarness (I5 major)
Файлы: `tests/GlobalWar.SimHarness/Program.cs`, новые/обновлённые тесты `tests/GlobalWar.Tests/*.cs`.
- `SimHarness.Validate`: добавить проверки ссылок `HomeStationId`/`FromStationId`/`ToStationId`/`FieldId`, enum-валидность `FleetKind/State`, `ConvoyKind/State`, `ShipRole/Class`, известность фракций, глобальную уникальность `Ship.Id`, `StateTicks>=0`, `StateBytesVersion 0..2`, `War.WinnerFactionId`/счётчики/`LastNewsId`/`LastBattleTick`, полноту репутации 0..5, `Station.Health<=1`, `DestroyedAtTick<=state.Tick`, соответствие `(Q,R)` секторов `world.Sectors`.
- Тесты на новые возможности T1-T8 (пары, реальный бой, ИИ, layout, валидатор, радар, карта, planner critical).
- `pwsh -File scripts\build.ps1` зелёный (ожидается 340+ тестов); `SimHarness` 50 ч `--determinism` (DoD + новый хэш после правок ИИ/боя/старта; метрики сверить и записать); `--records 1000` 1 ч.

## 3. Порядок и зависимости

T1 (Core-контракт) → T2 (ИИ/война, использует `RetreatIfBroken`) → T3 (runtime, использует `TryParsePairKey`/`NotifyShipLost`) → T4 (мир/LOD) → T5 (сейв) → T6 (радар) → T7 (карта) → T8 (режим/буст) → T9 (тесты, сборка, прогоны).

## 4. Проверка

- `pwsh -File scripts\build.ps1`: 0 ошибок, все тесты зелёные.
- `dotnet run -c Release --project tests\GlobalWar.SimHarness -- --hours 50 --seed 123456789 --radius 425000 --determinism --report D:\Temp\gw_sim_50h_014.json`: `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`, DoD: смены контроля >=10, built/destroyed >=1/1, капитуляция `capitulationTick >= 36000`, `resettles >= 1`, `maxFullControlTicks <= 7200`.
- `--records 1000 --hours 1 --determinism`: `tickAvgMs <= 1`, `tickP99Ms <= 5`, хэш совпадает в двух прогонах.
- `reviewer` на `opencode-go/deepseek-v4.1-flash` (до 2 раундов) по диффу; после реализации — Goldfish drift-check на `opencode-go/hy4-flash` (чеклист плана против диффа).
- Смоук в игре `.test-run`: `PATCHES applied=18 failed=0`, `BOOT ok`, загрузка v4-сейва (после T5), `STRAT adopt`, ошибок 0; проверить в логе отсутствие `STATE load error`/`STRAT cache error`; логи LOD (`WORLD asteroids`), выбор радара и карта (T7) — по возможности визуально/по логу; MP 2 ПК и `_destroyedRocks` после QuickLoad — пометить «не проверено в игре» при невозможности.
- После — `install-mod.ps1` при закрытой игре, обновить хэши/размеры DLL в `AGENTS.md`, `docs/Tech_War.md`, `specs/012-stage6/audit.md` («Итерация 014»), `game-evidence.md`.

## 5. Риски и как их закрываем

- Изменение поведения ИИ/боя/старта (`StrategyInitializer` пиратские базы) меняет хэш 50 ч: DoD перепроверяется по цифрам, старые цифры документов обновляются осознанно.
- Новые проверки `ValidateStrategy` могут отклонить старые сейвы: прогон цепочки v1→v4, v4-фикстуры и загрузка сейва в игре; позиции событий проверяются по `R + hexRadius`.
- Правки `AsteroidFieldLayout` меняют раскладки полей (не в сейве, но тесты и LOD): тесты зазоров и LOD; проверить, что `WorldGenerator.Validate`/тесты полей зелёные.
- `ResolveRealBattle` в 014 не вызывается из runtime (мост реального боя — этап 7.1, §6): тесты фиксируют контракт, поведение 50 ч от него не зависит.
- Правки в сборке мода (T3/T4/T6/T7/T8) не компилируются `GlobalWar.Tests` (там только Core + 3 файла): обязательна сборка `build.ps1` (мод-проект) + смоук `.test-run`; чистые решения по возможности выносятся в Core с тестами.

## 6. Отложено (с причиной, фиксируется в `specs/012-stage6/audit.md`)

- H1-B1 (бюджет `StateBytes` 2 МБ стирает состояние записей и возрождает по чертежу): нужно решение владельца/проект хранения снапшотов вне `StateJson` или масштабирование blueprint-fallback по сводке; в этапе 7 — часть 7.1/7.2.
- H1-B2 (мост реального боя в runtime: вызов `ResolveRealBattle` из `SyncRegistry`, обновление сводок живых кораблей каждый стратегический тик, приказы pinned-флотам, O-9 `RecordPlayerAction`, `PlayerAssets` и `IsCritical` не только для CoalitionA): контракт `ResolveRealBattle` и Core API готовятся в T1, сам мост и сбор `PlayerAssets` — этап 7.1 (без реальных боёв его нечем проверить); `IsCritical` для CoalitionB — этап 7.1.
- H4-B1/M1..M5 (пошаговая материализация, пространственный радар, кэш карты, фоновая сериализация, массовые потери): архитектурные работы этапа 7.2/G2.
- H6-1 (API ИИ-разгона Q113) — этап 7.1; H6-3 (сериализация буста/сохранение щитов при `ZeroShields` — требует полей схемы v5 и контракта «буст не пересекает границу материализации») — этап 7.1/7.6 вместе с v5; H6-4 (явные Harmony `Priority` — определять при добавлении патчей этапа 7.6/7.1, сейчас конфликтов нет) — этап 7.6.
- Прочие находки не входят в 014 и разносятся так: H2-M8 (кооп), H2-m2/m3/m5, H3-m4/m5, H4-m1..m4, I3 observer faction=CoalitionA, H6-5..8 — следующая итерация/этап 7/13; I5-minor (детерминизм в pipeline, `--records` только perf-smoke) — этап 7.2.
- H3-M3 (материализация станций), H3-M2 (фактический LOD giant), H3-m1/m3/m5/m6: этапы 7.1/7.6/8.
- H1-M1 (бюджет дематериализаций за проход), H1-n1/n3, I2 мелкие, I4-minor (Radar в GUI настроек), I5 major 2/3 (прямые тесты wiring `StrategyRuntime` и контур материализации/реального боя в `SimHarness` — после появления реального боя в 7.1), I5-minor (маркировка balance-контрактов): следующая итерация/этап 7.
- H5-3 (новые поля `StrategyState` автоматически входят в MP integrity hash — разделить детерминированные/локальные поля при схеме v5), H5-6/H5-7/H5-8/H5-9/H5-10, H5-5 нормализация non-null вне v4: вместе с v5 на этапе 7/13.
- H6-2 `AllowStartNewShip` override и MP 2-ПК проверка: этап 13 (в 014 только закрыт `AllowMPInput` для `MPNewShipInput`).
- Дополнено по drift-check (отчёты 12 багхантеров, не вошло в 014): H2-M6 (pinned выключены из конфликтных тиков Core - снабжение/ремонт/отход/осада через мост реального боя, 7.1), H2-M7 (политика владельца pinned после капитуляции - 7.1/13), H2-m4 (`NotifyMotherShipLost` без вызывающих - 11c), H6-10 (Observer/DevShow - проверка SP на этапе 7, MP - 13), I1-minor (pinned-skip шире player-adopted - 7.1; пассивная оборона без перехвата - 7.1/7.6).
- I6 (7.0/G2 артефакты, ИИ флотов, жар солнца 30/10 км, оружие x4, giant-руда, пираты в полях у игрока) — объём этапа 7, не дефекты 014.
