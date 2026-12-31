# 7.5 ↔ 7.6 seam audit (iceman-09)

Scope: `breakdown.md` §7.5/§7.6, `7.5-fleets/{plan,audit}.md`, `7.6-observer/{plan,audit}.md`, код: `StrategySim.cs`, `RealBattleTracker.cs`, `AutoBattle.cs`, `StrategyMaterializationPlanner.cs`, `StrategyRecords.cs`, `StrategyRuntime.cs`, `StationLod.cs`, `FleetCommandRules.cs`/AI references, `CombatPatches.cs`, `StrategyAdapter.cs`.
Out of scope (по задаче): 7.7 перф, 7.8, MP, отложенные minor из `bughunt-7.6-prewave/audit.md`.

## Findings (after reviewer)

[minor] [src/GlobalWar.Core/Strategy/StrategySim.cs:729-733,831-834,958-999,996-997,1046-1061] — breaking pending-пара (7.6) может выпасть из `PendingPairs` не через штатный `CloseCompletedBreaks` (оба unpinned), а через `IntersectWith(nearPairs)` при капитуляции A/B, пока обе стороны ещё pinned. Hostile-guard режет break-keep до `HasPendingBreak` (`729-733` fleet-fleet, `831-839` station contact), keep-block режет по hostility/cooldown (`966-973`, `974-981`). При капитуляции `WarSystem.IsHostile` = false, `FactionModel.BaseHostile` = true (`WarState.cs:118-130`, `FactionModel.cs:199-213`) — пара теряется из `nearPairs`. **Но** safety-net `breakingAtStart -> BrokenPendingScratch` (1046-1055) всё равно помечает её для silent close, и `RealBattleTracker.Sync` закрывает тихо (`RealBattleTracker.cs:116-119,177-179`) — спурного `RealBattleResolved` нет (подтверждено вложенным reviewer).
-> Сценарий: реальный бой/осада A vs B вышел из 35 км (пара в `PendingBreaks`, pinned), в окно до демата случилась капитуляция коалиций. Пара уходит из `PendingPairs` раньше фактического unpin.
-> Побочный эффект: `PrunePendingMeta` (997/1061, 2228-2231) снимает `PendingBreaks/Grace` до фактического unpin; forced-demat уже не помечен как breaking, но обычный radius-demat (планер, шаг 1) всё равно снимет pinned вне 35 км, а трекер уже закрыт silent. Грязный переход, не штатный break-path.
-> Минимальный фикс: держать breaking-пару в `nearPairs` независимо от hostility/cooldown/order (или не чистить breaking meta при этом пути), чтобы CloseCompletedBreaks закрыл её штатно после unpin.
-> Риск фикса: малый.
-> Проверка: код + nested reviewer (`opencode-go/iceman-contributor-free`, ses_d34874296ffeX9d2HqyyV29uSr) — NOT CONFIRMED как major (silent close срабатывает), нюанс подтверждён.

[minor] [src/GlobalWar.Core/Strategy/StrategySim.cs:1187-1204,826-839,966-981] — station-pair: `TickStationSieges` при non-hostile materialized station делает `ResetOrder` (1194-1204) без чистки pending/breaking пары. Это блокирует station-contact keep (`826-839`, требует Attack+TargetStationId) и keep-block (`966-981`), усугубляя finding #1 для station-pair. Итог тот же: пара ловится `BrokenPendingScratch` safety-net (silent close), не даёт `RealBattleResolved`, но теряет штатный breaking-marker до unpin.
-> Сценарий: breaking station siege pair, капитуляция/потеря hostility, ResetOrder, следующий TickContacts роняет пару через IntersectWith.
-> Минимальный фикс: общий с #1 (удерживать breaking pair в nearPairs) или не `ResetOrder`/явно чистить пару безопасным путём при pending/breaking.
-> Риск фикса: низкий-средний (station order переход).
-> Проверка: код + reviewer (тот же) — NOT CONFIRMED как major.

## Checked (no issue found)

- `RealBattleTracker.Sync`: silent set (`_brokenPairsScratch` + `PendingBreaks`) подавляет и resolution, и re-open для breaking-пары; обычная пара с потерями/`damaged` закрывается с resolution, если не в silent (`RealBattleTracker.cs:112-203`) — соответствует требованию.
- `SyncRegistry` копит `_brokenPairsScratch` за кадр, передаёт silent в Sync, чистит после Sync (`StrategyRuntime.cs:300-324,2680-2725`).
- `StrategyMaterializationPlanner`: `IsBreaking` форсирует demat до pending/radius и запрещает remat; pending не dematится обычным путём; `IsCritical` только eviction phase.
- `StrategyRuntime`: breakingKeys/pendingKeys передаются; mixed demat уважает breaking; cancel in-flight mat job on record-gone/out-of-zone; fail-closed breaking demat после 3 попыток; broken scratch собирается после каждого Tick.
- `AutoBattle.Apply` очищает `StateBytes/StateBytesVersion` у выживших (128-160) — stale snapshot после абстрактного боя не остаётся.
- `StrategySim.ResolveRealBattle` снимает пару/grace/break, ставит `RealBattleCooldownTicks`, пишет `RealBattleResolved`.
- `StationLod`: breakingIds исключают busy/pending-защиту и форсят demat; in-flight `_matJob` отменяется при breaking/out-of-zone.
- `CombatPatches.cs`, `StrategyAdapter.cs`: просмотрены на предмет 7.6-связанных регрессий pinned/StateBytes/команд — явных регрессий не увидел (поверхностно).

## Notes

- Отчёт без запуска тестов/SimHarness (только чтение кода).
- Вложенный reviewer: `opencode-go/iceman-contributor-free` (ses_d34874296ffeX9d2HqyyV29uSr) — обе исходные major опровергнуты как спурный RealBattleResolved (silent safety-net срабатывает); понижение до minor оставлено по факту грязного break-path.

## Checked (no issue found)

- `RealBattleTracker.Sync`: silent set (`_brokenPairsScratch` + `PendingBreaks`) подавляет и resolution, и re-open для breaking-пары; обычная пара с потерями/`damaged` закрывается с resolution, если не в silent (стр. 112-179, 171-203) — соответствует требованию.
- `SyncRegistry` копит `_brokenPairsScratch` за кадр, передаёт silent в Sync, чистит после Sync (2680-2725) — порядок ок.
- `StrategyMaterializationPlanner`: `IsBreaking` форсирует demat до pending/radius и запрещает remat (231-256, 341-355, 375-388); pending не dematится обычным путём (241-245). `IsCritical` только для eviction phase (291-340). Ок.
- `StrategyRuntime`: breakingKeys/pendingKeys строятся и передаются; mixed demat уважает breaking (2361-2395 по grep), cancel in-flight mat job on record-gone/out-of-zone (1690-1735), fail-closed breaking demat после 3 попыток (1811-1895), broken scratch собирается после каждого Tick (309-324).
- `AutoBattle.Apply` очищает `StateBytes/StateBytesVersion` у выживших (128-160) — устраняет stale snapshot после абстрактного боя (7.6). Потери по descending power, корректный clamp.
- `StrategySim.ResolveRealBattle` снимает пару, grace/break, ставит `RealBattleCooldownTicks`, пишет `RealBattleResolved` (1748-1778). CaptureStationByShip/DestroyStation/RemovePendingForUnit чистят pending (через RemovePendingForUnit/PrunePendingMeta) — не проверял каждую строку, но точки видны.
- `StationLod`: breakingIds исключают busy/pending-защиту и форсят demat; in-flight `_matJob` отменяется при breaking/out-of-zone (431-463, 719-730).
- `CombatPatches.cs`, `StrategyAdapter.cs`: просмотрены на предмет 7.6-связанных регрессий pinned/StateBytes/команд — явных регрессий не увидел (поверхностно; без прогона тестов).

## Notes

- Отчёт без запуска тестов/SimHarness (только чтение кода). Окно проверки: локальные рассуждения по исходнику.
- Вложенный reviewer запрошен (см. итог в чате/ниже по процессу).
