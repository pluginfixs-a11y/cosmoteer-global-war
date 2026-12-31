# Bughunt 7.6-prewave — 02 runtime commands/ShipAI/Q113/combat (iceman)

База: `b696ce8` (`7.5.1`). Область: `StrategyRuntime` (команды/цели/кэш/pending/fallback/бусты/боевые события), `StrategyAdapter` (ShipAI/команды/CreateShip), `FleetCommandRules.cs`. Код не менялся; строки ниже из `b696ce8`.

## Findings

[major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:964] — конвой в pending-бою пропускается без команды при нерезолвящейся стратегической цели (остаток фиксa 02-2, который закрыл только fleet-ветку). → Сценарий: торговый/майнинговый конвой в `PendingPairs` (реальный бой), но оба пункта назначения недоступны (`FindFieldPosition`/станция destroyed) → `target` null, код вызывает `CancelAiBoostWithoutTarget` и `continue` (без `IssueMoveForPinnedUnit`/Attack/Move к живой паре). Конвой стоит на старой команде и не подтягивается к живой цели пары; бой может зависнуть/разойтись. Флот-ветка уже имеет fallback (906-919). → Минимальный фикс: для конвоя при `inCombat && !target.HasValue` задать `target = convoy.Position; mode = "move";` и не `continue`, а вызвать `IssueMoveForPinnedUnit(...)` (как fleet 906-919; `preferredStationId: 0`, `allowAiBoost:false`). → Риск фикса: низкий, путь только для in-combat convoy без цели; обычные конвои без боя сохраняют поведение. → Проверка: код (`964-969` vs `906-921`, diff `d090fd0` менял только fleet-ветку) | гипотеза по runtime-окну (нужен смоук: pending convoy + destroyed destination).

[minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1538] — preflight удаляет dead mapped ship/делает `PromoteLead`, но не сбрасывает `_commandTargets` для юнита. → Сценарий: pinned fleet из 2+ кораблей, lead mapping мёртвый/мусорный; preflight (1514-1551) удаляет dead binding, вызывает `PromoteLead` (1538), `NotifyShipLost` и возвращает `false` (DeadMappingReason), не очищая кэш. Юнит остаётся pinned (`IsPinned`=any,  StrategySim.cs:1789). На следующем `CommandPinnedShips` `cacheChanged==false` (ключ без индексов), а для Move без живой цели `currentMatches` проверяет только `move.IsValid()` (1095), не позицию формации → оставшиеся корабли держат старые offset-команды (250-700 м) до смены цели/режима/кэша. → Минимальный фикс: при `removedLead`/`deadMappedIds!=null` после PromoteLead сделать `_commandTargets.Remove(MaterializationPlanner.Key(kind, recordId));` (аналогично 2650/1797/2104). → Риск фикса: низкий, лишь лишний reissue команд на битом mapping. → Проверка: код (1536-1551, 1051, 1093-1118, 2647-2655) | гипотеза (нужен искусственный dead-mapped lead).

[minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2500] — `ApplyRealBattleResolutions` вызывается с `state.World!` (также 2625), хотя выше `state.World` проверяется на null (2580). → Сценарий: теоретически null `World` в save/state при резолюциях боя → NRE внутри `ResolveRealBattle`/применения, вместо контролируемого fail. → Минимальный фикс: `if (state.World == null) { ModEntry.LogOnce("STRAT realbattle skip reason=no-world"); } else ApplyRealBattleResolutions(...);` или ранний guard в методе. → Риск фикса: минимальный. → Проверка: код (2500, 2580, 2625, 2663) | гипотеза (штатно World не null).

## Checked / no new finding

- 02-1/02-2(fleet)/04-1/12-4 из 7.5.1 присутствуют в `b696ce8`: fallback-Move сравнивает `MoveCommand.Location` с live target (1096-1118), fleet in-combat без цели получает target=fleet.Position (906-919), no-target boost guard `CancelAiBoostWithoutTarget` (916/966/980-996), station target в `TryGetLiveShipForUnit` проверяет `ExistsInSim`+`!IsJunkShip` (1216-1231).
- `FleetCommandRules` (114-184): кэш Attack не включает destination, `HasOtherPendingPair` есть, выбор цели детерминирован/hostile-only.
- ShipAI/команды/`CreateShip` (`StrategyAdapter.cs` 88-156, 408-547): preflight `Normal`, `AttachFleetAi` сбрасывает strategy-модули и Origin, legacy `AttackCommand` санитизируется перед/после spawn (142-156, 518-520), `RefreshCanExecuteCommands` после `Add` (528), crew/health fallback (553-592).
- Q113: `modeAllowsBoost` только retreat/move (1054), in-combat/hostileNearby → `NotifyAiCombat` (1154-1158), не-boost режим → `CancelAiBoost` (1161), no-target → `CancelAiBoostWithoutTarget`; convoy `allowAiBoost:false` (969).
- Боевые события: `SyncRegistry` синкает pending/materialized каждый кадр (2471-2483), резолвы применяются до/после wipe (2500/2623-2626), потери через `NotifyShipsLost` + очистка `_commandTargets/_failedMaterializations` (2626-2651), `NotifyAiCombatForPendingPairs` покрывает станции/флоты/конвои (2888-2950).
- Не дублировал: 02-1/02-2/02-3/03-1..03-5/04-1/04-2/12-4 и прочее из `specs/019-stage7/bughunt-7.5/audit.md` и `reports/INDEX.md`.

## Residual risk

- Реальный тайминг «конвой в pending-pair + разрушенный пункт назначения» не воспроизводился (гипотеза по коду).
- `AttackCommand.IsValid()` может быть строже `CanAttackTarget` (редкий цикл try-Attack→fallback Move на каждый pass) — не доказано без декомпиля игры.
