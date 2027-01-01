# Goldfish drift-check: `perf-fix-plan.md` (база `d007696`)

Итог: blocker/major 0; план §2-§8 по коду выполнен, scope drift нет. Все 3 major / 6 minor / 1 nit закрытых находок `goldfish-plan-perf-fix.md` учтены: linked cap 4 (вариант B), permanent retry в `RunPass`, консервация + обновлённый тест, `SafeIsJunk`-гард, `_anyInside` полным проходом, один `didStep` на 4 ветки, `ShipLost`-формат, контур хука, `IsAnchorBlueprintRules`, 230/228.

Находки:
- [minor] `docs/Tech_Sim.md:261,269` - план §6 требовал обновить счётчик тестов 8.7; файл пишет 760/760, второй раунд = 763/763 (`audit.md:67`, `docs/Tech_Stations.md:62`, `breakdown.md:239`). Фикс: заменить 760/760 на 763/763 либо явно пометить §25 историческим.
- [minor] `specs/020-stage8/breakdown.md:239` - заявляет «коммит поверх `d007696`, push `origin/main`» и «reviewer на `hy4-flash`», но HEAD = `d007696` с грязным деревом, отчёта `reports/reviewer-perf-fix.md` нет (`reviewer-8.7.md` - первый раунд). Фикс: не фиксировать коммит/push/ревью до факта, записать путь отчёта после прогона.
- [minor] `docs/Tech_Perf.md:236`, `specs/020-stage8/8.7-stations/audit.md:65` - «`cap=15/16`» расходится с `gw87_perf2.log`/`gw87_perf3.log`: первая волна даёт `cap=13`, затем `cap=16`; `linkedcap=0` во всех 3 прогонах (кап 4 linked перезамером не нагружен). Фикс: `cap=13-16` и пометка, что linkedcap в perf-сценарии не срабатывал.

Чего нет в тестах: `WreckRuntime` (cap 12+4, `linkedcap`, бюджет 16, `Reset`, `TrimNuggets`), `StationLod` (permanent retry 300 сим-с, `SyncLive` HP<=0 junk-гард, demat junk), гейтинг `AnchorManager`/`TunnelManager`/`RadarRuntime`. План §2.6/§3 ограничил их проверку сборкой и `.test-run` смоуком; FPS подтверждён только логами, не автоматическим тестом.

Проверено по исходникам: `perf-fix-plan.md`, `goldfish-plan-perf-fix.md`, полный `git diff` (21 файл), `git status/log`, `Stage87Tests.cs`, `WreckRuntime.cs`, `StationLod.cs`, `TunnelManager.cs`, `AnchorManager.cs`, `RadarRuntime.cs`, `Wrecks.cs`, `StrategySim.cs`, `GlobalWarState.cs`, `SimNuggetManager.cs` (декомпил), `docs/*`, `audit.md`, `breakdown.md`, `reports/INDEX.md`, `mod/strings/*`.
Числа сверены: `D:\Temp\gw87_perf{1,2,3}.log` (таблица `Tech_Perf.md` §7.7.2 совпала), `gw_sim_50h_035.json` (`f1d21f89b235d2f0`, `invariants=0`, `3536=2577+79+873+7`), `gw87_final_smoke.log` (`32/0`, adopt 83/0), строки 230/228, dev-строк в `build\mod\*.dll` = 0. Сборка/тесты не запускались (read-only); установку в основной профиль не проверял.
