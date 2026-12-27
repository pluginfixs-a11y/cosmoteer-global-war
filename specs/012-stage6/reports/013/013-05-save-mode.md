# 013-05: iceman — сейв/миграции/режим/патчи/сборка (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only.

**Область:** `GlobalWarState.cs` (990), `GlobalWarModeManager.cs` (430), `GlobalWarInit.cs` (58), `GlobalWarSimModeManager.cs` (55), `ModEntry.cs` (109), `PatchReport.cs` (37), `Limits.cs` (183), `World/WorldPatches.cs` (61), `BoostConfig.cs` (196), `BoostPatches.cs` (205), `Strategy/StrategyAdapter.cs` (347), `mod.rules`, `strings/ru|en.rules` (219/219), `scripts/{build,install-mod,prepare-test-profile}.ps1`, тесты `GlobalWarStateTests` + `GlobalWarConfigTests` + `WorldGeneratorTests` + `Boost*Tests`; доки `Tech_Base/Mode/Coop/War §8`, `AGENTS.md`.

## Находки (по убыванию)

- [major] `GlobalWarModeManager.cs:334,372-411` — `SyncProfileFromGame()` каждый `Update` копирует `PlayerState.Money` в профиль без учёта режима; `ForceObserverEconomy()` зануляет деньги Observer только в `FinishInitNewGame`/`OnGameStarting` (`162-167,296-300`), не в `Update`. Любое изменение денег игрока после старта/загрузки у Observer утечёт в `State.Profile.Money/_cachedMoney` и сохранится в сейв. Фикс: в `SyncProfileFromGame` при `State.PlayMode == Observer` держать money=0.
- [major] `BoostConfig.cs:39-55,167-189` + `ModEntry.cs:57-65,79-81` — валидность `Boost.Hotkey` проверяется только как non-empty (`Validate()`), но не через `GlobalWarHotkey.TryParse`; парсинг обязателен в `ApplyLiveConfig`/boot. Конфиг с `Hotkey="NOTAKEY"` проходит `ValidateAll/Save/Load` и затем роняет загрузку мода (`InvalidDataException` на boot). Фикс: в `Validate()`/`ValidateAll` проверять `GlobalWarHotkey.TryParse`.
- [minor] `GlobalWarState.cs:613-648,669-733` — миграция v3->v4 нормализует контроль, но не защищена от NaN/Infinity в `world.Sectors[].ControlByFaction` (NaN пройдёт через `Math.Clamp` и даст NaN-сектора; `ValidateState` отвалит загрузку). Фикс: считать non-finite/отрицательные значения как 0 при backfill или отклонять с явным `InvalidDataException`.
- [minor] `GlobalWarState.cs:118-176,912-921` / `Tech_War.md §8` — `IntegrityHash` сознательно игнорирует профиль; `ValidateState` требует schema==Current. Риск регресса на будущих версиях: фиксировать чек-лист «Validate + IntegrityHash + migration + tests» при добавлении полей.
- [minor] `BoostPatches.cs:190-196` / `GlobalWarModeManager.cs:131-148` — `SavePreparePrefix` → `PrepareStrategySaveCache()` при первой неудаче сериализации и пустом кэше бросает исключение из Harmony-префикса; fail-closed, но без пользовательского сообщения кроме лога.
- [minor] `scripts/install-mod.ps1:2-6,28-31`, `prepare-test-profile.ps1:2-8` — жёстко прошиты профиль `76561199240971302`, workshop id YAML и пути `.test-run`; скрипты не переносимы. Фикс: параметризовать с дефолтами текущей машины.

## Проверено как чистое/согласованное

- Цепочка миграций `1->2->3->4` зарегистрирована (`CurrentSchemaVersion=4`), v1->v4 подтверждён тестом; v3->v4 сохраняет прогресс, backfill stage-6, отклоняет `strategy=null`.
- `PruneUnknownPendingPairs` вызывается при загрузке до валидации (`Deserialize:890-893`).
- Валидация stage-6 покрывает tuning/factions/war/news/sectors/control/owner/station/fleet/event kind.
- Сохранение/фон: `WriteTo`/`FillSaveHeaderInfo` берут только кэши; кэш строится на главном потоке префиксом `TrySaveAsAsync`.
- Режим/MP: `GlobalWarInit` запрещает не-Main в MP; `AllowMPInput` разрешает ship edit/paint/new и strategy/boost MP input только для `GlobalWarGameModeManager`; не-GlobalWar режимы сбрасывают радиус и runtime rules.
- Патчи fail-closed (`PatchReport.Failures` -> boot throw), wall/pathfinder транспилеры проверяют число замен; `WorldPatches.PathfinderSelfCheck` бросает при невалидном пути.
- Док/код по v4 и миграции согласованы; строки ru/en 219 строк.

## Дешёвые улучшения

1. [~15 строк] проверка hotkey через `GlobalWarHotkey.TryParse` в валидации конфига + тест.
2. [~8 строк] `SyncProfileFromGame` для Observer форсирует `Money=0`.
3. [~20 строк] `NormalizeStage6` трактует non-finite control как 0.
4. [~10 строк] `install-mod.ps1`/`prepare-test-profile.ps1` параметризовать SteamId/YAML.
5. [~25 строк, тест] зафиксировать контракт неизвестных лишних полей в v4 JSON.
