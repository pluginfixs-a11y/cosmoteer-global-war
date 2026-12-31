# bughunt-post-schema-money (8.2)

[major] src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:187-189 — базлайны TradeRevenue/TradeCost/ShipyardSpend сдвигаются на полное rev/cost/spend каждый тик даже если ApplyIncome/ApplyExpense округлили дельту в 0, поэтому дробная выручка (<0.5) теряется навсегда и деньги игрока занижаются → обновлять базлайн только если дельта реально изменила money (или достигнут clamp 0/MaxMoney), иначе копить остаток; риск: повторные no-op дельты до накопления порога 0.5, но итоги кумулятивны.

[minor] src/CosmoteerGlobalWar/GlobalWarModeManager.cs:457 — FillSaveHeaderInfo берёт _cachedMoney, который SyncProfileFromGame обновляет до _strategy.Update, поэтому Credits в заголовке сейва отстают на кадр от ApplyPlayerMoneyFromEconomy → после _strategy.Update выставить _cachedMoney = State.Profile.Money; риск низкий.

[minor] tests/GlobalWar.SimHarness/Program.cs:1338 — зеркало валидации не проверяет лимит ShipyardBuiltByFaction <= Tuning.ShipyardMaxNewShipsPerFaction (код проверяет), harness может пропустить регрессию cap → добавить цикл с cap из tuning; риск низкий.

[minor] src/GlobalWar.Core/Strategy/StrategySim.cs:221 — EnsureSortedLists обращается к s.Id/f.Id без null-check; при повреждённом списке со null будет краш вместо отчёта → добавить защиту или валидацию; риск: скрыть баг данных.

[quickwin] src/CosmoteerGlobalWar/GlobalWarState.cs:1374 — NormalizeEconomyV6 не создаёт Economy при null (ValidateState отклонит сейв); для совместимости можно создавать пустой EconomyState как в NormalizeStage8, но это может маскировать коррупцию — уточнить у владельца.
