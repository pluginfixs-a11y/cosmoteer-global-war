# H1: готовность runtime / материализации / адаптера / планировщика к этапу 7

Дата: 27.12.2026. HEAD `c558c7b`, дерево чистое. Read-only, сборка / тесты / SimHarness не запускались.
Факты только из исходников и документов с `path:line`. Пути ниже относительно `D:\work\cosmoteer-global-war`.

## Scope

Проверено:

- `src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs` (весь, 1387 строк)
- `src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs` (весь, 347 строк)
- `src\GlobalWar.Core\Strategy\StrategyMaterializationPlanner.cs` (весь, 232 строки)
- `src\GlobalWar.Core\Strategy\StrategyLifecycleRules.cs` (весь, 79 строк)
- `src\GlobalWar.Core\Strategy\StrategyRecords.cs`, `StrategyFactions.cs`, `StrategySim.cs` (Tick / TickFleets / TickConvoys / TickContacts / NotifyShipLost / IsPinned), `War\WarState.cs` (ConvertToPirates), `Factions\FactionModel.cs` (PlayerIndexFor)
- `src\CosmoteerGlobalWar\GlobalWarModeManager.cs` (конструкторы, PrepareStrategySaveCache, OnGameStarting, Update), `World\WorldAnchors.cs`, `BoostPatches.cs:190-196`, `Radar\RadarRuntime.cs:918-923`
- `tests\GlobalWar.Tests\StrategyLifecycleTests.cs`, `StrategyTests.cs:880-1018`, `GlobalWarStateTests.cs:404-488`
- `docs\Tech_Sim.md` (§3-§5, §8, §10-§12), `specs\012-stage6\plan.md`, `specs\012-stage6\audit.md`, `specs\012-stage6\reports\013\013-02-runtime.md`
- Декомпилированный ванильный код: `D:\Temp\decomp\cosmoteer\Cosmoteer.Ships\Ship.cs:535-542,1370-1385`, `Cosmoteer.Simulation\SimShipsManager.cs:390-492`

Задача этапа 7 (по `AGENTS.md`, `specs\012-stage6\plan.md:165-167`): массовая материализация флотов / станций / конвоев рядом с игроком, реальные бои, переключение зон реально / абстрактно без потери состояния, физическая охота на игрока.

## Находки

### [blocker] B1. Бюджет StateBytes 2 МБ стирает полное состояние записей рядом с игроком, при возврате корабль воскресает по чертежу

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:27` (`StateBytesBudgetBytes = 2_000_000`), `:24` (`StateRetentionMeters = 100_000`), `:405-409`, `:1232-1275`, `:1311-1361` (`ClearBytes` обнуляет `StateBytes` и `StateBytesVersion`). `src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:238-253` (нет `StateBytes` → `LoadFullShip(..., initializeToMax: true)`), `StrategyRuntime.cs:601-605` (после blueprint-спавна `CaptureSummary` перезаписывает сводку свежим полным кораблём).

Риск: один Large-флот (16 кораблей) даёт 1 496 588 base64-символов (`docs\Tech_Sim.md:76`, F11; F6 с тем же числом на `:47`); при двух таких флотах в пределах 100 км от якоря второй вызывает `reason=cap` (`:1257-1274`) и полностью стирает снапшот первого (`reason=far` на `:1241` срабатывает только дальше 100 км). В игре это уже наблюдалось: `F13 restored=0` после prune по лимиту (`docs\Tech_Sim.md:76`). В этапе 7 с массовыми флотами рядом с игроком и реальными повреждениями это систематическая потеря HP / экипажа / груза / повреждений по частям при каждом выходе и возврате в зону, то есть прямое нарушение «без потери состояния».

Фикс: пересмотреть бюджет и политику вытеснения с владельцем (увеличение лимита упирается в потолок `StateJson <= 4 МБ`, `StrategyRuntime.cs:25-27`), либо хранить снапшоты вне `StateJson`, либо при blueprint-fallback масштабировать повреждения по сохранённой сводке `HealthFraction/Crew/ресурсы` с явным логом, а не спавнить полный корабль.

### [blocker] B2. Результаты реальных боёв и движение материализованных юнитов не попадают в `StrategyState`; `BattlePendingReal` тупиковый

`src\GlobalWar.Core\Strategy\StrategySim.cs:639-666` (контакт с `IsPinned` или в 30 км от якоря → только `BattlePendingReal` и `continue`, автобой не вызывается), `:199-202` и `:328-331` (`TickFleets` / `TickConvoys` полностью пропускают `IsPinned`, то есть нет движения, приказов, снабжения, погрузки / разгрузки). `src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:187` (`new StrategyTickContext { World, PlayerAnchors }`, нет `PlayerAssets`), `:185,635-664` (`SyncLivePositions` каждый кадр записывает позиции живых кораблей в `ShipRecord` и `Fleet`/`Convoy`, но приказов живым кораблям не выдаёт), `:1122-1193` (`SyncRegistry` при гибели / junk вызывает только `NotifyShipLost`), `:212-235` (`RefreshLiveSummaries` вызывается только из `RebuildCache` перед сохранением).

Риск: позиции материализованных юнитов в `StrategyState` актуальны, но при реальном бое двух материализованных флотов единственное изменение боёвки в стратегии - полноценная гибель корабля (`NotifyShipLost`); повреждения живых кораблей не видны тику стратегии до дематериализации или сохранения, `BattleResolved` / `TerritoryState.OnBattle` / `WarSystem.RecordBattle` не вызываются, контроль секторов и статистика войны не двигаются. Материализованные флоты и конвои не получают приказов / движения от стратегии: они замерли на месте до выхода за 35 км. Это центральная недоделка, в которую этап 7 упрётся сразу.

Фикс: реализовать в runtime мост реального боя (агрегировать исход и потери, вызывать `WarSystem.RecordBattle` / `TerritoryState.OnBattle` / `AutoBattle`-совместимую обработку, синхронизировать `HealthFraction/Crew/ресурсы` из живых кораблей на каждом тике), заполнять `ctx.PlayerAssets`, и либо дать `Pinned`-юнитам реальные приказы / движение, либо явно зафиксировать, что реальные бои идут только между неподвижными зонами.

### [major] M1. Одна целая запись за проход 0.25 sim-с при неограниченной дематериализации за проход

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:28` (`PassIntervalSimSeconds = 0.25`), `:202-207` (не более одного `RunPass` за кадр), `:367-376` (весь `plan.ToDematerialize`), `:377-404` (только `plan.ToMaterialize[0]`). `src\GlobalWar.Core\Strategy\StrategyMaterializationPlanner.cs:191-199` возвращает полный список кандидатов.

Риск: при входе в 30 км N флотов / конвоев полная материализация займёт не менее N × 0.25 sim-с без учёта времени спавна (замер Large 16 кораблей 1.6-2.3 с, `docs\Tech_Sim.md:71,105`), а дематериализация десятков записей при смене якоря или на x4 выполняется одним кадром. В этапе 7 это означает многосекундное ожидание появления вражеских флотов и просадки кадра при вытеснении.

Фикс: ограничить число дематериализаций за проход budget-ом по времени / числу кораблей и ввести порционную материализацию с явным учётом целостности записи (решение владельца по пожеланию «флот не за один кадр», `AGENTS.md`).

### [major] M2. Один `try/catch` на весь `RunPass`, нет изоляции и backoff на отдельную запись

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:310-415`, `:411-414` (один `LogOnce` на весь проход), `:583-596` (откат созданных кораблей без `try/catch`), `:799-803` (`Sim.Ships.Remove` без `try/catch`), `:764-770` (backoff `_failedDematerializations` ставится только при ошибке `EncodeShipState`). Ванильный `SimShipsManager.Remove` бросает `InvalidOperationException`, если `ship.Root != Sim` (`D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation\SimShipsManager.cs:456-459`).

Риск: в этапе 7 при реальных боях и массовой смене зон одна упавшая дематериализация / откат прерывает все остальные демат и единственную материализацию этого прохода и повторяется каждые 0.25 sim-с бесконечно, голодя остальные флоты.

Фикс: обернуть каждую запись в отдельный `try/catch`, ставить транзитный backoff по ключу на любой непостоянной ошибке, защитить откат созданных кораблей.

### [major] M3. Расхождение в выборе «ведущего» корабля сдвигает `Fleet.Position` / `Convoy.Position` при загрузке и смене зоны

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:613,696` (`IsLead = i == 0` по индексу в `spawned`/`ships`), `:1013-1026` (`AdoptExisting`: `isLead = !HasLeadBinding(fleet, convoy)`, порядок обхода `game.Sim.Ships`), `:658-662` (`SyncLivePositions` пишет позицию юнита из `binding.IsLead`), `:792-795,808-832` (`DematerializeRecord` пишет `unitPosition` из первого живого корабля в порядке `ships`), `src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:187-195` (индекс 0 держится ровно на `basePos`, остальные смещены на 250-700 м, до клампа `:196-202`).

Риск: после адопции неполной записи позиция юнита ведёт корабль-последователь со смещением 250-700 м, а при дематериализации прыгает к `ships[0]`. Каждый цикл реально / абстрактно добавляет скачок позиции, влияющий на дистанцию контактов, хэш-сетку 8 км и `PruneStateBytes`.

Фикс: один детерминированный источник lead (`ships[0]`, иначе минимальный живой Id) для `AdoptExisting`, `SyncLivePositions`, `DematerializeRecord`, `PromoteLead` и `NormalizeLiveRecord`.

### [major] M5. Адопция только при `loaded == true` и только по тегу, без проверки принадлежности

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:139-142` (`if (loaded) AdoptExisting(...)`), `:907-1051` (идентификация только по `globalwar.strat.<id>` через `StrategyAdapter.cs:28-43`, нет сверки `Metadata.PlayerIndex` / фракции). `GlobalWarModeManager.cs:304` передаёт `loaded`.

Риск: если этап 7 пересоздаёт игровой runtime / зону с `loaded: false`, но тегированные корабли уже есть в `Sim.Ships`, адопция не запустится и `MaterializeRecord` создаст дубли с теми же тегами; следующий `AdoptExisting` удалит один из дублей как `stale`, теряя состояние. Отдельно: при капитуляции `WarState.ConvertToPirates` намеренно пропускает `IsPinned`-записи (`src\GlobalWar.Core\War\WarState.cs:306-311,334-337`), поэтому рассинхрона фракции там нет; риск остаётся только для гипотетического захвата материализованного корабля в реальном бою, где тег не снимается и корабль остаётся привязанным к старой записи при сменившемся `PlayerIndex`.

Фикс: запускать адопцию при любом входе в мир, где в `Sim.Ships` возможны наши теги (или явно вызывать `AdoptExisting` из кода этапа 7), и при адопции / синхронизации сверять владельца с `record.FactionId`.

### [major] M6. Нет пути материализации станций, ключи записей жёстко бинарны

`src\GlobalWar.Core\Strategy\StrategyMaterializationPlanner.cs:8-12` (`Fleet = 0, Convoy = 1`), `:218-221` (`Key`). `src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:310-363` (обход только `Fleets`/`Convoys`), `:1277-1289`, `:1311-1353` (`ClearBytes`: `if Fleet ... else Convoy`), `:430-433` (`RecordIdText`), `:1363-1366` (`RecordLabel`), `src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:285-346` (`FindShipRecord` / `TryFindOwnerKey` только по флотам и конвоям), `src\GlobalWar.Core\Strategy\StrategyLifecycleRules.cs:6-12,32-38` (действия только над списком кораблей).

Риск: этап 7 требует физических станций / верфей, юнитов добывающих компаний и наёмников. Добавление `StrategyRecordKind.Station = 2` без ревизии `ClearBytes` / `RecordLabel` / `RecordIdText` молча отправит станционные ключи в ветку `Convoys` и перетрёт / не найдёт нужные записи.

Фикс: перед расширением enum заменить бинарные `if/else` на явный `switch` по всем `StrategyRecordKind` и одновременно расширить planner, runtime, adapter и правила жизненного цикла.

### [minor] n1. Постоянная ошибка `decode failed` не имеет самовосстановления без внешнего события

`src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:224-230` (`error = "decode failed: ..."`), `src\GlobalWar.Core\Strategy\StrategyLifecycleRules.cs:41-49` (постоянный сбой), `src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:417-428` (`CanRetryMaterialization` исключает ключ), `:1232-1275,1311-1361` (сброс `StateBytes` только при `dist > 100 km` или превышении 2 МБ). Ключ сбрасывается также при загрузке / откате времени (`:85,:177`), гибели корабля записи (`:1182`) и `ClearBytes` (`:1358`). Если игрок остаётся в пределах 100 км, суммарный бюджет не превышен и ни одно из этих событий не происходит, флот с битой v2-снапшотом никогда не появится в мире. Фикс: при `decode failed` очищать `StateBytes`/версию и разрешать один явный fallback на чертёж с логом.

### [minor] n2. `PlayerAssets` и `RecordPlayerAction` не заполняются из адаптера

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:187` создаёт `StrategyTickContext` только с `World` и `PlayerAnchors`; вызовов `StrategySim.RecordPlayerAction` в `src\CosmoteerGlobalWar` нет (`StrategySim.cs:944`). Следствие: О-10 `HuntPlayer` (`StrategicAI.cs:124-151`) и реакция на действия игрока в реальной игре не срабатывают. Это отложено в этап 7 (`specs\012-stage6\plan.md:46,87`), но является обязательным пунктом приёмки этапа 7.

### [minor] n3. Проверка roundtrip одноразовая

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:60` (`_roundtripChecked`), `:559-581`: проверяется только первый успешно восстановленный корабль, после чего флаг остаётся `true`. При массовых восстановлениях этапа 7 с разными чертежами и повреждениями регресс декода / `CaptureSummary` не будет замечен. Фикс: логировать каждое расхождение с ограничением по частоте, а не выключать проверку после первого успеха.

### [minor] n4. `Bind` не сбрасывает связки и карты ошибок (латентно, на HEAD невоспроизводимо)

`src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:73-78`: `Bind` чистит только `_shipsByRecordId` и `_initialized`, тогда как `OnGameStarting` (`:80-94`) чистит `_bindings`, `_failedMaterializations`, `_failedDematerializations`, `_anchors`, таймеры и счётчики. На HEAD `Bind` вызывается только из конструкторов `GlobalWarGameModeManager` (`:45,:58,:99`) на только что созданном `StrategyRuntime`, а `OnGameStarting` (`:304`) всегда выполняет полный сброс, поэтому на текущем коде дефект не проявляется.

Риск: если этап 7 добавит перепривязку существующего runtime к другому миру / сейву / кооп-снапшоту без `OnGameStarting`, в `_bindings` останутся мёртвые `ShipRecord/FleetRecord`, которые продолжат писать `IsPinned` и позиции в старые объекты.

Фикс: вынести полный сброс в общий `ResetRuntime()` и вызывать его и из `Bind`, и из `OnGameStarting`.

## Отклонённые гипотезы (проверкой не подтверждены)

- `FactionId` из валидного сейва не может дать `PlayerIndex = -1`: `src\CosmoteerGlobalWar\GlobalWarState.cs:218,245,271,354` проверяет `FactionModel.IsKnown`, а `src\GlobalWar.Core\Factions\FactionModel.cs:139-142` использует тот же `ById.ContainsKey`, что и `PlayerIndexFor` (`:154-161`). Ссылка в `specs\012-stage6\reports\README.md:18` устарела.
- Сжатие строя у границы 0.9R пренебрежимо: `maxR >= 90_000` (`GlobalWarState.cs:58`, `StrategyInitializer.cs:21`), смещения <=700 м, то есть `k >= 0.992` (<0.8 % сжатия на минимальном пресете), при `basePos <= maxRadius` кламп индекса 0 не срабатывает (`StrategyAdapter.cs:187-202`).

## Что проверено

- Все четыре целевых файла целиком, плюс смежные Core-файлы, перечисленные в Scope.
- Сверка с исправлениями 013 (`specs\012-stage6\reports\013\013-02-runtime.md`): ghost pinned, mixed registry, устаревшие summary, пустые якоря, `decode failed`, demat-backoff, prune-throttle в текущем коде присутствуют. Новые находки выше не дублируют закрытые.
- Покрытие тестами (`StrategyLifecycleTests.cs`, `StrategyTests.cs:880-1018`) и замеры / игровые улики в `docs\Tech_Sim.md` для обоснования B1 и M1.
- Сигнатуры ванильных `Ship.ExistsInSim`, `Ship.IsJunk`, `SimShipsManager.Add/Remove` по декомпиляции.

## Что не проверено

- Работа кода в живой игре / сборке: по заданию не запускались ни сборка, ни тесты, ни `SimHarness`, ни игровой профиль. Оценка CPU-времени B1/M1/M2 опирается на замеры `docs\Tech_Sim.md:71,76,105`, а не на новый прогон.
- Поведение `MPUpdateShipInput` / редактора корабля в части сохранения `Ship.Tags` на живом корабле игрока (риск потери тега из M5 не подтверждён исходником мода; требуется игровой прогон).
- Сценарий распада / гибели материализованного корабля в реальном бою и «настоящий» `STRAT shiplost reason=junk` (`AGENTS.md` помечает как не проверено в игре).
- Взаимодействие с `RadarRuntime` и `WarMapGui` при массовой материализации: их области покрыты отдельными отчётами H3 / I3 / I4.
- Точное поведение `App.ObjectBitsSerializer.Write/Read` на повреждённом / partially disposed корабле в этапе 7 (требуется игровой прогон).
