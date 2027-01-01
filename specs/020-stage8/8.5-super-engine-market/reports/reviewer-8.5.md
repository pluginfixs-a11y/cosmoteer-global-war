# Reviewer 8.5 (итерация 031)

**Итог: 0 blocker / 0 major, 2 minor, 2 nit.**

## Находки

- minor, `src/GlobalWar.Core/Economy/StationMarket.cs:109-148`: маска фракции применяется раньше маски типа, поэтому `Deposit` фракций 0/1 (70-80% реальных депозитов, `WorldGenerator.cs:316-320`, `StrategyInitializer.cs:53-69`) получает пустой список товаров, хотя `requirements.md:61` задаёт «Deposit - только ore» (аналогично Hub для фракции 4). Фикс: для `Deposit` (ore) и `Hub` (trade goods) проверять тип до маски фракции, кроме пиратов/нейтрала, либо явно зафиксировать приоритет пересечения в требованиях.
- minor, `src/GlobalWar.Core/Company/CompanyCycle.cs:117-141` (pre-fix M-02): `cost`/`paid` считаются по округлённому `qty` до `TakeStock`, а оплата списывается по `qty` даже если `taken < qty` (склад с >3 знаками допустим: `ValidCargo`, `GlobalWarState.cs:1045`, `Round3` округляет вверх), то есть переплата при дробном остатке; до правки платили по `taken`. Фикс: считать `cost`/`paid` из `MathF.Min(qty, available)` до `TakeStock` и перепроверять `paid <= payLimit`.
- nit, `src/CosmoteerGlobalWar/GlobalWarState.cs:1275`: при `MarketMidPhaseTick > 108000` и невалидном `MarketLatePhaseTick` `NormalizeStage8` подставляет дефолт 108000 < mid; валидация reject-only (`ValidateTuning`, `:941`), но нормализация не восстанавливает валидность. Фикс: `t.MarketLatePhaseTick = Math.Max(d.MarketLatePhaseTick, t.MarketMidPhaseTick);`.
- nit, `src/GlobalWar.Core/Economy/StationMarket.cs:288-294`: при дробном тюнинге `SuperEngineBasePrice` (например 25000.01 x 3) `cost=75000.03`, а списывается `paid=75001`; `CompanyCommandResult.Amount` и лог `COMPANY op=buy-engine amount=` расходятся с дельтой кошелька (дефолтная цена 25000 точная). Фикс: возвращать `paid` как `cost` или округлять базовую цену до целых.

## Чего нет в тестах

- `StationMarket.Build` на реальной коалиционной `Deposit` / `Hub` фракции 4 (приоритет kind vs faction).
- `CompanyCycle.BuyGood` при запасе станции с >3 десятичными знаками (сверка `paid` и `taken`).
- `NormalizeStage8` при `MarketMidPhaseTick > 108000` с невалидным `MarketLatePhaseTick`.
- Дробный `SuperEngineBasePrice`: совпадение `cost`/`Amount` и фактической дельты `Money`.
- Живой save/load посередине рейса с `HasSuperEngine` + `TripStartTick` (юнит-roundtrip есть, в живом `.test-run` не проверено).

## Проверено

- Прочитаны целиком все изменённые/новые файлы, `Stage85Tests`, `StrategyRuntime.TryExecuteCompanyCommand`, `CompanyMoneyRules`, `StationEconomy`, `StrategyInitializer`, `WorldGenerator`, `StrategyHash`, `GlobalWarState` (валидация/миграции), доки и `audit.md`.
- Мысленно прогнаны: атомарность `TryBuy`/`TrySellSuperEngine` и `TryAssembleConvoy` (cost/revenue=0, без мутаций при отказе), разбор `Amount` (NaN/Inf/дроби), старые v6-сейвы без новых полей, `ConvertToPirates` (сброс флага), NPC-ролл и детерминизм, счётчики рейсов/расхода, инвариант owned=bought-sold-sent, деньги Main через `CommandResult`, отсутствие dev-хуков в `src/`.
- Сборка, тесты и SimHarness **не запускались** по условию задания (только чтение); числа 50 ч и 723/723 взяты из `breakdown.md`/`audit.md`, не перепроверены запуском.
