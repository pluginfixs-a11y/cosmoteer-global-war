# Багхант 7.5 + совместимость 7.1-7.4/1-6 (31.12.2026): сводка находок

Модель всех 12 отчётов: `opencode-go/iceman-contributor-free` (read-only, код не меняли). База `14f94f2` (7.5 `6d87cbb`). Всего 42 строки: 0 blocker, 12 major, 25 minor, 3 quickwin, 1 nit, 1 гипотеза. Подтверждено 40 (1 дубль по корню), ложных 1, отклонено как намеренное/не-баг 3.

| ID | модель | область | severity | суть | path:line | проверка | решение |
|---|---|---|---|---|---|---|---|
| 01-1 | iceman | Core осада | major | захват при паре со станцией + другой pending-паре | StrategySim.cs:1002 | подтверждено | чиним (шаг 2) |
| 01-2 | iceman | Core осада | major | S-пара игнорирует кулдаун `NextBattleTick` | StrategySim.cs:770 | подтверждено | чиним (шаг 2) |
| 01-3 | iceman | Core бой | major | «captured» при захвате третьей стороной -> reject | RealBattleTracker.cs:117 | подтверждено | чиним (шаг 1) |
| 01-4 | iceman | Core осада | minor | дубль `RemovePendingForUnit` | StrategySim.cs:1144 | подтверждено | чиним (шаг 2) |
| 01-5 | iceman | Core осада | minor | stale order при невалидной станции и S-паре | StrategySim.cs:1008 | подтверждено | чиним (шаг 2) |
| 02-1 | iceman | Runtime команды | major | fallback Move к движущейся цели не переиздаётся | StrategyRuntime.cs:1015 | подтверждено | чиним (шаг 3) |
| 02-2 | iceman | Runtime команды | major | pending-юнит пропущен при нерезолвящейся цели | StrategyRuntime.cs:901 | подтверждено | чиним (шаг 3) |
| 02-3 | iceman | Runtime | minor | аллокация `CollectPendingKeys` каждый pass | StrategyRuntime.cs:720 | подтверждено | чиним (шаг 3) |
| 03-1 | iceman | Adapter | minor | `CaptureSummary` мутирует запись до полного успеха | StrategyAdapter.cs:317 | подтверждено | отложено |
| 03-2 | iceman | Adapter | minor | decode не чистит legacy confirmed `AttackCommand` | StrategyAdapter.cs:469 | подтверждено | чиним (шаг 3) |
| 03-3 | iceman | Adapter | minor | `ClearAttackTargetForSnapshot` сбрасывает лишние confirmed | StrategyAdapter.cs:160 | подтверждено | отложено (приемлемо для снимка) |
| 03-4 | iceman | Adapter | quickwin | `Crew=0` -> инертный корабль при fallback | StrategyAdapter.cs:393 | подтверждено | отклонено (точное восстановление) |
| 03-5 | iceman | Adapter | minor/hyp | `RefreshCanExecuteCommands` private/IsActive-gated | StrategyAdapter.cs:555 | ложно (смоук: `canExec=True`) | отклонено |
| 04-1 | iceman | Q113 | major | флот без цели обходит отмену AI-буста | StrategyRuntime.cs:878 | подтверждено | чиним (шаг 3) |
| 04-2 | iceman | Q113/StationLod | minor | демат станции без `PrepareForSnapshot` | StationLod.cs:750 | подтверждено | чиним (шаг 4) |
| 05-1 | iceman | Пираты | minor | неудачный поиск точки голодает респавн | PirateRespawnRules.cs:61 | подтверждено | чиним (шаг 5) |
| 05-2 | iceman | Пираты | minor | цикл сдвига 72 без проверки занятости | PirateRespawnRules.cs:40 | подтверждено | чиним (шаг 5) |
| 05-3 | iceman | Пираты | minor | переполнение `int` id (латентно) | PirateRespawnRules.cs:81 | подтверждено (латентно) | отложено |
| 05-4 | iceman | Пираты | quickwin | нет теста на захваченную базу-исключение | Stage75Tests.cs:531 | подтверждено | чиним (шаг 5) |
| 06-1 | iceman | Сейв | minor | pending-пара с мёртвой станцией проходит Validate/prune | GlobalWarState.cs:412 | подтверждено | чиним (шаг 5) |
| 07-1 | iceman | StationLod | major | планировщик вытесняет станцию из pending-пары | StationLod.cs:418 | подтверждено | чиним (шаг 4) |
| 07-2 | iceman | StationLod | major | исключение alive-check = гибель станции | StationLod.cs:289 | подтверждено | чиним (шаг 4) |
| 07-3 | iceman | StationLod | major | пути гибели не бампают `LiveRevision` | StationLod.cs:281 | подтверждено | чиним (шаг 4) |
| 07-4 | iceman | StationLod | major | fail-closed оставляет осиротевшую S-пару | StationLod.cs:915 | подтверждено | чиним (шаг 4) |
| 07-5 | iceman | StationLod | minor | `AdvanceDematJob`: `now` до try, `_dematJob` залипает | StationLod.cs:736 | подтверждено | чиним (шаг 4) |
| 07-6 | iceman | StationLod | minor | исключение после `FinishStation` -> orphan ship | StationLod.cs:658 | подтверждено (узкое окно) | отложено |
| 08-1 | iceman | Доки | minor | `audit.md` ms/loadMs не из финального лога | 7.5-fleets/audit.md:21 | подтверждено | чиним (шаг 6) |
| 08-2 | iceman | Тесты | minor | нет автотеста runtime-гардов Q113 | BoostManager.cs:685 | подтверждено | отложено (Unity-зависимость) |
| 08-3 | iceman | Тесты | minor | нет автотеста `OnRecordMutated`/живого capture-смоука | StationLod.cs:237 | подтверждено | отложено |
| 08-4 | iceman | Доки | nit | em dash в `breakdown.md` | specs/019-stage7/breakdown.md:170 | не баг (дословная цитата) | отклонено |
| 09-1 | iceman | Совм. 7.4 | minor | NaN-нормализация HP без `OnRecordMutated` | StationLod.cs:323 | подтверждено | чиним (шаг 4) |
| 10-1 | iceman | Совм. 7.1-7.3 | minor | пиратский слот не проверяет зазор до станций | StrategyInitializer.cs:503 | подтверждено | чиним (шаг 5) |
| 10-2 | iceman | Совм. 7.1-7.3 | minor | респавн в уже занятое поле | PirateRespawnRules.cs:59 | подтверждено | чиним (шаг 5) |
| 10-3 | iceman | Совм. 7.3 | minor | устаревшая строка `Tech_World.md:114` про giant | docs/Tech_World.md:114 | подтверждено | чиним (шаг 6) |
| 10-4 | iceman | Совм. 7.3/7.5 | minor | 50ч `Validate` без инвариантов пиратов | SimHarness/Program.cs:748 | подтверждено | чиним (шаг 6) |
| 10-5 | iceman | Совм. 7.5 | minor | theory 16/16 без зазора флот-станция | Stage75Tests.cs:733 | подтверждено | чиним (шаг 5) |
| 11-1 | iceman | Совм. 1-6 | minor | `ConvertToPirates` не проверяет живость станции | WarState.cs:405 | подтверждено | чиним (шаг 5) |
| 11-2 | iceman | Совм. 1-6 | minor | pinned-флоты получают приказы StrategicAI | StrategicAI.cs:127 | намеренно (7.5) | отклонено |
| 12-1 | iceman | Швы Core-мод | major | захват помечает sibling-бои как `captured` | RealBattleTracker.cs:156 | подтверждено (дубль корня 01-3) | чиним (шаг 1) |
| 12-2 | iceman | Швы Core-мод | minor | конвертация станции в пиратов -> ложный `captured` | RealBattleTracker.cs:160 | подтверждено | чиним (шаг 1) |
| 12-3 | iceman | Швы/сейв | minor | неканонический pending-ключ (`F01:F2`) | StrategyUnitKey.cs:48 | подтверждено | чиним (шаг 5) |
| 12-4 | iceman | Runtime | minor | станция в `TryGetLiveShipForUnit` без junk/sim-check | StrategyRuntime.cs:1157 | подтверждено | чиним (шаг 3) |

Итог: 42 строки (0 blocker, 12 major, 25 minor, 3 quickwin, 1 nit, 1 гипотеза); 32 чиним (включая quickwin), 6 отложено, 3 отклонено (намеренное/не-баг), 1 ложная, 1 дубль по корню. План: `../plan.md`.
