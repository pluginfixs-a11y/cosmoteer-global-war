# I2 (iceman): инварианты runtime и адаптера при материализации и реальных боях этапа 7

Модель: `opencode-go/iceman-contributor-free`, read-only (файл записан основным агентом из ответа). HEAD `c558c7b`.

Scope: `StrategyRuntime.cs`, `StrategyAdapter.cs`, `StrategyMaterializationPlanner.cs`, `StrategyLifecycleRules.cs`, `StrategySim.cs` (NotifyShipLost/контакты), `StrategyLifecycleTests.cs`, `StrategyTests.cs`.

## Находки

- [major] `StrategyRuntime.cs:337-363,366,884-895` + `StrategyMaterializationPlanner.cs:101-121`: ghost-pinned запись (IsPinned=true, нет живого маппинга) в радиусе выхода не лечится: планер считает её pinned и не материализует/не дематериализует, mixed-demat трогает только mixed. Риск: запись навсегда застревает (сим её пропускает, бюджет занят, контакты как real). Фикс: детектировать pinned-без-live и очищать pin/форсировать demat.
- [major] `StrategyRuntime.cs:503-517,524-549`: preflight при мёртвом маппинге чистит `_shipsByRecordId/_bindings` и сбрасывает `IsPinned/StateBytes/Version`, но не удаляет `ShipRecord` из флота/конвоя и не зовёт `NotifyShipLost`; при `liveCount==0` идёт Fresh-спавн. Риск: воскрешение погибшего корабля при рассинхроне реестра. Фикс: трактовать как потерю записи/удалять из стратегии, не respawn.
- [minor] `StrategyRuntime.cs:772-778,806-807`: ghost-registry (`encoded.Count==0`) чистит только pins, но не снимает `_failedMaterializations/_failedDematerializations`. Риск: залипший backoff/статус. Фикс: чистить оба ключа.
- [minor] `StrategyRuntime.cs:325-361`: permanent-fail записи исключаются из входа планера целиком, поэтому pinned/live вариант стал бы неуправляемым (бюджет/демат). Риск: утечка управления/бюджета в редком состоянии. Фикс: не фильтровать pinned записи из планера.

## Проверено

Кодовые пути runtime/adapter/planner/lifecycle/NotifyShipLost+контакты, тесты lifecycle/materialize.

## Не проверено

Сборка/тесты/SimHarness, реальные бои в игре, многопоточные гонки вне главного потока.
