# Багхант 7.7-prep: индекс находок (6 агентов, база `5fa9a8f` + рабочее дерево)

Примечание: 720 с / 800 с в строках 02-B2/06-DOC-01/06-DOC-03 — промежуточная сборка; в финальной сборке 1200 с / 1300 с (после замера G2, см. `specs/019-stage7/7.7-g2/audit.md`).

Агенты: `opencode-go/iceman-contributor-free` (read-only, вложенный reviewer не запускался — самопроверка по исходнику). Отчёты: `reports/iceman-01..06-*.md`. Всего 34 находки: 0 blocker, **10 major**, 17 minor, 6 quickwin, 1 nit. Статусы: 34 fixed / 0 deferred / 0 false (проверка и починка `hy4-flash`, см. `../fix-report.md`; 06-DOC-05: вторая часть ссылки на `bughunt-7.6-tests/audit.md` ложная, реальная ошибка в `Tech_Sim.md` починена).

| ID | Severity | Место | Суть | Статус |
|---|---|---|---|---|
| 01-B77-01 | major | `StrategyRuntime.ResetForScenario` | нет rollback in-flight `_matJob` при сбросе сцены | fixed |
| 01-B77-02 | major | `G2Scenario.SetupScene` | не нейтрализует Sectors/Factions/War/Tuning донорского сейва | fixed |
| 01-B77-03 | minor | `G2Scenario.CountLiveShips` | считает station-теги как боевые корабли | fixed |
| 01-B77-04 | quickwin | `GlobalWarModeManager.Dispose` | не dispose `_scenario` (ForceSpawnsNear root) | fixed |
| 02-B1 | major | `StrategyRuntime.UpdateBattleProbe` | battle-зонд снимает активный timed-зонд (normal) через `SupersedeAll` | fixed |
| 02-B2 | minor | `WorldPerfProbe.BeginBattle` | timeout 720 с vs 240 с в плане | fixed |
| 02-B3 | minor | `WorldPerfProbe.Tick` | timeout по wall-clock, пауза не замораживает | fixed |
| 02-B4 | minor | `StrategyRuntime.Update/LogTick` | `STRAT tick ms` семплится только на кадрах с `ticks>0` | fixed |
| 02-B5 | minor | `RadarRuntime` | p99/max по первым 600 сэмплам при n/avg по всем | fixed |
| 02-B6 | minor | `G2Scenario.ObserverRetry` | giveup не отменяет активный battle-зонд | fixed |
| 03-B1 | major | `StrategyRuntime.CommandPinnedShips` | cache-key продвигается при skip/partial, plain Move не сверяет точку | fixed |
| 03-B2 | major | `StrategyRuntime.CommandPinnedShips` | фиксированный порядок юнитов: лидер может голодать хвост | fixed |
| 03-B3 | minor | `StrategyRuntime.IssueMoveForPinnedUnit` | boost-логика пропускается при budget break/skip | fixed |
| 03-B4 | major | `StrategyRuntime.CommitDematerializeJob` | мутация записи до `Sim.Ships.Remove`, нет per-ship try/catch | fixed |
| 03-B5 | minor | `StrategyRuntime.CommitDematerializeJob` | empty-commit не чистит `_commandTargets` | fixed |
| 03-B6 | quickwin | `StrategyRuntime.AdvanceDematerializeJob` | лог `job start demat` на паузе бюджета | fixed |
| 03-B7 | minor | `StrategyRuntime.RunPass` | mixed-demat throw без `_dematJob` не ставит backoff | fixed |
| 04-CORE-01 | major | `StrategySim.TickContacts` | cap кораблей double-count юнита в нескольких парах | fixed |
| 04-CORE-02 | minor | `StrategySim.TickContacts` | `pendingShipTotal` не уменьшается при in-tick remove | fixed |
| 04-CORE-03 | minor | `StrategyMaterializationPlanner` | устаревший коммент про `CriticalOverBudgetShips` | fixed |
| 04-TEST-01 | quickwin | `Stage77Tests` | нет тестов station-fleet cap, equality, shared-fleet, survival, planner edge | fixed |
| 05-B1 | major | `StationLod.RecordStationDematFailure` | fail-closed не снимает живой HP станции до Unbind | fixed |
| 05-B2 | minor | `StationLod` | порог/правила fail-closed не общие с флотом | fixed |
| 05-B3 | minor | `RadarRuntime.FlushPerf` | не сбрасывает `_nextPerfLogTime` | fixed |
| 05-B4 | quickwin | `StrategyRuntime.Update` rewind | не чистит `_updateMsWindow` | fixed |
| 05-B5 | minor | `G2Scenario.Tick` | нет top-level try/catch (зависание сцены) | fixed |
| 06-DOC-01 | major | docs/plan | timeout battle 720 vs 480 в доках vs 240 в плане; hard-stop 800/240 | fixed |
| 06-DOC-02 | major | `Tech_Sim.md` | `Stage77Tests` приписан boost-guards (тест в `BoostMathTests`) | fixed |
| 06-DOC-03 | minor | `7.7-g2/plan.md` | нет теста обломков вне бюджета; timeout 240 vs 720 | fixed |
| 06-DOC-04 | quickwin | `Tech_Perf.md` | ссылка на несуществующий `StateBytesBudgetBytes` | fixed |
| 06-DOC-05 | minor | `Tech_Sim.md`, `bughunt-7.6-tests/audit.md` | тест `Migrate_MissingStep4_ThrowsInvalidData` в `Iteration015Tests`, не 016 | fixed |
| 06-DOC-06 | minor | `Tech_Sim.md` | дубль `## 18` и сломанная нумерация подразделов | fixed |
| 06-DOC-07 | quickwin | `Tech_Sim.md` | `Stage76Tests: 15 методов` vs 16 | fixed |
| 06-DOC-08 | nit | `Tech_Perf.md` | observer: описание не про first-loss/3 с | fixed |
