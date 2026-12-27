# 013-07: iceman — регрессия незакоммиченных правок 013 (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only. Волна 2.

**Scope:** `git diff` (27 файлов, +500/-44) на `D:\work\cosmoteer-global-war` (HEAD ff65952, dirty). Прочитан diff + полный контекст `StrategySim.cs`, `StrategyRuntime.cs`, `StrategyAdapter.cs`, `RadarSystem/Geometry/Types/WorldRadarSources.cs`, `RadarRuntime.cs`, `WarMapGui.cs`, `GlobalWarState.cs`, `GlobalWarModeManager.cs`, `BoostConfig.cs`, `ModEntry.cs`, `WarState.cs`, изменённые тесты.

## Находки

- [major] `src/GlobalWar.Core/Strategy/StrategySim.cs:885-903` — retarget потерянной станции защищает от коллапса только ветку `ToStationId` (exclude `FromStationId`), но не ветку `FromStationId`. Кейс: `From==lost`, `To==единственная живая станция того же владельца` → From переназначается на To, To не трогается (не lost), итог `From==To` и конвой крутится load/enroute/arrive/unload/return по одному и тому же узлу. Фикс: при ретаргете From исключать `convoy.ToStationId` (`NearestLiving(..., excludeId: convoy.ToStationId)`), симметрично To; при недоступности оставить destroyed ref (пауза). Тест `TerritoryTests.cs:547` покрывает только обратный случай (To lost).
- [minor] `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:413-455` — `StrategyMapHashCached` инвалидируется по ref/Tick/LastEventId, но внешний детектор (`_strategyMapHashSeen/_lastSeenStrategyMapHash`) сравнивает только int hash. При замене State (load/new game) новый объект с тем же `(Tick,LastEventId,hash)` пропустит `RefreshSelectionInfo`, оставив выделение на старых id. Фикс: хранить/сравнивать также ref стратегии.
- [minor] `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:212-271` — `RefreshLiveSummaries()` вызывается из `RebuildCache()` и мутирует живые `ShipRecord` (Cargo/Supplies/Ammo/Fuel/Energy/Position); позиция клампится, guard'ы есть; это сайд-эффект «rebuild cache» и стоимость на main-thread перед сохранением (лог 98 ms). Не баг данных, но зафиксировать в доке/имени.
- [minor] `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:363-377` — `DematerializeMixedRecords` идёт после построения плана и до применения `plan.ToDematerialize`: mixed record может быть уже обработан, а потом ещё раз пройдёт по stale `ToDematerialize` (безвредный no-op). Функционально ок.

## Проверено как чистое/подтверждённое

- double-resolve guard не теряет второй бой навсегда (кулдаун истечёт, пара переобнаружится; pending снят и пересобирается), zero-strength ветка ставит кулдаун.
- `NearestLiving` nullable и все вызовы проверяют null.
- Radar hostility override прокинут через `RadarStepContext.IsHostile` в Step/migration/SyncContactTarget/UpdateRWR; lock опирается на identity из Step; при `strategy==null` override null → статическая матрица.
- `WorldRadarSources` требует `DestroyedAtTick<=0` (тест есть).
- `NotifyMotherShipLost` игнорирует поcле победы (тест).
- Observer money обнуляется, `_cachedReputation` обновляется.
- NaN/Inf control sanitize + тест.
- HotkeyValidator ставится до `LoadOrCreate` и проверяется в `ValidateAll/Save` (тест с reset).

**Не проверено:** прогон тестов/сборка (read-only); поведение SimHarness/UI на живых данных; реальная стоимость `RefreshLiveSummaries` на большом сейве.
