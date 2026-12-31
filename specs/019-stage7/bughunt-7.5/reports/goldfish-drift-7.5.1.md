# Goldfish drift-check 7.5.1 (hy4-flash)

- minor | plan.md шаг 4 | не было тестов на `StationMaterializationPlanner` с pending-id в busy и на `RemovePendingPairsForStation` | добавлены `StationMaterializationPlanner_PendingStationBusy_NotEvicted`, `RemovePendingPairsForStation_ClearsOnlyStationPairs`.
- minor | plan.md шаг 5 | не было теста `ConvertToPirates` с мёртвой пиратской станцией | добавлен `ConvertToPirates_DeadPirateStation_NotUsedAsHomeOrEndpoint` (home/from/to не берут мёртвую пиратскую станцию).
- minor | SimHarness/Program.cs | `Validate` принимал неиспользуемый `world`; инварианты пиратов проверяли только <=16 и фракцию | параметр убран, план/аудит сужены: размещение проверяется Stage75Tests/респавн-тестами, в 50 ч — счёт/фракция.
- minor | audit.md/Tech_Sim.md | «+10 кейсов» расходилось с кодом | исправлено на +11 (591/591).
- nit | plan.md | ms/loadMs не из финального лога | исправлено на `10.0/178`, `4.6/105`.
- nit | `.opencode/goals/` | не заигнорирован | добавлен `.opencode/` в `.gitignore`.

Все 32 строки «чиним» из INDEX.md реализованы; отложенные/отклонённые/ложные имеют причины; числа 50 ч, смоука и SHA256 сверены.
