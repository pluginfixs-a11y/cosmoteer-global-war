# Багфикс 7.7-prep по отчётам багханта (6 агентов, 34 находки)

База: `5fa9a8f` + рабочее дерево 7.7 G2. Проверка каждой находки сделана по исходнику до правки. Примечание: упоминания 720 с / 800 с ниже относятся к промежуточной сборке раунда 1; в финальной сборке после замера G2 таймаут поднят до 1200 с / 1300 с (см. «Финал» в конце и `docs/Tech_Perf.md` §7.4-7.5).
Итог: **34 fixed, 0 deferred, 0 false** (06-DOC-05: часть ссылки в отчёте на `bughunt-7.6-tests/audit.md` ложная, реальная ошибка в `Tech_Sim.md` починена).

## Major

| ID | Статус | Что сделано |
|---|---|---|
| 01-B77-01 | fixed | `StrategyRuntime.cs:204-212`: в `ResetForScenario` до снятия тегов откатывается in-flight `_matJob` через `RollbackMaterializeJob` (try/LogOnce, `game?.Sim != null`), `_dematJob=null`; `_matJob` обнуляется до `ResetRuntimeState`. |
| 01-B77-02 | fixed | `G2Scenario.cs:640-653`: нейтрализуются `Factions=FactionState.CreateInitial()`, `War=new WarState()`, `Tuning=new StrategyTuning()`, `Sectors` пересобираются нейтральными (`OwnerFactionId=FactionModel.Neutral`) по ключам `world.Sectors`. `Sectors.Clear()` без восстановления **неприменим**: `ValidateStrategy` требует совпадения числа/ключей `strategy.sectors` с `world.Sectors` (`GlobalWarState.cs:395-408`), поэтому вместо пустого списка сделана нейтральная пересборка; `Version`/`Seed` сохранены (они привязаны к сейву), добавлен лог `SCENE neutral state preserved=version,seed,world`. |
| 02-B1 | fixed | `WorldPerfProbe.cs:145-150,183-191`: `IsOtherStickyActive(label)`; `BeginBattle` и `StrategyRuntime.cs:3184-3189` (`UpdateBattleProbe` перед BeginBattle) не снимают активный timed/long зонд. Battle-сцены (`SetupScene.ResetAll`) и обычная игра при отсутствии timed-зонда работают как раньше. |
| 03-B1 | fixed | `StrategyRuntime.cs:1034-1036,1288-1294,1340-1354,1411-1416`: `nextTargets` инициализируется из `_commandTargets` и обновляется только при полном выполнении юнита (не при skip/partial); `MoveCommand.Location` сверяется с `FormationPosition` для plain Move и live-fallback (допуск 100 м), поэтому смена цели всегда переиздаёт команду. Лог `partial=1` не чаще 1 строки/pass. |
| 03-B2 | fixed | `StrategyRuntime.cs:101-102,1184-1203`: `CommandUnit` + детерминированный round-robin `_commandCursor` по списку закреплённых юнитов; при исчерпании 4 мс бюджетного окна старт следующего прохода сдвигается на следующий юнит, при полном проходе курсор сбрасывается в 0. Сброс в `ResetRuntimeState` (`:166-168`). |
| 03-B3 | fixed | `StrategyRuntime.cs:1290-1294,1397-1425,1427-1458`: Q113 boost вынесен в `ApplyAiBoostForShip`/`ApplyAiBoostForUnit`; выполняется для всех живых кораблей юнита при budget break (для хвоста) и при exhausted-skip (для всего юнита). |
| 03-B4 | fixed | `StrategyRuntime.cs:2542-2609`: `CommitDematerializeJob` сначала `Sim.Ships.Remove(dispose:false, handleLostShip:false)`, затем мутация записи/биндингов; per-ship try/catch с `RecordDematerializeFailure` и возвратом `false` без осиротевшей live-записи с demat-байтами. |
| 04-CORE-01 | fixed | `StrategySim.cs:711-713,801-824,893-915,1120-1145`: `PendingShipsOf(..., out covered)` и инкрементальный подсчёт дедуплицируют юниты по `KeyText(kind,id)`; общий флот в двух pending-парах считается один раз, в т.ч. в station-fleet ветке. |
| 05-B1 | fixed | `StationLod.cs:902-917`: перед `Unbind(removeShip:true)` снимается живой HP станции через `StrategyAdapter.CaptureStationHealth` (try/LogOnce), затем `record.Health=hp` + `OnRecordMutated`. |
| 06-DOC-01 | fixed | `docs/Tech_Perf.md:105`, `docs/Tech_Mode.md:158`, `docs/Tech_Sim.md:210-211`, `specs/019-stage7/7.7-g2/plan.md:29`: таймаут battle-зонда 720 с по учтённому активному времени, hard-stop сцены 800 с / observer-фазы 240 с. |
| 06-DOC-02 | fixed | `docs/Tech_Sim.md:214`: `boost-guards` заменено на `BoostMathTests.BoostAiPolicy_Guards_PlayerShipAndManualBoost_AreRespected`; счётчик тестов обновлён на 632/632. |

## Minor / quickwin / nit

| ID | Статус | Что сделано |
|---|---|---|
| 01-B77-03 | fixed | `G2Scenario.cs:157-186`: `ShipTagged(..., includeStations)`; `CountLiveShips` считает только fleet/convoy-теги, station-корабли не попадают в гейты `live>=30`/`>=100`. |
| 01-B77-04 | fixed | `GlobalWarModeManager.cs:511-513`: `Dispose()` вызывает `_scenario?.Dispose(); _scenario=null;`. |
| 02-B2 | fixed | Описание приведено к коду: 720 с таймаут зонда + 800 с hard-stop (`docs/Tech_Perf.md:105`, `docs/Tech_Mode.md:158`, `plan.md:29`); в коде оставлено 720 с по требованию согласования доков с кодом. |
| 02-B3 | fixed | `WorldPerfProbe.cs:41-42,234-261,290-312`: добавлен `Probe.TimeoutMs`, который накапливается только на учтённых активных кадрах (пауза/suspend замораживают таймаут); зависание-защита при идущих кадрах сохранена. |
| 02-B4 | fixed | `StrategyRuntime.cs:493-501,710-714`: `_updateMsWindow` семплируется каждый initialized Update-кадр (кроме паузы, лимит 4096), лог `STRAT tick` по-прежнему по тикам (`_tickLogs <= 10 || % 30`), окно чистится на логе, rewind (`:370`) и reset. |
| 02-B5 | fixed | `RadarRuntime.cs:140-141,1222-1235`: `MaxTickSamples=8192`, sum/count/list замораживаются вместе на границе; `n/avg` и `p99/max` теперь из одного окна. |
| 02-B6 | fixed | `G2Scenario.cs:459-465`: giveup (`_observerRetries >= 5`) отменяет активный battle-зонд до `FinishRepeat`. |
| 03-B5 | fixed | `StrategyRuntime.cs:2544-2557`: empty-commit тоже чистит `_commandTargets.Remove(dematKey)`. |
| 03-B6 | fixed | `StrategyRuntime.cs:2539`: лог на паузе бюджета переименован в `STRAT job continue demat`. |
| 03-B7 | fixed | `StrategyRuntime.cs:103,911-923,2640,2655`: `_lastMixedDematKey` и fallback на него в catch при отсутствии `_dematJob`, backoff применяется к реальному кандидату. |
| 04-CORE-02 | fixed | `StrategySim.cs:825-828,1053-1055`: `pendingShipTotal`/`pendingCovered` пересчитываются при удалении пары внутри тика и после `IntersectWith`; освобождённая ёмкость переиспользуется в том же тике. |
| 04-CORE-03 | fixed | `StrategyMaterializationPlanner.cs:237-241`: коммент приведён к коду (pending всегда материализуется, лимит задаёт Core `MaxPendingShips`). |
| 04-TEST-01 | fixed | `tests/GlobalWar.Tests/Stage77Tests.cs:200-289`: +4 теста (`StationFleetCap_EqualityOpens_AboveLimitWaits_AndPairSurvives`, `SharedFleetInTwoPairs_DeduplicatesUnitShips`, `PendingShipCap_EqualityBoundaryOpens_AndSurvivesNextTick`, `Plan_PendingOutsideEnterRadius_NotEvicted_AndBusyRecordProtected`); всего 10 методов в `Stage77Tests`. |
| 05-B2 | fixed | `StrategyRuntimeRules.cs:20`: общий `BreakingDematMaxAttempts=3`; `StrategyRuntime.cs:38` и `StationLod.cs:890-899` используют `NextDematFailureCount`/`ShouldFailClosedBreakingDemat` (поведение флота не изменено). |
| 05-B3 | fixed | `RadarRuntime.cs:316,1259-1262`: `LogPerfWindow` перевзводит `_nextPerfLogTime = _lastPerfTime + 30.0` и для регулярного лога, и для `FlushPerf`. |
| 05-B4 | fixed | `StrategyRuntime.cs:370`: `_updateMsWindow.Clear()` в ветке rewind. |
| 05-B5 | fixed | `G2Scenario.cs:101-145`: top-level try/catch в `Tick` с логом `SCENE error reason=tick phase=...` и `_done=true` (fail closed). |
| 06-DOC-03 | fixed | `specs/019-stage7/7.7-g2/plan.md:29,38,47`: таймаут 720 с / hard-stop 800 и 240 с; честно отмечено, что отдельный тест «обломки вне бюджета планера» не нужен (планер получает только `PlannerRecord`, обломки отсекаются до вызова; правило зафиксировано в комментарии и `Tech_Perf.md`). |
| 06-DOC-04 | fixed | `docs/Tech_Perf.md:134`: `StateBytesBudgetBytes` заменено на числовой лимит `2 000 000 символов base64` с пометкой об отсутствии константы в коде. |
| 06-DOC-05 | fixed | `docs/Tech_Sim.md:200`: `Migrate_MissingStep4_ThrowsInvalidData` указан как `Iteration015Tests` (проверено: `Iteration015Tests.cs:508`). Вторая часть ссылки отчёта (`bughunt-7.6-tests/audit.md:24`) **ложная**: в этом файле нет упоминания ни теста, ни `Iteration016Tests`, правка не требовалась. |
| 06-DOC-06 | fixed | `docs/Tech_Sim.md:3,198,207`: дубль `## 18` устранён (`## 19` для 024, `### 19.1` для 025); обновлены ссылки `§18.2` -> `§19.1` в `docs/Tech_Mode.md:157`, `§18` -> `§19` в `docs/Tech_Combat.md:144`, `specs/019-stage7/bughunt-7.6-tests/audit.md:11`. |
| 06-DOC-07 | fixed | `docs/Tech_Sim.md:206`: `Stage76Tests: 15 методов` -> `16 методов` (по фактическому числу `[Fact]`/`[Theory]`). |
| 06-DOC-08 | fixed | `docs/Tech_Perf.md:115`: observer-сцена описана как «после подтверждения боя (первая потеря живых кораблей или 120 с ожидания) выдержать 3 с». |

## Проверка

`pwsh -File scripts\build.ps1` из корня репо: **632/632 тестов** (было 626, +6 новых), `Ошибок: 0`, 3 гейта SimHarness зелёные:

- `--quick --determinism`: `stateHash=68a021955d9f6dc8`, `DETERMINISM ok`, `invariants=0`, `ticks=1800`;
- `--stage7-loop --hours 0.1 --determinism`: `stateHash=5ff9dbb6d026007f`, `realBattles=1`, `invariants=0`, `DETERMINISM ok`;
- `--observer-zones --hours 0.1 --determinism`: `stateHash=976a704dcd46dfc9` (без изменения), `breaks=2 demat=4 mat=2 autobattles=1 pendingEnd=0 pendingBreaksEnd=0 invariants=0`, `DETERMINISM ok`.

Дополнительно прогнан 50 ч (`D:\Temp\gw_sim_50h_77fix.json`): `stateHash=39921e73e217bc60` **не изменился** относительно 7.6/7.7 (pending-лимиты в 50 ч не достигаются, `pending=0`), `DETERMINISM ok`, `invariants=0`, `battles=508`, `tickAvgMs=0.1060`, `tickP99Ms=0.2510`. Хэши `--quick` и `--stage7-loop` не были задокументированы ранее; Core-правка дедупликации pending могла их сдвинуть, поэтому они зафиксированы выше.

## Ревью финальной работы (`reviewer`, `hy4-flash`)

1 major, 1 minor, 1 nit, blocker нет. Все починены и перепроверены сборкой:

- `major` `StrategyRuntime.cs:1295-1320,1406-1420,1436-1445`: при `budgetHit` кэш цели не обновлялся, поэтому каждый следующий визит юнита начинал с индекса 0 и перевыдавал префикс, не доходя до хвоста. Добавлен `_commandProgress` (`cacheKey`, `nextShipIndex`): partial-юнит записывает индекс следующего корабля и adopts `nextTargets[unitKey]=cacheKey`; следующий проход при том же cacheKey продолжает с `nextShipIndex` с `cacheChanged=false`, при смене цели прогресс сбрасывается; на полном проходе запись удаляется. Boost-политика применяется и к пропущенному префиксу (`ApplyAiBoostForUnit(..., 0, startIndex)`).
- `minor` `StrategyRuntime.cs:1190-1193`: `CommandIssueBudget` создаётся непосредственно перед циклом выдачи, время построения списка юнитов не списывается из 4 мс.
- `nit` `docs/Tech_Sim.md:211`, `docs/Tech_Mode.md:158`, `docs/Tech_Perf.md:132`, `specs/019-stage7/7.7-g2/plan.md:32,57`: префикс лога приведён к коду `RADAR <label> ms avg=...` (`RADAR scene ms avg=...` для сцены).

Повторный проход ревью: blocker/major нет; `minor` `StrategyRuntime.cs:1304-1316` (устаревший `_commandProgress` после demat/remat, когда `_commandTargets` уже очищен) починен дополнительной проверкой `_commandTargets.ContainsKey(unitKey)` перед доверием прогрессу.

`pwsh -File scripts\build.ps1` после правок ревью (до раунда 2): **630/630 тестов**, 3 гейта зелёные, `Ошибок: 0`.

## Раунд 2 (финальный reviewer, `reports/reviewer-final.md`: 1 major, 2 minor, 2 nit)

Все 5 подтверждены по исходнику и починены:

- `major` `WorldPerfProbe.cs:255-266`: `probe.TimeoutMs = 0.0` выставлен при входе в `Sampling`, больше не включает паузу/прогрев до старта семплирования в бюджет 720 с.
- `minor` `StrategyRuntime.cs:2610-2634`: в catch `CommitDematerializeJob`, если `Sim.Ships.Remove` выбросил после фактического удаления корабля (`!ship.ExistsInSim`), запись/биндинг/`IsPinned`/`StateBytes` доводятся до демат-состояния; если корабль жив, запись не мутируется. Исключает ложную гибель в `SyncRegistry`.
- `minor` `StrategySim.cs:808-820,908-919`: кап `MaxPendingShips` не блокирует одиночную сверхлимитную пару (`pending.Count==0`) и пару, где обе стороны уже pinned (`aPinned && bPinned`; для станции `station.IsMaterialized && IsPinned(fleet.Ships)`), поскольку автобой для них закрыт; множественные тяжёлые пары по-прежнему ограничены капом. Добавлены 2 теста в `Stage77Tests.cs` (одиночная пара 301 корабль + блок второй тяжёлой пары; pinned-пара 400 кораблей при другой pending-паре).
- `nit` `docs/Tech_Perf.md:101`: `RADAR perf` -> `RADAR tick`/`RADAR scene` (по `RadarRuntime.cs`).
- `nit` `docs/Tech_Combat.md:142`: проверку `IsHumanPlayerShip` в `TryStartAiBoost` отнёс к `BoostAiPolicy.CanStartForAiShip` (`BoostMath.cs:317`).

`pwsh -File scripts\build.ps1` после раунда 2: **632/632 тестов**, 3 гейта зелёные (`--quick` `68a021955d9f6dc8`, `--stage7-loop` `5ff9dbb6d026007f`, `--observer-zones` `976a704dcd46dfc9`), `DETERMINISM ok`, `Ошибок: 0`; 50 ч `D:\Temp\gw_sim_50h_77fix2.json`: `stateHash=39921e73e217bc60` без изменения, `DETERMINISM ok`, `invariants=0`.

Повторный проход `reviewer` по всем 5 правкам: blocker/major нет.

DLL после раунда 2 (до подъёма таймаута по замеру): `GlobalWar.dll` 421888 Б SHA256 `24C1586393BB596667DD8F9DE9421096570B1C930091031C8F60FA2C4B8696B6`. Финальная сборка (после замера G2: `BeginBattle` timeout 1200 с / hard-stop сцены 1300 с, `docs/Tech_Perf.md` §7.4-7.5): `build\mod\A_GlobalWarCore.dll` 294400 Б SHA256 `A0FAE13BB10BCE85CDC934544A20A5DAC75EB85B45E0C16753B35F64D1EED7B2`; `build\mod\GlobalWar.dll` 421888 Б SHA256 `6A56FF2DFBD39E2CC9C8166EBC1522695ACDFF2E555F73AD6E22F18B2C02BD53`; 632/632 тестов, 3 гейта зелёные.

Не проверялось: игровые замеры G2 (игра закрыта по заданию). Runtime-only правки (`ResetForScenario`, `CommandPinnedShips`, `CommitDematerializeJob`, `StationLod`, `WorldPerfProbe`, `G2Scenario`) не имеют xUnit-стенда с игровым `SimRoot`; искусственные тесты для них не выдумывались.
