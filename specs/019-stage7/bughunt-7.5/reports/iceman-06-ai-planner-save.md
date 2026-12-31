# Bughunt 7.5 — iceman-06 (AI planner / save)

Область: `StrategicAI` pinned fleets, `StrategyMaterializationPlanner` eviction/IsCritical, `GlobalWarState` Validate/prune/Serialize/CloneForSave, `StrategyRules/RuntimeRules/Records/Initializer`, связанные тесты/SimHarness.
База: `14f94f2` (code `6d87cbb`).

## Прочитано / проверено

- Код: `src/GlobalWar.Core/AI/StrategicAI.cs` (341), `Strategy/StrategyMaterializationPlanner.cs` (317), `Strategy/StrategyRules.cs` (16), `Strategy/StrategyRuntimeRules.cs` (139), `Strategy/StrategyRecords.cs` (468), `Strategy/StrategyInitializer.cs` (656), `Strategy/FleetCommandRules.cs` (170), `Strategy/StrategyUnitKey.cs` (69), `Strategy/StrategySim.cs` (Tick/contacts/siege/capture/destroy/pending helpers, выборочно), `src/CosmoteerGlobalWar/GlobalWarState.cs` (1091, Validate/Prune/Serialize/Deserialize), `Strategy/StrategyRuntime.cs` (IsCritical/AddPlannerRecord/CollectBytesRecords/command issuance, выборочно).
- Тесты/харнесс: `tests/GlobalWar.Tests/GlobalWarStateTests.cs` (877), `StrategicAITests.cs` (453), `Stage75Tests.cs` (781), `tests/GlobalWar.SimHarness/Program.cs` (941, `StrategyRules.IsCritical`).
- Контекст: `specs/019-stage7/7.5-fleets/{requirements,plan,audit}.md`, `specs/019-stage7/bughunt-7.5-prewave/{audit.md,reports/INDEX.md}` (дубли не повторяю: ResolveRealBattle капитуляция, ConvertToPirates home/PatrolCenter, pending-siege skip, радиусы планировщика, Q113, LiveRevision/Serialize/Health<=1 уже зафиксированы).

## Проверено по пунктам задачи (находок не подтверждено)

- Pinned fleets: `StrategicAI.DecideCoalition/DecidePirates` пропускают флот в pending-паре (`InPendingPair`); non-attacking pinned сохраняет `Attack` на станцию (`!IsPinned` только для сброса); `FindNearestFleet` тоже исключает pending.
- IsCritical/planner: `StrategyRules.IsCritical` = CoalitionA|CoalitionB; runtime `AddPlannerRecord`/`CollectBytesRecords` и SimHarness ставят его; planner двухфазный (non-critical, затем critical), pending/busy не вытесняются, busy резервирует бюджет, радиусы валидируются; budget с >200 critical держится (тест `MaterializationPlanner_CriticalOverflow_EvictsNonCriticalFirstThenCritical`).
- Save/validate: `S` ключи принимаются (`StrategyUnitKey` + `ValidPendingUnit`/`PruneUnknownPendingPairs`); `station.Health <= 1` валидируется; `Serialize` не мутирует `SchemaVersion` при ошибке (тест есть); `StrategyState.CloneForSave` копирует ship/station/tuning/war/pending (включая `CrewFromShip`/StateBytes/IsPinned; `Station.IsMaterialized` runtime-only JsonIgnore); `CrewFromShip` default false + `WhenWritingDefault`; v4 миграция/deserialize старая ветка <4 прюнит unknown pending pairs; детерминированные сортировки/проверки sorted есть.

## Находки

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:412] — pending-пара с уничтоженной/неактуальной станцией принимается как валидная и не прюнится. `ValidPendingUnit`/`PruneUnknownPendingPairs` считают `S<id>` валидным, если id есть в `stationIds`, но не проверяют `DestroyedAtTick<=0 && Health>0` (и не требуют материализованного состояния пары). Сценарий: повреждённый/ручной v4-сейв содержит `F1:S1`, где `S1` разрушена (id существует) -> `Deserialize` (v4, prune только для <4) и `ValidateState` проходят, `FleetCommandRules.IsUnitInPendingPair` блокирует ИИ-флот F1 на 1 тик до `TickContacts`, который потом вычистит пару (stationIdSet исключает destroyed). Минимальный фикс: при валидации/пруне считать station-unit невалидным, если станция отсутствует или `DestroyedAtTick > 0 || Health <= 0f` (для prune — убрать такие пары; для Validate — ошибка/или тот же критерий). Риск: отклонит редкий ручной/битый сейв, который раньше само-чинился на первый тик. Проверка: код + новый тест (v4 save с destroyed station + pending pair -> reject/prune) | гипотеза по сценарию загрузки подтверждена порядком `StrategySim.Tick` (StrategicAI до TickContacts).
