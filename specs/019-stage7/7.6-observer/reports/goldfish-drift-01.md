# Goldfish drift-check 7.6 (31.12.2026 03:20, рабочее дерево на b696ce8)

Объём проверки: 33 изменённых файла (1456+/162-). 7.6-часть (23 файла, 02:40-02:57) закрывает чеклист `plan.md` §2 и DoD `requirements.md`: схема v5, grace/break 10/120, `IsBreaking` в планерах, silent close, `AutoBattle` StateBytes, отмена in-flight job, fail-closed демата, `--observer-zones` в `build.ps1`. Подтверждено на сборке 02:57/03:08: `dotnet test --no-build` 606/606, `--observer-zones` `ticks=162 breaks=2 demat=4 mat=2 autobattles=1 pendingEnd=0 invariants=0 hash=976a704dcd46dfc9`, JSON 50 ч `73d3b2e61de88efd`, SHA256 DLL и 0 строк `DEV76`, логов/Quick-Save/бэкапа установки.

## Находки

[major] `src/GlobalWar.Core/War/WarState.cs:444`, `src/GlobalWar.Core/Strategy/StrategySim.cs:746,962,1088`, `BoostManager.cs:339`, `CombatPatches.cs:167`, `Radar/RadarRuntime.cs:525`, `World/AsteroidFieldLod.cs:315`, `AI/StrategicAI.cs`, `Combat/CombatRules.cs`, `World/MapDescription.cs`, `World/WorldGenerator.cs`, `Strategy/StrategyProtocol.cs` (правки 03:18-03:20): в дерево 7.6 легли ~10 файлов из `bughunt-7.6-prewave/reports/iceman-01..14` (комментарии `Bugfix (iceman-...)`), хотя `plan.md:71`, `audit.md:39`, `requirements.md:3` объявляют их вне объёма и отдельным триажем → смешение итераций, ревью/смоук 7.6 эти правки не покрывают. Фикс: вынести в отдельную итерацию/коммит или включить триаж в план/аудит.

[major] `audit.md:17-19`, `docs/Tech_Sim.md:205-206`, `docs/Tech_Perf.md:86`, `breakdown.md:223`: 606/606, `hash=976a704dcd46dfc9`, 50 ч `stateHash=73d3b2e61de88efd`, SHA256 DLL получены на сборке 02:57/03:08, а исходники Core изменены в 03:18-03:20 при `build/mod/*.dll` от 02:57/03:08 → все ссылки на тесты/хэши/смоук для текущего дерева устарели. Фикс: пересобрать и перегнать `build.ps1`, 50 ч, `--observer-zones`, обновить цифры (либо откатить вне-объёмные правки).

[minor] `audit.md:23`: «Ошибок/исключений 0» опровергается `D:\Temp\gw76_smoke_game.log:94` и `gw76_smoke_observer_new.log:94,421` (`STRAT materialize error record=F134/F51 rolled back`). Фикс: указать «0 необработанных исключений, 1 transient rollback».

[minor] `plan.md:56` / `tests/GlobalWar.SimHarness/Program.cs:568`: заявлен «демат по 1 записи за проход», но `RunObserverZonesOnce` снимает `IsPinned` у всех `plan.ToDematerialize` в одном тике (обе стороны пары), лимит 1 запись / 0.25 с гейтом не проверяется. Фикс: эмулировать ≤1 демата за тик или поправить формулировку плана.

[minor] `plan.md:57`, `docs/Tech_Mode.md:151`, `audit.md:21-28`: гейт смоука «`RecordPlayerAction` не растёт» не подтверждён ни логом, ни аудитом (в `gw76_smoke_*.log` нет `STRAT player-action`, проверен только `money=0`). Фикс: добавить счётчик в хук смоука или пометить как проверку только по коду.

[minor] `plan.md:57`, `audit.md:35`: шаг 8 отмечен `[x]`, но обязательная игровая проверка «в DevShow/Main pan камеры не меняет зоны» не проведена (только код и лог инициализации). Фикс: отметить шаг как частичный или провести pan в игре.

[nit] `audit.md:16`, `breakdown.md:223`: «2 blocker + 4 major + 6 minor» не совпадает с перечислением `plan.md:75-77` (1 уникальный blocker, 9 major-упоминаний, 7 minor), `7.6-observer/reports/` пуст. Фикс: сверить счётчики или сохранить отчёты линз.

[nit] `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:281-283`: при откате sim-времени очищаются `_failedMaterializations`/`_failedDematerializations`, но не новый `_dematFailureCounts` → накопленные ошибки могут раньше времени вызвать fail-closed breaking-записи. Фикс: `_dematFailureCounts.Clear();`.

## Проверки и пробелы
Прочитаны `plan.md`, `requirements.md`, `audit.md`, все изменённые Core/runtime/harness/тесты/доки, логи `D:\Temp\gw76_smoke_*.log`, JSON 50 ч, Quick-Save/бэкап установки. Запущены `dotnet test -c Release --no-build` (606/606) и `--observer-zones --hours 0.1 --determinism` (совпало с аудитом) до правок 03:18; после них сборка/тесты/50 ч не запускались (не проверено, требует запуска).
