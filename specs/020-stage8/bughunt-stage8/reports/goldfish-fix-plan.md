# Goldfish: ревью плана фиксов 8.8 (до кода)

Вердикт: 2 major, 2 minor в плане; 5 ключевых вопросов подтверждены, P1/P3/F2(ядро)/P4 accept.

## Находки

- [major] `fix-plan.md:17` (F2), `src/CosmoteerGlobalWar/TunnelManager.cs:352-356` — в no-op ветке `SpeedMultiplier<=1.0001` план очищает `_hasAnyState`/`_anyInside` и `ClearFactors`, но не `ResetStates`: у кораблей остаётся `ShipTunnelState.Inside=true`, поэтому `SuppressAutoCancel` (`TunnelManager.cs:277-295`) вечно подавляет авто-отмену буста, а при повторном включении коридора пропускаются `LogExit`/entry и refresh `SuperFactor`. Фикс: `ClearFactors(); ResetStates(logExit:true, reason:"inactive", now, tick); _hasAnyState=false; _anyInside=false; return;` (как в `iceman-05:11`).
- [major] `fix-plan.md:24` (F10), `src/CosmoteerGlobalWar/GlobalWarState.cs:803-815` — `RemoveAll(w => w == null)` уменьшает `wrecks.Count`, но `ValidateWrecks` (`GlobalWarState.cs:790-794`) требует `WrecksCreated == Salvaged + Expired + Discarded + wrecks.Count`: сейв с null-записью обломка всё равно отклоняется при загрузке. Фикс: при удалении k null сделать `WrecksDiscarded += k` (или `WrecksCreated -= k`) с клампом >= 0 перед подсчётом `maxId`.
- [minor] `fix-plan.md:27` (D1) — D1 уже применён в рабочем дереве: `README.md:20,36` (32 патча, 763 теста), `docs/Tech_Economy.md:153` (763/763, `gw_sim_50h_036.json`), `docs/Tech_Stations.md:44` (`036`); строк `README.md:24,30`, токенов `680` и `760/760` больше нет. Фикс: убрать D1 из списка фиксов, числа обновить один раз после Stage88Tests и нового 50ч-хэша.
- [minor] `fix-plan.md:10,29` (P2) — кэш 600 тиков подключён только к `StrategySim.cs:631,733`; 6 остальных прямых `PriceTable.Build` (`CompanyTrade.cs:57,178`, `CompanyRules.cs:185,338`, `StationMarket.cs:239`) по-прежнему пересобирают всю таблицу на каждую команду (смягчается P3, но не кэшируется). Фикс: либо прокинуть `StrategyTickContext` в командный слой, либо явно оставить в отложенных с перечислением всех 6 точек.

## Проверено без замечаний

- Отклонение двойного money bridge (`fix-plan.md:33`) корректно: grep по `src` показывает `TradeRevenue/TradeCost/ShipyardSpend` только в `EconomyCycle`/`StrategySim`, а `Company.Money` только в `Company*`/`StationMarket`; `AdoptCompanyMoneyBeforeTick` (`StrategyRuntime.cs:248-265,556`) переустанавливает company-кошелёк из `ps.Money` до тика, два моста последовательны. P7 (`_liveRevision++` в `ApplyPlayerMoneyFromEconomy`) допустим,edge: кламп `ps.Money < 0` на `StrategyRuntime.cs:186` тоже меняет деньги без ревизии.
- P1 (`BoostPatches.cs:191` -> после 195): `isSuper` используется только на `:196`, семантика та же. P3 (`PriceTable.cs:34-112`): оба условия чисто OR по дистанции, `WorldVector2.DistanceTo` (`WorldMath.cs:19-24`) симметричен, радиусы/модификаторы сохраняются.
- F2 ядро (`_hasAnyState = anyInside` на `TunnelManager.cs:553`): cleanup/rewind сохраняются (rewind на `:405,435`, слабые CWT, catch на `:549` держит флаг true); замечание относится только к no-op ветке выше.
- P4 (`StationLod.cs:744-752`, `SaveFlushWaitMs=250`): принимаемо — это тот же abandon/timeout путь с `HandleMaterializeFailure` -> transient retry `TransientRetrySimSeconds=5.0` (`StationLod.cs:27,549`); цена при медленном IO — отложить появление станции на 5 сим-с (в смоуке 8.4 `loadMs=134`).
- `Stage88Tests` выполнимы in Core: `EconomyRules.EnsureEconomy`/`ConvoyCycle.TryOrderConvoys` публичны, фикстуры `StrategyInitializer.Create`/`WorldGenerator.Generate` и паттерны rebuild есть в `Stage87Tests.cs:23-29`, `TerritoryTests.cs:349-400`; `TickStations` приватен, поэтому тест F11 идёт через `StrategySim.Tick`.

## Чего нет в тестах и что запускал

- Нет тестов на mod-стороне для `TunnelManager` (`_hasAnyState`/no-op/rewind), `StationLod.FlushJobs` таймаута, `StrategyRuntime.ApplyPlayerMoneyFromEconomy` ревизии, `GlobalWarStateRules.NormalizeWrecksV6` с null-записью + консервацией счётчиков.
- Запускал только чтение файлов, `rg` и `git status/diff/log`; сборку и тесты не запускал (пишут в рабочее дерево) — требует запуска после правок.
