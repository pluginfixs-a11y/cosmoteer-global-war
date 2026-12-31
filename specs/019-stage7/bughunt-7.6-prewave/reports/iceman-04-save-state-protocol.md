# Bughunt 04 — сейв/валидация/протокол (база b696ce8)

Область: `GlobalWarState.cs` (v1-v4, миграции, Serialize/Deserialize, Validate/ValidateStrategy, PruneUnknownPendingPairs, IntegrityHash), `MPStrategyInputV1.cs`, `StrategyProtocol.cs`, `StrategyHash.cs`, `StrategyRecords.cs`, `GlobalWarStateTests.cs`. Проверено: чтение исходников на b696ce8 + сверка с `specs/019-stage7/bughunt-7.5/audit.md` и `reports/INDEX.md` (06-1/12-3 уже закрыты). Self-reviewer (`reviewer`, model=`opencode-go/iceman-contributor-free`, ses_d36455858ffecGv8iUdE1jirIY) подтвердил 4/4 находки и отсутствие дублей; расхождений нет.

## Находки

[major] [src/CosmoteerGlobalWar/GlobalWarState.cs:733-763] — `MigrateV3ToV4` делает `RemoveNullProperties(cleaned)` по всему дереву strategy, а не только по stage-6 полям. Любое `null` у не-nullable поля (позиция/health/id/enum-число и т.п.) удаляется и при десериализации становится C# default (Vector2.Zero/0/0f/false), который может пройти `ValidateState`. → Сценарий: повреждённый/ручной v3-сейв с `"position": null` у флота/корабля/станции после миграции 3->4 загружается как валидный, сущность телепортируется в (0,0) (тихая порча данных вместо отказа). → Минимальный фикс: удалять null только для whitelist stage-6 ключей (`defense`,`destroyedAtTick`,`captureImmuneUntilTick`,`targetStationId`,`huntPlayer`,`lastOrderTick`,`controlA`,`controlB`,`fullControlTicks`,`ownerSinceTick`,`factions`,`war`,`tuning`,`reputation`,`news`,`stats`,`lastBattleSummary`) либо только там, где v4 допускает отсутствие/nullable; неизвестные null-поля не затирать. → Риск фикса: средний (список ключей надо сверить со схемой v3/v4; слишком узкий whitelist снова сломает легитимный v3). → Проверка: код (гипотеза по runtime-поводу подтверждена чтением; нужен тест миграции v3 с `position:null`).

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:371-396] — `ValidateStrategy` проверяет события/`LastEventId < ev.Id`, но не проверяет `strategy.LastEventId < 0`. → Сценарий: сейв без событий и `lastEventId = -1` проходит Validate/Deserialize; первый `StrategySim.AddEvent` делает `++state.LastEventId` и выдаёт id 0 (`b696ce8` StrategySim.AddEvent: `Id = ++state.LastEventId`), а ValidateStrategy потом отвергает событие (`ev.Id <= 0`) — ловушка порчи на первом новом событии. → Минимальный фикс: добавить `if (strategy.LastEventId < 0) errors.Add("strategy.lastEventId must be >= 0");`. → Риск фикса: низкий (отсекает только невалидное состояние). → Проверка: код.

[minor] [src/GlobalWar.Core/Strategy/StrategyProtocol.cs:143-146] — `StrategyAuthority.ValidateDelta` считает payload непустым через `string.IsNullOrEmpty(op.Json)`, поэтому whitespace-only (`"   "`) для non-Remove проходит валидацию, но парсится с ошибкой ниже по стеку. → Сценарий: хост/клиент (этап 13) получает delta с whitespace JSON → вместо чистого `InvalidPayload` reject получаем исключение/грязный отказ на разборе. → Минимальный фикс: заменить на `string.IsNullOrWhiteSpace(op.Json)`. → Риск фикса: очень низкий. → Проверка: код.

[quickwin] [tests/GlobalWar.Tests/GlobalWarStateTests.cs] — нет теста на отрицательный `LastEventId` (и на whitespace-only JSON в delta). → Сценарий: регресс валидации LastEventId не ловится автотестом. → Минимальный фикс: добавить кейс `LastEventId = -1` → `ValidateStrategy` содержит ошибку; отдельно тест на `ValidateDelta` с `"   "`. → Риск фикса: нулевой. → Проверка: код (отсутствие покрытия).

## Не дублирую (уже в audit/INDEX)
06-1 (dead-station pending pair prune/validate), 12-3 (каноничность pending key), 03-1/03-2/03-3, 07-*.

## Не проверено
- Поведение STJ при реальной загрузке v3 с `position:null` не прогонял тестом/рантаймом (гипотеза подтверждена чтением кода миграции).
- `StrategyProtocolTests.cs` в b696ce8 не найден (путь из задания не содержит), поэтому отсутствие теста на whitespace JSON отмечено только по чтению `StrategyAuthority`/GlobalWarStateTests.
