# 8.7 bughunt: core wrecks/anchor/save (iceman-08, 01.01.2027)

Scope: `Stations/AnchorRules.cs,SolarGravityRules.cs,Wrecks.cs`, `Strategy/StrategySim.cs` (8.7 ветки), `Economy/{EconomyCycle.cs,StationEconomy.cs,EconomyTypes.cs}`, `Strategy/{StrategyRecords.cs,StrategyTuning.cs}`, `GlobalWarState.cs` (NormalizeWrecksV6/ValidateWrecks/ValidateTuning/ValidateEconomy), `tests/GlobalWar.SimHarness/Program.cs`. Прочитано: все перечисленные файлы + `specs/020-stage8/8.7-stations/{audit.md,plan.md,game-evidence.md,reports/INDEX.md,reports/iceman-contributor-free-0{1,2,3}-*.md}`, `docs/Tech_{Stations,Economy,Sim}.md`. Закрытое (не дублирую): iceman-01-1..6, iceman-02-*, iceman-03-*, воротные фиксы audit.md (maxId==int.MaxValue guard, WrecksCreated только при создании, mining unload retarget, NormalizeStage8 clamp delay<lifetime, AdoptExisting tag, EverHadAnchor destroyed part, DrainAccumulator reset).

Проверка: чтение кода; команды не запускались (только статический разбор). Самопроверка reviewer — см. конец.

[minor] [src/GlobalWar.Core/Stations/Wrecks.cs:106-115,129-134] — остаточная дыра overflow id: guard ловит только `maxId == int.MaxValue`, но не случай `state.NextWreckId == int.MaxValue` при `maxId < int.MaxValue`. Тогда `next` остаётся `MaxValue`, создаётся wreck с `Id=int.MaxValue`, `NextWreckId` остаётся `MaxValue` (`next == int.MaxValue ? int.MaxValue : next + 1`), запись возвращается; состояние становится невалидным (`NextWreckId <= maxId`, MaxValue<=MaxValue) по `GlobalWarState.ValidateWrecks:785` и `SimHarness:1650`, а `NormalizeWrecksV6:803-805` это не чинит (`NextWreckId < want` ложно). Следующий `AddWreck` уйдёт в guard `maxId==MaxValue` и вернёт `null`, но callers (`EconomyCycle.RecordShipLosses:211-213`, `StrategySim.DestroyStation:2196-2199`) игнорируют `null`: «восстановленная» доля уже вычтена из Lost-учёта (`cost-got` / `lostNow`, см. `RecordShipLosses:203-213`, `DestroyStation:2186-2199`) и теряется из консервации (ни wreck, ни Lost).
→ сценарий: повреждённый/ручной save с `NextWreckId=int.MaxValue` (или естественное исчерпание до MaxValue-1, затем MaxValue) — первая потеря корабля/станции пишет невалидный wreck-id, вторая теряет salvage-долю без учёта; сохранение/SimHarness начинают репортить invariant.
→ минимальный фикс: после вычисления `next` считать переполнение и `if (next == int.MaxValue || next <= 0 && state.NextWreckId == int.MaxValue) { DiscardCargo(state, normalized, wrecksDiscarded: true); return null; }` (точнее: отвергать `next == int.MaxValue` до вставки и в этой ветке учитывать cargo как Lost+discarded, чтобы caller-ы не менялись).
→ риск фикса: низкий, путь экстремальный; важно не сломать нормальный инкремент и не задвоить учёт.
→ проверка: код (гипотеза воспроизводимости через искусственный state; тест не запускался).

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:747-787] — нет проверки консервации счётчиков wrecks (`WrecksCreated == WrecksSalvaged + WrecksExpired + WrecksDiscarded + activeCount`) при валидных по отдельности неотрицательных значениях.
→ сценарий: ручная правка/битый save ставит `WrecksCreated=0` при непустом `Wrecks` и/или `Salvaged=5` — `ValidateState` и `SimHarness` (проверяет только >=0 на `Program.cs:1626`) принимают состояние, метрики/диагностика врут.
→ минимальный фикс: в `ValidateWrecks`/`ValidateEconomy` и в SimHarness mirror добавить проверку равенства счётчиков активным+терминальным; учитывать long/int.
→ риск фикса: низкий; может отбраковать уже повреждённые сейвы (что желательно).
→ проверка: код.

[minor] [src/GlobalWar.Core/Strategy/StrategySim.cs:781-796] — `DropLostConvoy` (no-endpoints/no-field) пишет economy/company/cargo-loss и эмитит `convoy-lost` raid-event, но не эмитит per-ship `StrategyEventKind.ShipLost` (в отличие от `NotifyShipsLost:2689-2722`, который пишет ShipLost на каждый корабль перед удалением/convoy-lost).
→ сценарий: trade-конвой дропнут по `no-endpoints` или mining по `no-field` — журнал событий теряет N записей ShipLost; потребители событий/статистики по ShipLost недосчитают потери, хотя economy/wreck учёт уже есть (после iceman-03-1).
→ минимальный фикс: перед удалением конвоя эмитить ShipLost по `convoy.Ships` (в порядке как в списке или по Id — согласовать с NotifyShipsLost контрактом) либо переиспользовать общий helper.
→ риск фикса: низкий/средний для порядка событий (добавит события); тесты на точный event-stream могут потребовать обновления.
→ проверка: код.

Самопроверка: reviewer (`opencode-go/iceman-contributor-free`, та же модель, ses_d2f357cd1ffe4cYOeeWRaeGEO2) подтвердил 3/3; поправлены ссылки строк (Wrecks 106-115,129-134; RecordShipLosses 211-213/203-213).

Итого: blocker 0, major 0, minor 3, quickwin 0, nit 0. Не проверялось: запуск тестов/SimHarness/build (код не менялся), реальные save с переполнением id.