# Bughunt 7.6 prewave: StationLod / Adapter (iceman-03)

- База: `b696ce8` (`git show b696ce8:<path>`). Код не менялся.
- Область: `src/CosmoteerGlobalWar/Strategy/StationLod.cs`, `src/CosmoteerGlobalWar/Strategy/StrategyAdapter.cs`, `src/GlobalWar.Core/Strategy/StationLod.cs`, `src/GlobalWar.Core/Strategy/StrategyMaterializationPlanner.cs`.
- Уже учтено (не дублирую): audit/INDEX 7.5 — 07-1..07-5, 09-1, 03-1 (deferred), 03-3 (deferred), 04-2, 07-6 (deferred), 11-1.
- Проверено: adopt/stale/demat/remat/owner/HP/junk/despawn/fail-closed/busyIds/LiveRevision, CaptureSummary/Encode/Decode/CreateShip fallback, planner keep/evict/busy, runtime wiring (OnRecordMutated, RefreshSummaries, RunPass/FlushJobs).

## Находки

[minor] [StationLod.cs:871] — `FinishStation` заменяет AI без dispose старого (`ship.AI = new ShipAI(aiRules);`) → при повторных materialize/demat циклах утечка старого `ShipAI`/модулей (blueprint-ship может иметь дефолтный AI). Сценарий: станция входит/выходит из радиуса LOD много раз за сессию. → Минимальный фикс: перед назначением сохранить `old = ship.AI`, обнулить `ship.AI`, dispose old в try/catch (паритет с `AttachFleetAi`, StrategyAdapter.cs:120-147). → Риск фикса: низкий, локальный. → Проверка: код (паритет) | гипотеза по реальному утечному объёму.

[minor] [StationLod.cs:751-756] — ветка `DematerializeStation` при отсутствии binding ставит `record.IsMaterialized = false` и возвращает, но не вызывает `OnRecordMutated` и не чистит `_failedMaterializations/_failedDematerializations` → stale флаг чинится молча: LiveRevision/IntegrityHash не бампается, backoff-карты могут остаться грязными. Сценарий: запись помечена materialized, но binding потерян (рассинхрон); planner ставит демат, флаг обнулится без ревизии. → Минимальный фикс: после мутации вызвать `OnRecordMutated?.Invoke()` и убрать id из обеих failure-карт. → Риск фикса: низкий. → Проверка: код.

[minor] [StationLod.cs:812-818] — ветка AdvanceDematJob "removed but threw" (корабль уже удалён, но далее бросило исключение) делает `Unbind(removeShip:false)`, ставит `record.IsMaterialized = false`, чистит только `_failedDematerializations`, без `OnRecordMutated` → мутация IsMaterialized не учтена в LiveRevision (HP мог быть обновлён и забампан ранее на 781-783), `_failedMaterializations` остаётся. Сценарий: remove прошёл, затем исключение в хвосте demat. → Минимальный фикс: вызвать `OnRecordMutated?.Invoke()` после `record.IsMaterialized = false;` и при необходимости чистить обе failure-карты. → Риск фикса: низкий. → Проверка: код.

[minor] [StationLod.cs:589-592] — `StartMaterialize` отклоняет `record.IsMaterialized || _bindings.ContainsKey(stationId)` как `"record missing"`; для этого reason `HandleMaterializeFailure` (StrategyLifecycleRules.ShouldRecordFailure=false) не ставит permanent/backoff, а только чистит failure. Но при stale `IsMaterialized=true` без binding станция может стать нематериализуемой: planner шаг 1 (StationMaterializationPlanner.cs:200-214) держит materialized+alive+in-radius в kept, шаг 3 (244) пропускает `IsMaterialized` в кандидатах => не дематнет и не рематнет. Сценарий: гипотетический stale-флаг (IsMaterialized=true, binding нет, в радиусе, жива) — StartMaterialize будет отказывать каждый pass. → Минимальный фикс: для `IsMaterialized && !_bindings.ContainsKey(stationId)` сбросить `record.IsMaterialized=false` (+OnRecordMutated) и дать обычный путь materialize. → Риск фикса: средний-низкий (не трогать случай с живым binding). → Проверка: гипотеза (естественный путь к stale-флагу в b696ce8 не найден; defensive).

[minor] [StationLod.cs:775-778,809] — в `AdvanceDematJob` `now` инициализируется 0.0 и читается из `game.Sim.LogicalTime.Seconds` внутри try; если это чтение бросит, catch выставит backoff `now + TransientRetrySimSeconds` (~5s от 0) → retry демата станет немедленным. Сценарий: редкий throw при доступе к Sim/LogicalTime в демате живого корабля. → Минимальный фикс: читать `now` до try или использовать безопасный fallback в catch. → Риск фикса: низкий. → Проверка: код.

## Не подтверждено / не баг

- Partial mutation `CaptureSummary` на throw — уже в audit 03-1 (deferred).
- `ClearAttackTargetForSnapshot` сбрасывает только confirmed AttackCommand — соответствует назначению (snapshot).
- Окно «смерть после SyncLive до demat в том же pass» не подтверждено: sim не тикает внутри strategy pass.

## Счёт

- blocker: 0
- major: 0
- minor: 5
- quickwin: 0
- nit: 0

## Самопроверка

- Reviewer (`opencode-go/iceman-contributor-free`, ses_d3643a0efffecu2atOmAdgd4eE): 1,2,5 confirmed; 3 confirmed с уточнением (чистится только `_failedDematerializations`); 4 механика deadlock подтверждена, но «permanent backoff» неверно (ShouldRecordFailure=false для record-missing) — исправлено в тексте. Прямого покрытия этих 5 в audit 7.5 не видно.
