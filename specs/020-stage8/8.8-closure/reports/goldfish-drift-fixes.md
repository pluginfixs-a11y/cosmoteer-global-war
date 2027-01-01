# Goldfish drift-check 8.8: сверка фиксов с планом

Прочитано: `fix-plan.md` (P1-P7, F1-F11, D1, отклонено/отложено), `reports/goldfish-fix-plan.md`, `8.8-closure/plan.md`, `breakdown.md` §8.8, `git diff -- src tests`, `tests/GlobalWar.Tests/Stage88Tests.cs`, вызываемые точки (`EconomyCycle.Prices`, `PriceTable.Build`, `StationLod.AdvanceMatJob/FlushJobs`, `TunnelManager.Tick/ResetStates`, `GlobalWarStateRules.ValidateWrecks/NormalizeWrecksV6`, `StrategicAI.StationUnderThreat`, `StrategyRuntime.ApplyPlayerMoneyFromEconomy`, `ConvoyCycle.TryOrderConvoys`, `CompanyCycle.LoadCompanyCargo`). Исключены Temporary dev-хук `Dev/Stage88Scenario.cs` + вызов в `GlobalWarModeManager.cs:380` и отложенные шаги 5-6.

Итог: 0 blocker, 0 major, 2 minor, 1 nit. Все P1-P7, F1-F11, D1 и оба Goldfish major (F2 no-op, F10 консервация) реализованы; запланированные тесты P5/P6/F11 на месте (+2 внеплановых на F4/F10); внепланового scope creep и противоречий плану в `src`/`tests` нет; список отклонено/отложено честен (ни один пункт не затронутPartial).

## Находки

- [minor] `tests/GlobalWar.Tests/Stage88Tests.cs:1-148` (F5, `src/GlobalWar.Core/Convoys/ConvoyCycle.cs:102`) — нет теста на `ShipyardSpend` по фактически взятому `taken` (покрыты P5/P6/F11/F4/F10; запись `fix-plan.md:29` «(F5/P5)» неоднозначна). Фикс: добавить `[Fact]` с запасом станции меньше запроса и сверить `ShipyardSpend == taken * PriceAt(...)`.
- [minor] `specs/020-stage8/bughunt-stage8/fix-plan.md:27` (D1) — пункт оставлен в таблице «Подтверждено, чиним» вопреки `reports/goldfish-fix-plan.md:9` («убрать D1 из списка фиксов»); в `README.md:36`, `docs/Tech_Economy.md:153`, `docs/Tech_Stations.md:63` всё ещё 763 теста и `gw50h_036`, тогда как `Stage88Tests` добавляет 5 (768). Фикс: вынести D1 в применённое с пометкой «числа обновить на шаге 6 после `gw50h_038`» (обновление доков само запланировано, не код).
- [nit] `src/CosmoteerGlobalWar/GlobalWarState.cs:436-440` (F3) — `HashSet` пропускает `grace.Pair == ""`, тогда как прежний `string.Equals` сравнивал пустую строку; на валидных ключах `seenPairs` расхождения нет. Фикс: убрать `!string.IsNullOrEmpty` для буквальной эквивалентности.

## Ответы по пунктам запроса

1. Неполных/иначе реализованных пунктов нет; единственный пропуск теста — F5 (minor выше).
2. Внеплановых правок в `src`/`tests` нет (кроме игнорируемого dev-хука); P6 реализован ранним возвратом из `TryOrderConvoys` вместо локального пропуска перед `NextConvoyOrderId++` — эффект эквивалентен (`EnsureEconomy` вызывается до guards, `ConvoyCycle.cs:33-35`).
3. Рисков сверх одобренных в `goldfish-fix-plan.md` нет: P2 (600-тик кэш цен в `StrategySim.cs:634,737`) и P4 (`StationLod.cs:753`, 250 мс + transient retry) несут оговорённую плату; `F9` (`GlobalWarState.cs:1800`) только переносит активацию туннелей с первого `TunnelSim.Tick` на загрузку.
4. Отклонено/отложено (`fix-plan.md:31-38`) честно: `WreckRuntime`, `CompanyTrade`, `CompanyRules`, `StationMarket`, `Territory`, `AlignTick`, `SyncLivePositions`, `StationLod.Reset` в диффе не изменены; P7 меняет только `_liveRevision`, не мосты денег.

Не проверено: сборка/тесты/50 ч не запускал (пишут в рабочее дерево) — требует запуска основным агентом.
