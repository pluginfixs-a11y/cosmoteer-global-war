# 016 tests/perf/harness (read-only)

Scope: `tests/GlobalWar.Tests/**`, `tests/GlobalWar.SimHarness/Program.cs`, `scripts/build.ps1`, docs/roadmap/audit/012-015 reports. Build/tests/game не запускались.

## Findings

- **major** `scripts/build.ps1:11-25` — DoD/перф/детерминизм не гейтятся сборкой. Скрипт гоняет только `dotnet test GlobalWar.Tests` и сборки Core/SimHarness/мод; не запускает `SimHarness --determinism`, `--hours 50`, `--records 1000`, `--stage7-loop`. Риск: числа в `docs/Tech_Sim.md:55-64,152-163`, `docs/Tech_Perf.md:44`, `AGENTS.md:16,18` (50ч/`stateHash`/p99/budget) могут устареть незаметно. Fix: добавить быстрый smoke-гейт (`dotnet run -c Release --project tests/GlobalWar.SimHarness -- --quick --determinism --hours 0.1` и/или `--stage7-loop --hours 0.1 --determinism`), 50ч/1000 оставить ручным; риск — +секунды к build.
- **major** `tests/GlobalWar.Tests/GlobalWar.Tests.csproj:16-22` + покрытие — runtime/mod-слой этапов 1-6 почти не покрыт xUnit. Проект ссылается только на `GlobalWar.Core` и линкит `BoostConfig.cs/BoostMath.cs/GlobalWarState.cs`; нет тестов/линков на `StrategyRuntime.cs`, `StrategyAdapter.cs`, `RadarRuntime.cs`, `WorldSpawner.cs/AsteroidFieldLod.cs`, `WarMapGui.cs`, `BoostPatches.cs`. Риск: мост материализации/реального боя/GUI/патчей (этапы 1,3-5.5, швы 4-5-6) ломается без падения тестов; для этапа 7 это критичный вход. Fix/quickwin: вынести чистые правила из runtime/GUI в Core (частично уже: `StrategyRuntimeRules`, `RealBattleTracker`, `RadarScanBudget`) и добить тестами wiring-контракты; риск низкий при чистых функциях.
- **major** `tests/GlobalWar.SimHarness/Program.cs:372-516` — `--stage7-loop` синтетический, не доказывает готовность runtime-к мосту этапа 7. Цикл вручную пинит флоты, вызывает `MaterializationPlanner`/`RealBattleTracker`/`ResolveRealBattle`/`NotifyShipsLost`, но не проходит через реальный `StrategyRuntime` (материализация/дематериализация/StateBytes/MoveCommand/boost/owner sync/command path). Риск: зелёный `realBattles=1` не ловит регрессию реального боевого контура. Fix: пометить в выводе/доках как synthetic-contract smoke (частично уже `perfSmoke` семантика) и добавить отдельный runtime-smoke сценарий в игре/интеграционный harness позже; риск путаницы в отчётах.
- **minor** `tests/GlobalWar.SimHarness/Program.cs:342-348` — determinism check в stage7-loop неполный. Сравниваются только `Hash/RealBattles/Ticks/second.Invariants`; `second.Negative/Nan/Outside/PendingAtEnd/PendingEvents` игнорируются, поэтому второй прогон может пройти при числовой/инвариантной порче. Fix: применить тот же predicate к `second` и сравнить ключевые счётчики (`PendingAtEnd/PendingEvents/Negative/Nan/Outside`); риск низкий.
- **minor** `.github/**` отсутствует (проверено `Get-ChildItem .github`) — нет CI-гейта на тесты/детерминизм. Риск: регрессии ловятся только локально. Fix/quickwin: workflow с `dotnet test` + быстрый SimHarness smoke.
- **nit/quickwin** `docs/plans/roadmap.md:95,108,120,133,147,163,179,193,207,220,230,239,251,264` — DoD этапов 1-6 смешивает автопроверки и ручные in-game/MP/скриншоты; в docs это не размечено едино. Риск: «подтверждено тестами» читается шире, чем есть. Fix: в Tech_*/audit пометить для каждого DoD пункт "автотест/SimHarness/лог/ручная игра" (частично уже есть в audit).

## Проверено в исходнике
- `scripts/build.ps1` реально собирает Core/SimHarness и запускает только `dotnet test tests/GlobalWar.Tests`.
- SimHarness: есть `--determinism`, `--quick`, `--records`, `--stage7-loop`, `Validate()` каждый тик (`Program.cs:199-200,383-526`), `TrimRecords` помечен perf-smoke (`68-69,246,332-364`).
- Есть xUnit детерминизм/roundtrip: `StrategyTests.cs:532` (`Tick_DeterministicAfterJsonRoundtrip_ContinuationMatches`), `1116` roundtrip, `1067` duplicate-spawn; balance-contract тесты помечены (`StrategicAITests.cs:13`, `StrategyTests.cs:12`, `TerritoryTests.cs:15`, `WarTests.cs:16`).
- Нет `.github/workflows`; нет runtime GUI тестов в `GlobalWar.Tests`.

## Самопроверка
- Вложенный проверяющий субагент: **не запускался** (read-only отчёт, бюджет/время). Проверка делалась прямым чтением указанных файлов/grep.
