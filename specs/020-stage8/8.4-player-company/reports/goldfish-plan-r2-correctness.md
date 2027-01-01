# Goldfish раунд 2, линза корректности: 8.4 (план раунда 3)

Вердикт: 0 blocker / 3 major / 4 minor. Все blocker/major раунда 1 (D1-D10, G-M1/M2/M3, I1-I3, M1-M3 старых швов) в плане раунда 3 закрыты; ниже новые дефекты и недоделанные стыки.

## Major

- major `plan.md:73` — `EconomyRules.GetShipCost(ShipClass.Transport, ...)`: `ShipClass.Transport` не существует (`StrategyRecords.cs:18-24`: `Small/Medium/Large/Civilian`; `ConvoyRules.cs:88` создаёт транспорт как `ShipClass.Civilian`). При буквальной реализации не компилируется. Фикс: `GetShipCost(ShipClass.Civilian, ShipRole.Transport, tuning)`.
- major `plan.md:71,74` — `TransportBlueprintId`/`EscortBlueprintId` валидируются, но никогда не применяются: `CreateConvoyRecord` (`plan.md:74`, `ConvoyRules.cs:57-64,98-118`) всегда выбирает чертёж случайно из `rngSeed`. Выбор кораблей игроком (О-6) молча игнорируется, `ShipRecord.BlueprintId` не совпадает с запросом. Фикс: пробросить optional `transportBlueprintId`/`escortBlueprintId` в `CreateShipRecord`/`CreateShips`/`CreateConvoyRecord` и передать `req.*` при сборке.
- major `plan.md:162` vs `plan.md:107` — тест 9 требует «после капитуляции B - можно» продавать со склада станции, что прямо противоречит D4 (`plan.md:107`: источник «склад станции» только `CoalitionA`, иначе `not-allowed`). Реализация по тесту заново открывает кран чужих складов в деньги компании. Фикс: в тесте 9 ожидать `not-allowed` для B после капитуляции; проверять допустимость B после капитуляции только дляDest/продажи из груза конвоя.

## Minor

- minor `plan.md:19` — упомянут `SyncCompanyMoneyFromPlayer`, которого нет в `StrategyRuntime.cs`/`GlobalWarModeManager.cs` (проверено grep). Фикс: ссылаться на `GetIntegrityHash` (`GlobalWarModeManager.cs:471-486`) и `SyncProfileFromGame` (`:426`).
- minor `plan.md:25,131` + `GlobalWarState.cs:1032,1091` — `MigrateV5ToV6`/`NormalizeStage8` не принимают `playMode`, а план требует при v5-миграции `Company.Money = isMain ? CompanyStartMoney : 0`; без проброса `playMode` из `root` канонический Observer v5-сейв получит 100 000 и упадёт на `ValidateState` (`GlobalWarState.cs:168-171`). Фикс: передать `playMode` из `root["playMode"]` в `NormalizeStage8` (или выставлять Company в `Deserialize` после чтения `state.PlayMode`); поправить `audit.md:42` (там без `isMain`).
- minor `plan.md:132` + `StrategyRecords.cs:270-271` — `CloneForSave` намеренно сохраняет `null Economy`, чтобы не маскировать битый сейв; для `Company` план требует «новый CompanyState» без оговорки про null, из-за чего живое состояние с `Company=null` (fail-closed) может сохраниться как валидное. Фикс: `Company = Company == null ? null! : CloneCompany(Company)`.
- minor `plan.md:13` + `StrategyRuntime.cs:191,205-206` — кламп `money = Math.Max(0, ps.Money)` при раннем `return` на `:191` не сработает, если pending-дельт нет и `ps.Money < 0`. Фикс: вынести кламп/запись `ps.Money` до проверки pending-дельт.

## Проверено / пробелы в тестах

Сверено с исходником: `StrategyRuntime.cs:175-233,358-447,774-781,3325-3358`, `GlobalWarModeManager.cs:318-327,354-374,405-486`, `GlobalWarState.cs:119-185,790-858,1020-1150,1425-1542`, `StrategySim.cs:15-104,525-790,892-999,1296-1342,1861-1925,2241-2276,2418-2531`, `ConvoyRules.cs:56-127`, `ConvoyRoutes.cs:31-190`, `ConvoyRaidRules.cs:16-189`, `ConvoyCycle.cs:35-64,224-289`, `EconomyCycle.cs:14-34`, `PriceTable.cs:18-74`, `StationEconomy.cs:140-177,295-324`, `AutoBattle.cs:67-131`, `WarState.cs:95-113,425-493`, `StrategyEventText.cs:13-67`, `StrategyRecords.cs:10-24,57-75,220-309`, `BlueprintCatalog.cs:13-93`, `FactionModel.cs:66-110,154-166`, `Program.cs:185-239,305-359,1142-1221`. `git status --short`: только `?? specs/020-stage8/8.4-player-company/`, кода 8.4 нет; сборку/тесты не запускал (изменений нет).

В тестах не покрыто планом: команда вне `Update` при отрицательном `ps.Money` с нулевыми pending-дельтами; `CloneForSave` с `Company=null`; `NormalizeStage8` на Observer v5-сейве с `CompanyStartMoney>0`; `TryAssembleConvoy` с явными `TransportBlueprintId`/`EscortBlueprintId` (проверка, что они попали в `ShipRecord.BlueprintId`).
