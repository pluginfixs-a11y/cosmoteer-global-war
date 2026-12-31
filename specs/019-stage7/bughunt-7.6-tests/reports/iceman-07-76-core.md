# 7.6 Core bughunt (iceman-07-76-core)

Область: 7.6 Observer/переходы зон, Core. Код не менялся.
Проверено: `src/GlobalWar.Core/Strategy/StrategySim.cs` (PendingBreakGraceTicks/PairInZone/CloseCompletedBreaks/TickContacts/grace/ResolveRealBattle/TryParsePairKey/PrunePendingMeta, 2267 строк), `StrategyRecords.cs` (PendingGrace/PendingBreaks/CloneForSave), `StrategyMaterializationPlanner.cs` (IsBreaking/IsPendingPair/budget), `StationLod.cs` (StationMaterializationPlanner breakingIds/radius/budget), `RealBattleTracker.cs` (silentClosePairs/sibling capture/wipe), `AutoBattle.cs` (InvalidateSnapshots), `StrategyHash.cs` (canonical JSON/hash), `src/CosmoteerGlobalWar/GlobalWarState.cs:313-346` (валидация PendingGrace/PendingBreaks). Сверено с `specs/019-stage7/breakdown.md` §7.6, `7.6-observer/{requirements,plan,audit}.md`, `bughunt-7.6-prewave/audit.md`.

## Находки

[major] [src/GlobalWar.Core/Strategy/StrategySim.cs:662] — prune pending-пар считает станцию существующей только при `IsMaterialized && DestroyedAtTick<=0 && Health>0` (`stationIdSet`, 662-670), но существование для break-логики определяется по записи (`TryGetUnit` station branch 1819-1831 без проверки IsMaterialized; `PendingUnitExists` 2234-2255 использует этот set). Prune (670) выполняется до `CloseCompletedBreaks` (675-679). -> Сценарий: station-fleet breaking pair, станция дематериализована первой (жива, `IsMaterialized=false`), флот ещё pinned. Prune удаляет пару из `PendingPairs`; `CloseCompletedBreaks` видит `!PendingPairs.Contains(pair)` (2182) и только удаляет break (2185-2187) без `BrokenPendingScratch`, хотя `anyPinned` был бы true из-за pinned-флота (2189-2195) и break должен был ждать. End-of-tick net (1046-1055, snapshot `breakingAtStart` 677) всё равно добавляет пару в `BrokenPendingScratch`, поэтому runtime получит silent-close, но это преждевременное завершение break при ещё pinned стороне. -> Минимальный фикс: для stationIdSet считать живую запись станции существующей без требования `IsMaterialized` (`station.DestroyedAtTick <= 0 && station.Health > 0f`, 1 строка); дополнительно рассмотреть в `CloseCompletedBreaks` случай «pair not in PendingPairs but in break» не как немой drop, а с тем же pinned-check. -> Риск фикса: живые дематериализованные станции дольше остаются «существующими» для prune — это соответствует семантике записи и нужно для break/grace; CloseCompletedBreaks/PrunePendingMeta дочищают корректно. -> Проверка: код (trace 662-670, 675-679, 1046-1055, 1819-1831, 2176-2199, 2234-2255) + подтверждено вложенным reviewer (ses_d3486daf2ffegFUvdqth8BgKDG).

## Ложная / снята

[false] [src/GlobalWar.Core/Strategy/StrategySim.cs:2188] — гипотеза «v5 mid-break save/load закроет break на первом тике из-за JsonIgnore IsPinned/IsMaterialized=false» не подтверждена порядком runtime: `Update()` вызывает `OnGameStarting(..., loaded:true)` до `Tick` (`StrategyRuntime.cs:265,292-305`), где адоптация ставит `IsPinned=true` для живых ship-records (`2525`) и `_stationLod.OnStarting()` ставит `IsMaterialized=true` (`StationLod.cs:129-134,227`); при отсутствии живых ship/station закрытие break — намеренное поведение (`StrategySim.cs:2175-2176`).

## Не подтверждено / нет находок

- Blocker/major по grace-счётчику 1..9 (валидация 325/StrategySim 1024-1041), PairInZone 35 км `<=radiusSq` (2111), границе 30/35, сортировке/детерминизму (sortedPairs Ordinal), очистке grace/break в ResolveRealBattle/PrunePendingMeta/CloneForSave/hash/валидации, silentClose в RealBattleTracker, AutoBattle InvalidateSnapshots — не найдено.
- PendingBreaks без PendingPairs: защищено CloseCompletedBreaks (2182-2187), PrunePendingMeta (2228-2231), валидацией (328-346), end-of-tick net (1046-1055).
- Несколько пар на один юнит: поддерживается (HashSet pending, RealBattleTracker sibling/wipe dedupe, station-pair lock 750-754/1086-1105).

## Reviewer

- Вложенный `reviewer` (`opencode-go/iceman-contributor-free`, ses_d3486daf2ffegFUvdqth8BgKDG): finding 1 = false (порядок load/adopt/tick), finding 2 = confirmed (преждевременное закрытие break + неверный silent-close при pinned fleet; safety net даёт сигнал, но исход уже неверный). Расхождение учтено в тексте.
