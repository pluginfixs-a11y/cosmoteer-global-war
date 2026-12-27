# 010-cleanup-007d: отчёты iceman-багхантеров (27.12.2026 12:15)

Сюда пишут отчёты субагенты `opencode-go/iceman-contributor-free`. Один агент - один файл `iceman-<область>.md` (severity | path:line | issue | fix, ≤40 строк; отдельно недоделанные механики и quick wins 1-5 строк). Исходники/конфиги/доки не менять.

Области:
- `iceman-stage5-runtime.md` - StrategyRuntime/Adapter/save-load/materialization, отложенное из 007c.
- `iceman-warmap.md` - WarMapGui/WarMapPatches, кэш, ввод, перф, отложенное.
- `iceman-radar-deferred.md` - радар/СПО: отложенные механики и баги вне 007c.
- `iceman-world.md` - WorldSpawner/AsteroidFieldLod/WorldPatches/visibility/Observer/DevShow.
- `iceman-mode-boost.md` - GlobalWarModeManager/Boost*/settings/hotkeys/MP/AllowMPInput.
- `iceman-strategy-core.md` - Core Strategy/стратегические механики, конвои, станции, автобои, события.
- `iceman-strings-tests.md` - строки/локаль/слоп/мёртвый код/пробелы тестов.
- `iceman-perf.md` - просадки кадра, материализация Large, тик радара, кэш карты, сохранение.
