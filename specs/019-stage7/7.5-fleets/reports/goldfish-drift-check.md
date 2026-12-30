# Goldfish drift-check 7.5 (hy4-flash, после кода)

- minor | план шаги 1.5/7 | не было теста 16/16 привязки пиратских флотов к полям/базам и giant-зазора на 4 радиусах, `TryFindPirateFleetPosition` на 100k не покрыт | добавлен `[Theory]` `PirateFleets_16Of16_BoundToFields_AndClearOfGiant` (4 радиуса x 3 сида) в `Stage75Tests.cs`.
- minor | шаг 10 `[x]` | папка `reports/` пуста | отчёты Goldfish/reviewer сложены в `specs/019-stage7/7.5-fleets/reports/`.
- minor | audit/Tech_Sim/Tech_Combat | цитаты HP-последовательности/canExec/cp/crew не входят в сохранённые логи смоука | заменены на факты из `D:\Temp\gw75_smoke_combat.log` (`cmd=Attack`, `realbattle`, `StationDestroyed by=1`, `RealBattleResolved`), числа убраны.
- minor | шаг 6 | упомянут несуществующий колбэк `onStationDestroyed` | формулировка приведена к реализации (бой закрывается в `SyncRegistry` после `DestroyStation`).

Числа 50 ч (`ff754551b79b6dbb`, battles=515, station*/capitulation/fronts), логи смоуков, SHA256 DLL и отсутствие `DEV75` сверены; `build.ps1` не запускался (read-only).
