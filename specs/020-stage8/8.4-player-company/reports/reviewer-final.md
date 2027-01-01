# Ревью итерации 8.4 «Игрок как владелец торговой компании» (O-6)

База: 397ecc7 (8.3), все изменения 8.4 в рабочем дереве. Финальная сборка: 0 blocker, 0 major, 2 minor, 2 nit.

| ID | severity | path:line | риск | минимальный фикс |
|---|---|---|---|---|
| R1 | minor | `src/GlobalWar.Core/Company/CompanyCycle.cs:86-93` | Операционный расход (20/корабль) клампится до остатка `company.Money` (`if (spend > company.Money) spend = company.Money;`), поэтому при малом балансе конвой уходит в рейс, заплатив неполную оплату экипажа/топлива, хотя `ConsumeTripSupplies` списывает топливо и снабжение полностью. В отличие от `TryAssembleConvoy` (`no-money`), здесь нет отказа из-за нехватки денег. | До `BuyGood` вычислить `spend = ceil(operating - 1e-4f)` и при `spend > company.Money` вернуть `false` (остаться в `Loading`); передать в `BuyGood` бюджет `company.Money - spend` и списать `spend` без клампа. |
| R2 | minor | `src/GlobalWar.Core/Strategy/StrategySim.cs:1399`, `src/GlobalWar.Core/Strategy/StrategySim.cs:2610` | `companyLostShips` передаётся в `RecordCompanyShipLosses` в порядке входящего списка потерь/индекса без сортировки, а накопление `ShipLostValue` идёт через `Round2` по кораблям. При одном и том же наборе потерь в разном порядке сумма может отличаться на 0.01 (в 8.2 salvage-проход сортируется по `ShipRecordId` явно). | Перед обоими вызовами `CompanyCycle.RecordCompanyShipLosses` добавить `companyLostShips.Sort((a, b) => a.Id.CompareTo(b.Id));`. |
| R3 | nit | `docs/Tech_Economy.md:116,121`; `docs/Tech_Convoys.md:71,74` | Два фактических расхождения с кодом: (1) чертежи компании выбираются через `ConvoyRules.CreateShipRecord` -> `BlueprintCatalog.Pick`/`PickEscort`, а не `BlueprintCatalog.PickForRole` (эффект тот же, но API не вызывается); (2) `ConvoyAlert { FactionId=CoalitionA }` добавляется и при контакте компании с пиратами (`StrategySim.cs:1403-1410,2432-2439`), а не только с не-пиратской враждебной стороной. | В доках заменить `PickForRole` на `CreateShipRecord`/`Pick`/`PickEscort` и убрать «не-пиратской» из описания алерта. |
| R4 | nit | `docs/Tech_Economy.md:128` | Указано «22 [Fact] (23 кейса)», тогда как в `Stage84Tests.cs` 23 `[Fact]` и `dotnet test --filter Stage84Tests` обнаруживает 23 теста. | Исправить «22 [Fact]» на «23 [Fact]». |

## Чего нет в тестах
- Мод-рантайм money-синхронизация (`StrategyRuntime.TryExecuteCompanyCommand`, `AdoptCompanyMoneyOnStart/BeforeTick`, `ApplyCompanyMoneyToPlayer`, `ForceObserverCompany`, MP-заблокировка) не покрыта юнит-тестами: `GameRoot` не линкуется в `GlobalWar.Tests`; проверено чтением кода и игровой сценарий в `audit.md` (не запускался здесь).
- Загрузка v6-сейва Observer/DevShow с ненулевым `StrategyState.Company.Money` (fail-closed `ValidateState`) и ручная торговля через `CompanyCommandRunner` (`assemble|sell|buy|status`) без прямых вызовов Core-функций.
- Перестановка порядка `ShipLoss[]` в `NotifyShipsLost` с несколькими кораблями компании (проверка R2).

## Проверки
- `pwsh -File scripts\build.ps1`: 703/703 тестов пройдено, сборка `GlobalWar.Core` и `CosmoteerGlobalWar` без ошибок; шаг сборки `GlobalWar.SimHarness` упал из-за внешней блокировки `GlobalWar.SimHarness.exe` параллельным 50-часовым прогоном (PID 43068), не из-за кода.
- `dotnet build tests\GlobalWar.SimHarness\GlobalWar.SimHarness.csproj -c Release -o D:\Temp\gw84_reviewer_build`: успешно, 0 ошибок (5 nullable warning на ранее существующих паттернах).
- `dotnet D:\Temp\gw84_reviewer_build\GlobalWar.SimHarness.dll --hours 2 --seed 123456789 --radius 425000 --determinism`: `DETERMINISM ok hash1=hash2=dc0c46ab8294fd40`, `invariants=0 negative=0 nan=0 outside=0`, `COMPANY money=64511 income=3792 expenses=39281 loss=47289.1 sent=4 arrived=3 eventsArrived=3`.
- `dotnet test ... --filter FullyQualifiedName~Stage84Tests`: 23/23.
- Проверено отсутствие `CompanyScenario`, `gw-company`, `COMPANY dev` в `src/`, `tests/`, `mod/`, `docs/`, `README.md` (вхождения остались только в `specs/...` как описание удалённого хука).
