# H2: стык абстрактного боя и реальных боёв этапа 7

Дата: 27.12.2026. Репозиторий `D:\work\cosmoteer-global-war`, HEAD `c558c7b`, дерево чистое.
Режим: read-only, сборка/тесты/SimHarness не запускались. Все факты из исходников и документов с `path:line`.

## Scope

Прочитано:
- Core: `src/GlobalWar.Core/Strategy/StrategySim.cs`, `AutoBattle.cs`, `StrategyProtocol.cs`, `StrategyRecords.cs`, `StrategyLifecycleRules.cs`, `StrategyMaterializationPlanner.cs`, `StrategyEventText.cs`, `StrategyHash.cs`, `StrategyTuning.cs`, `Territory/TerritoryState.cs`, `War/WarState.cs`, `Factions/FactionModel.cs`, `AI/StrategicAI.cs`.
- Мод: `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs`, `StrategyAdapter.cs`, `MPStrategyInputV1.cs`, `GlobalWarState.cs`, `GlobalWarSimModeManager.cs`.
- Документы и тесты: `docs/plans/roadmap.md` (этап 7), `docs/Tech_Sim.md`, `docs/Tech_War.md`, `specs/012-stage6/plan.md`, `requirements.md`, `mod/strings/{ru,en}.rules`, `tests/GlobalWar.Tests/StrategyTests.cs`, `GlobalWarStateTests.cs`, `WarTests.cs`, `StrategicAITests.cs`, `specs/012-stage6/reports/013/013-08-core-untested.md`.

## Контракт: что этап 7 должен сделать при реальном бое (pending pair -> resolved)

Единственное место, где сейчас рождаются `BattlePendingReal` и `PendingPairs` и разрешаются контакты: `StrategySim.TickContacts` (`StrategySim.cs:537-715`). Абстрактный путь при контакте двух враждебных (`WarSystem.IsHostile`, `WarState.cs:95-113`) юнитов в радиусе `ContactMeters=8000f` (`StrategySim.cs:26`) делает ровно 7 шагов:

1. `AutoBattle.Resolve(shipsA, factionA, shipsB, factionB, seed, tick, idA, idB)` меняет списки `Ships` (`StrategySim.cs:700`, `AutoBattle.cs:65-99,144-168`);
2. ставит `NextBattleTick = tick + BattleCooldownTicks (1800)` обоим юнитам (`StrategySim.cs:692,701-702`, `StrategySim.cs:52`);
3. `AddEvent(state, StrategyEventKind.BattleResolved, a.Faction, b.Faction, mid, result.Summary)` (`StrategySim.cs:703`), где summary содержит `winner=`, `lostA=`, `lostB=` (`AutoBattle.cs:94-97`), иначе `StrategyEventText.Format` подставит `?`/нейтрал (`StrategyEventText.cs:37-47`);
4. `TerritoryState.OnBattle(state, world, mid, tick, winnerFaction, loserFaction)` (`StrategySim.cs:705`, `TerritoryState.cs:180-199`);
5. `WarSystem.RecordBattle(state, tick, winnerFaction, loserFaction, mid, result.Summary)` (`StrategySim.cs:706`, `WarState.cs:190-199`);
6. `RetreatIfBroken` для обеих сторон (`StrategySim.cs:707-708,717-741`);
7. удаляет пару из `state.PendingPairs` и пересобирает отсортированный список (`StrategySim.cs:592,713-714`) в каноническом виде `PairKey` = `"F<id>:F<id>"` / `"C<id>:F<id>"` / `"C<id>:C<id>"` с лексикографическим порядком (`CompareOrdinal`, поэтому `C` всегда раньше `F`; `StrategySim.cs:1146-1151`, `GlobalWarState.cs:292`).

Гибель реального корабля идёт отдельно: `StrategyRuntime.SyncRegistry` (`StrategyRuntime.cs:1122-1193`) вызывает `StrategySim.NotifyShipLost` (`StrategySim.cs:958-999`), который убирает `ShipRecord`, пишет `ShipLost`, а при последнем корабле удаляет флот/конвой, чистит его пары через `RemovePendingForUnit` (`StrategySim.cs:1106-1120`) и пишет `FleetDestroyed`/`ConvoyRaided`.

Дополнительные точки входа для этапа 7: `StrategySim.RecordPlayerAction` (`StrategySim.cs:944-956`, репутация О-9 + контроль сектора) и `WarSystem.NotifyMotherShipLost` (`WarState.cs:202-221`, штраф -15% контроля, этап 11c). Публичного `ResolveRealBattle`/`ResolvePendingPair` в Core нет.

## Находки

### [blocker]

**H2-B1. Односторонний `Pinned` превращает контакт в неразрешимую пару.**
`StrategySim.cs:639-666`: `anyPinned = a.IsPinned || b.IsPinned`, затем `bool nearPlayer = anyPinned` и `if (nearPlayer) { pending.Add(pairKey); ... continue; }` => автобой запрещён, если материализована хотя бы одна сторона. При этом `StrategyRuntime.cs:335,356` помечает `IsCritical` только `CoalitionA`, а Planning вытесняет нерекритичные закреплённые записи при бюджете 200 кораблей (`StrategyMaterializationPlanner.cs:122-161`). Итог: закреплённый флот CoalitionA в радиусе 8 км от вытесненного (дематериализованного) врага не имеет ни реальных вражеских кораблей в симе, ни автобоя; пара висит в `PendingPairs` до расхождения, при расхождении/возврате снова эмитится `BattlePendingReal` (`StrategySim.cs:659-664`), вражеский флот неубиваем.
Риск: бесконечный pending и зависание боёв у игрока при заполненном бюджете материализации.
Фикс: требовать реальные корабли с обеих сторон (`bothPinned`) для подавления автобоя, либо принудительно материализовать обе стороны pending-пары до подавления автобоя с явным фоллбэком при нехватке бюджета; добавить Core-тест на контакт «pinned + unpinned».

**H2-B2. Нет безопасного публичного API `pending pair -> resolved`; единственный публичный резолвер опасен для `Pinned`.**
`PairKey` (`StrategySim.cs:1146-1151`) и `UnitRef` (`StrategySim.cs:527-535`) приватны; `state.PendingPairs` — открытый `List<string>` (`StrategyRecords.cs:192`). Единственный резолвер — `AutoBattle.Resolve` (`AutoBattle.cs:65-99`), который удаляет `ShipRecord` из `ships` (`AutoBattle.cs:144-168`). Если этап 7 вызовет его на списках материализованной записи, живые `Ship` останутся в `StrategyRuntime._shipsByRecordId`/`_bindings` (`StrategyRuntime.cs:48-49,606-615`), `DematerializeRecord` обходит только `ships` и не удалит их (`StrategyRuntime.cs:752-804`), а `SyncRegistry -> NotifyShipLost` вернёт `false` (`StrategySim.cs:958-999`): в симе останутся корабли с тегами `globalwar.strat.*` без записей, `ShipLost` не будет, при загрузке их уберёт `AdoptDecision.CleanupStale` (`StrategyRuntime.cs:981-984`, `StrategyLifecycleRules.cs:74-76`).
Риск: рассинхрон сима и стратегии, фантомные корабли, потеря событий гибели.
Фикс: добавить в Core публичный `TryParsePairKey` и `ResolveRealBattle(...)` (с проверкой обеих сторон, канонизацией пары, снятием pending, простановкой `NextBattleTick` и вызовом шагов 3-6), а реальные потери брать только из `SyncRegistry`/`NotifyShipLost`, не из `AutoBattle.Resolve` на `Pinned`.

### [major]

**H2-M1. Реальная гибель кораблей не замыкает результат боя в войне и территориях.**
`StrategyRuntime.SyncRegistry` (`StrategyRuntime.cs:1122-1193`) и `StrategySim.NotifyShipLost` (`StrategySim.cs:958-999`) пишут только `ShipLost`/`FleetDestroyed`/`ConvoyRaided` и чистят пары при гибели всей записи. В отличие от автобоя (`StrategySim.cs:691-709`), они не эмитят `BattleResolved`, не вызывают `TerritoryState.OnBattle`/`WarSystem.RecordBattle`, не ставят `NextBattleTick` и не вызывают `RetreatIfBroken`. Если в реальном бою обе стороны лишь потеряли часть кораблей, `PendingPairs` не чистится (`NotifyShipLost` трогает пары только при `Ships.Count == 0`, `StrategySim.cs:969-975,988-994`).
Риск: реальные победы не двигают контроль секторов, статистику/новости войны и счётчик капитуляции; при `nearPlayer` и снятии пары без простановки `NextBattleTick` `BattlePendingReal` повторяется каждый тик (см. H2-M4).
Фикс: контракт реального завершения боя обязан явно выполнить шаги 2-7 из раздела «Контракт» (с реальными потерями и победителем), а `NotifyShipLost` оставить только источником факта гибели корабля.

**H2-M2. `BattlePendingReal` нельзя однозначно смапить на `PendingPairs`.**
`StrategySim.cs:662-663`: summary `"battle-pending tick={0} a={1} b={2}"` пишет голые `a.Id`/`b.Id` без префикса `F`/`C`, тогда как ключи `PendingPairs` имеют вид `C10001:F1` (`PairKey` сортирует по `CompareOrdinal`, `C` раньше `F`; `StrategySim.cs:1146-1151`, `GlobalWarState.cs:292`), а id флотов и конвоев живут в отдельных пространствах имён (`StrategySim.cs:552-553`).
Риск: этап 7 и UI не могут по событию однозначно определить, какую пару разрешать (флот 5 против конвоя 5 неотличимы от флота 5 против флота 5).
Фикс: включить канонический `pair=<PairKey>` в summary `BattlePendingReal` и/или открыть `TryParsePairKey` в Core.

**H2-M3. Формат `BattleResolved` и локализация под автобой.**
`StrategyEventText.Format` (`StrategyEventText.cs:37-47`) парсит из summary `winner=`, `lostA=`, `lostB=` и подставляет их в шаблон `EventBattleResolved`, который в `mod/strings/ru.rules:128` = `"Автобой: победа ({0}), потери {1} и {2} (тик {3})"` и `mod/strings/en.rules:128` = `"Auto-battle: {0} wins, losses {1} and {2} (tick {3})"`; `EventBattlePendingReal` там же (`ru.rules:129`, `en.rules:129`).
Риск: при эмиссии обычного `BattleResolved` для реального боя без токенов GUI покажет `?`/нейтрал, а с токенами честно подпишет реальный бой как «Автобой».
Фикс: добавить отдельный `StrategyEventKind.RealBattleResolved` + ключи ru/en с нейтральной формулировкой, либо переименовать шаблон и зафиксировать парсерский контракт summary.

**H2-M4. Неписаный инвариант `PendingPairs` и повторные `BattlePendingReal`.**
Формат, уникальность, сортировка пар и сортировка списка строго проверяются при загрузке: `GlobalWarState.cs:275-295`, `PruneUnknownPendingPairs` (`GlobalWarState.cs:390-418`). При этом `nearPairs.Add(pairKey)` выполняется ДО проверки кулдауна (`StrategySim.cs:629` против `630-635`), а `pending` инициализируется из `state.PendingPairs` (`StrategySim.cs:592`) и `pending.Add` подавляет дубль события только пока пара остаётся в `state.PendingPairs` (`StrategySim.cs:659-664`).
Риск: (а) любая мутация `PendingPairs` этапом 7 без сортировки/дедупа ломает валидацию сейва; (б) при `nearPlayer` (`anyPinned` или якорь игрока в радиусе материализации, `StrategySim.cs:644-657`), если этап 7 удаляет пару при начале реального боя и не проставляет `NextBattleTick` обоим юнитам, следующий `StrategySim.Tick` эмитит `BattlePendingReal` повторно каждый тик и может повторно запускать реальный бой; для unpinned-пары вдали от якоря ветка `pending.Remove` (`StrategySim.cs:667`) события не эмитит.
Фикс: инкапсулировать добавление/удаление/парсинг пар в Core-хелперах, которые гарантируют канонический порядок; при завершении реального боя всегда удалять пару И ставить `NextBattleTick` (короткий кулдаун реального боя, не обязательно 1800 с, чтобы не блокировать повторное вступление в бой на 30 мин).

**H2-M5. `PlayerAssets` и `RecordPlayerAction` не подключены к игровому адаптеру.**
`StrategyRuntime.Update` создаёт `StrategyTickContext { World, PlayerAnchors }` (`StrategyRuntime.cs:187`), не заполняя `PlayerAssets` (`StrategySim.cs:19-20`, `PlayerAssetInfo` в `StrategyTuning.cs:5-10`), поэтому проверка О-10 в `StrategicAI.cs:124-167` (`HuntPlayer`, `PlayerThreat`) в игре NEVER срабатывает; это зафиксировано как работа этапа 7 (`specs/012-stage6/plan.md:46`, `docs/Tech_War.md:22,86`). `StrategySim.RecordPlayerAction` (`StrategySim.cs:944-956`) не имеет ни одного вызывающего в `src/` (только тесты), поэтому реальные действия игрока не меняют репутацию и контроль (О-9).
Риск: охота на игрока и награды/репутация за реальные бои отсутствуют после включения реальных боёв.
Фикс: в этапе 7 собирать `PlayerAssets` из локальных кораблей/станций игрока и вызывать `RecordPlayerAction` с известной фракцией 0..5 (`FactionModel.ApplyPlayerAction` бросает на неизвестной: `FactionModel.cs:305-308`), передавая `state.Tick` (иначе `AddEventAt`/`AddNewsAt` получат другой тик, чем `state.Tick`).

**H2-M6. Закреплённые юниты выключены из конфликтных тиков Core.**
`TickFleets` (`StrategySim.cs:199`), `TickConvoys` (`StrategySim.cs:328`) и `TickStationSieges` (`StrategySim.cs:759`) пропускают `IsPinned(...)`, а `RetreatIfBroken` вызывается только после автобоя (`StrategySim.cs:707-708`). Позиция записи следует за живым флагманом через `SyncLivePositions` (`StrategyRuntime.cs:635-664`), но снабжение/ремонт/отход (`StrategySim.cs:283-317`) и осада станций для материализованных юнитов не выполняются.
Риск: после реального боя выживший закреплённый флот не уходит в отход, не восстанавливается по Core-правилам и не осаждает станцию; «бой идёт сам» этапа 7 (`docs/plans/roadmap.md:178`) не работает через Core без отдельной обработки.
Фикс: явно разделить ответственность: для закреплённых записей этап 7 управляет `FleetState.Retreat`/`TargetPosition`/осадой и обновлением сводок, либо Core применяет отход/снабжение к закреплённым записям на summaries живых кораблей.

**H2-M7. Капитуляция и закреплённые записи: неопределённость владельца в реальном бою.**
`WarSystem.ConvertToPirates` полностью пропускает закреплённые флоты и конвои (`WarState.cs:303-349`: флоты `308-311`, конвои `334-337`), оставляя у проигравшей коалиции старый `FactionId` (это осознанная защита кораблей игрока, комментарий `WarState.cs:306-307`). При этом `StrategyAdapter.CreateShip` выставляет живым кораблям `PlayerIndex` из `record.FactionId` (`StrategyAdapter.cs:254-259`), а `GlobalWarSimModeManager.AreEnemies` и `WarSystem.IsHostile` после капитуляции запрещают бой A/B (`GlobalWarSimModeManager.cs:34-47`, `WarState.cs:95-113`), из-за чего `TickContacts` убирает их pending-пары (`StrategySim.cs:620,713`).
Риск: закреплённые остатки проигравшего остаются в записях/логах/радаре старой фракцией, не воюют с победителем, но остаются враждебны пиратам; при дематериализации/повторной материализации владелец живых кораблей берётся из неизменённой записи, тогда как незакреплённые собратья стали пиратами. Не определено, кого реальный бой считает «проигравшим» и чьи репутация/контроль меняются.
Фикс: зафиксировать политику post-capitulation для pinned (перемаркировать фракцию с сохранением прогресса игрока или явно объявить исключение), сделать `WarSystem.IsHostile` единственным источником вражды для реальных боёв, запретить эмиссию `BattleResolved`/наград по парам A/B после капитуляции.

**H2-M8. Контракт не готов к кооп-реальным боям (этап 13).**
`MPStrategyInputV1.Execute` только логирует `"STRAT mp contract only"` (`MPStrategyInputV1.cs:40-52`), `StrategyRuntime` отключает стратегический слой при `IsMultiplayer` (`StrategyRuntime.cs:112-122,153-157`), `StrategyProtocol` определяет только `Snapshot/Delta/Ack/Reject` и `StrategyEntityKind { Fleet, Convoy, Station, Sector, Event }` (`StrategyProtocol.cs:8-30`) без типа для `PendingPair`/`BattleResult`/`ShipLost`.
Риск: реальные бои этапа 7 будут только SP (что соответствует `docs/plans/roadmap.md:178`: «в одиночке; кооп — Этап 13»), но для коопа контракт придётся расширять.
Фикс: либо явно зафиксировать этап 7 как SP-only в плане, либо заложить в `StrategyProtocol` версионирование результата реального боя до старта этапа 13.

### [minor]

**H2-m1. `NotifyShipLost` игнорирует параметр `tick`.**
`StrategySim.cs:958,967-968,986-987`: событие и summary используют `state.Tick`/`AddEvent`, а не переданный `tick`; зафиксировано тестом `NotifyShipLost_CleansPendingPairs_AndUsesStateTick` (`tests/GlobalWar.Tests/StrategyTests.cs:656-670`) и `docs/Tech_Sim.md` §13. Риск: вызов из этапа 7 с тиком реального боя даст смешанные метки времени. Фикс: `AddEventAt(state, tick, ...)` или убрать параметр.

**H2-m2. Junk с тегом при загрузке не порождает `NotifyShipLost`, возможна «реинкарнация» записи.**
`AdoptExisting` при `AdoptDecision.StripTagAndKeep` снимает тег с обломка и делает `continue` (`StrategyRuntime.cs:931-975`, `StrategyLifecycleRules.cs:63-78`), не вызывая `NotifyShipLost`. Если в сейве осталась материализованная запись с погибшим кораблём (`StateBytes=null` после материализации, `StrategyRuntime.cs:620`; `IsPinned` помечен `[JsonIgnore]`, `StrategyRecords.cs:93-94`), то после загрузки `ClassifyMaterialize(0, total)` = `Fresh` (`StrategyLifecycleRules.cs:32-38`) и `MaterializeRecord` создаст новый корабль из чертежа с полным HP. Риск: воскрешение уничтоженного в реальном бою корабля. В игре `STRAT shiplost reason=junk` не воспроизводился (`AGENTS.md`, раздел «Не проверено»). Фикс: при `StripTagAndKeep` с найденной записью вызывать `StrategySim.NotifyShipLost`.

**H2-m3. Радиус контакта 8 км против планируемой дальности оружия x4.**
`ContactMeters=8000f` (`StrategySim.cs:26`) и `nearPairs` режется по `contactSq` (`StrategySim.cs:624-627,713`), тогда как этап 7 планирует x4 к дальности оружия (`docs/plans/roadmap.md:177`). Риск: при реальном бое на дистанции >8 км pending-пара исчезает посреди боя и снова эмитится при сближении. Фикс: для закреплённых пар удерживать pending до реального разрешения, а не только по 8 км.

**H2-m4. `WarSystem.NotifyMotherShipLost` не вызывается из адаптера.**
`WarState.cs:202-221` (штраф -15% контроля) не имеет вызовов в `src/`; mother-ship приходит в этапе 11c (`docs/plans/roadmap.md:227`). Риск: при появлении реальных mother-ship в этапе 11c штраф не сработает, если не подключить вызов на факт гибели. Фикс: подключить в этапе 11c, проверяя `factionId` 0/1 (иначе `ArgumentOutOfRangeException`, `WarState.cs:204-207`).

**H2-m5. Уборка `_failedMaterializations` при гибели нескольких кораблей одной записи в один кадр.**
`StrategyRuntime.cs:1173-1184`: `owner` ищется через `FindShipRecord` до `NotifyShipLost`; если первый погибший корабль удалил флот, у следующих `owner=""` и ключ `_failedMaterializations` не снимается. Риск низкий (записи уже нет), но при повторном использовании id/cooldown возможен лишний блок retry. Фикс: брать ключ записи (`"F"/"C" + Id`) из `lostFleet`/`lostConvoy` (`StrategyRuntime.cs:1161-1166`) и снимать `_failedMaterializations` до вызова `NotifyShipLost`.

## Что проверено

- Все утверждения сверены с исходниками по `path:line` перечисленных файлов; сборка, тесты и SimHarness не запускались по заданию.
- Проведена независимая read-only сверка выводов; учтены 4 уточнения (канонический порядок `C` перед `F`, полный диапазон `WarState.cs:303-349`, условие `nearPlayer` для повторного `BattlePendingReal`, ключ retry из `lostFleet`/`lostConvoy`).
- Подтверждено кодом: `PairKey` приватна; `BattlePendingReal` и `PendingPairs` создаются только в `TickContacts`; автобой и pending-ветка взаимоисключающи по `nearPlayer`; `NotifyShipLost` чистит пары только при полной гибели юнита; `ValidateStrategy` требует отсортированного уникального списка пар; `EventBattleResolved` требует `winner=/lostA=/lostB=`; `PlayerAssets` и `RecordPlayerAction` не вызываются из `src/CosmoteerGlobalWar/`; `MPStrategyInputV1` — no-op.
- Частично подтверждено каталогом `013-08-core-untested.md:13` (мёртвый `tick` в `NotifyShipLost`) и `docs/Tech_Sim.md:26-27,88,120` (политика pinned -> pending).

## Что не проверено

- Поведение в живом игровом симе (реальный бой 10v10, гибель материализованного корабля, `STRAT shiplost reason=junk`, повторная материализация после гибели): по заданию не запускались ни игра, ни сборка, ни тесты.
- Вложенность `PendingPairs` при одновременно гибнущих флотах и при вытеснении по бюджету в реальном сеансе: выведено из кода, не прогнано.
- Сценарии капитуляции с закреплёнными остатками и конверсии в пиратов в живом бою: проверено только статически (`WarState.cs:294-350`, `GlobalWarSimModeManager.cs:28-49`).
- Кооп (MP-логи, снапшоты/дельты реальных боёв): `StrategyRuntime` в MP отключает слой, проверка в живой сети не проводилась.
