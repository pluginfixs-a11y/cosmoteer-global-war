# Финальное ревью 8.1 (итерация 027), база `6b2d6d8`

blocker/major: находок нет.

- minor `specs/020-stage8/breakdown.md:72-80` — чекбоксы 8.1 остались `[ ]` и нет строки статуса, хотя `audit.md:7,37`, `AGENTS.md:17`, `Tech_Sim.md:220` заявляют 8.1 реализованным (то же поднимал `reports/bughunt-post-drift.md:7`, но ошибочно пометил исправленным); фикс: `[x]` + строка статуса с числами 8.1.
- minor `docs/Tech_Economy.md:78`, `docs/Tech_Sim.md:222`, `specs/020-stage8/8.1-economy-core/audit.md:19`, `AGENTS.md:17` — «`EconomyTests` 14 методов», в файле 15 `[Fact]` (635+15=650); фикс: заменить 14 на 15.
- nit `src/GlobalWar.Core/Economy/DepositRules.cs:117`, `src/GlobalWar.Core/Economy/StationEconomy.cs:266` — `maxId + 1` при `Id == int.MaxValue` переполняется в `int.MinValue`/`1` (дубль `Id`, отказ `ValidateEconomy`); фикс: `if (maxId >= int.MaxValue)` guard до сложения в обоих местах.
- nit `src/GlobalWar.Core/Economy/StationEconomy.cs:296` — `AdvanceShipOrders(null, tick)` даёт `NullReferenceException` в отличие от соседних методов; фикс: `if (state == null) return done;` или `ArgumentNullException`.
- nit `tests/GlobalWar.SimHarness/Program.cs:1247-1250` — зеркальная `ValidateEconomy` не сверяет `deposit.Ore` с рудой поля, тогда как `GlobalWarStateRules.ValidateEconomy:454` сверяет; фикс: добавить `DepositRules.OreForField` для проверенного `FieldId`.

Чего нет в тестах (конкретные сценарии): `BuildIndex` с null/дублями; `TickDeposits` с удалением чужих полей; `PriceTable` с пиратским `ConvoyRecord` (покрыт только `FleetRecord`); `TryPlaceOrder` при `NextOrderId == int.MaxValue` и насыщении `ReadyTick`; `LoadGood` с 2 транспортами и двумя товарами (покрыт 1 транспорт).

Проверено по исходникам: `Economy/*.cs`, `StrategySim`/`StrategyRecords`/`StrategyTuning`/`StrategyInitializer`, `GlobalWarState.cs` (v1-v6 цепочка, `NormalizeStage8`, `ValidateEconomy`/`ValidateTuning`), `GlobalWarModeManager.cs`, `EconomyTests.cs`, механические правки 7 тестов, `SimHarness/Program.cs`, `Tech_Economy.md`, `Tech_Sim.md` §20, `audit.md`, `breakdown.md`, `AGENTS.md` (60 строк), `README.md`. Сверка фактов: `D:\Temp\gw_sim_50h_027.json` (`stateHash=199755aad5b5c19a`, `invariants/negative/nan/outside=false`, все 12 `resources`, `economyDepositOre=680000`, `tickAvgMs=0.1277`, `tickP99Ms=0.2772` совпали), `D:\Temp\gw78_final_smoke.log` (`STATE migrated v5->v6 ... economy=init`, `MODE loaded schemaVersion=6`, `PATCHES applied=30 failed=0`, `adopt tagged=83 stale=0`), DLL `build\mod\GlobalWar.dll` 417792 Б `0C894DC2...` и `A_GlobalWarCore.dll` 320512 Б `E0D70CA9...` совпали.

Не проверено (по заданию сборку/тесты/игру не запускал): 650/650, `DETERMINISM ok` (в JSON-отчёте такого поля нет, только консольный вывод), отсутствие строк `SCENE`/`DEV77`/`gw-scene` в DLL.
