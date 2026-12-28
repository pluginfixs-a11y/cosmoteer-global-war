# DeepSeek review 2 (batch B: runtime / GUI / network / save), 28.12.2026

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only.
Дифф: `075a85c..8551305`. Прочитано с вызовами и декомпилом (`CreativeGameModeManager.cs:409-412`, `GameModeManager.cs:716-756`, `BaseSPManager.cs:87`, `BaseMPManager.cs:901-937,1022`, `CommandManager.IsCommandableBy`, `GuiRoot`/`GameGui.Input:807-814`, `GameSaveHandler.TrySaveAsAsync`, `Part.OnHealthChanged`, `WeakEventHandler`, `Minimap`/`WidgetFader`).

**blocker/major: 1 major, 5 minor, 2 nit.**

## Major

1. major `src/CosmoteerGlobalWar/BoostPatches.cs:256` (+ `BoostNetwork.cs:70,31`, `BoostGui.cs:88`): T05 не работает в Creative по умолчанию. В Creative `GetInitHumanPlayerIndex` возвращает `-4` (`CreativeGameModeManager.cs:409-412`), это же `Game.LocalPlayerIndex` в SP и MP; `AllowInputPostfix` отбивает `sourcePlayerIndex < 0` (`reason=input-player-index`), `RequestToggle` выходит при `LocalPlayerIndex < 0`, `MPBoostInput.Execute` отбивает `playerIndex < 0`, `BoostGui` не ставит GUI в MP Creative при индексе < 0. `IsCommandableBy(-4)` в ванили - «любой корабль». Работает только Career/GW и Creative с явным PlayAs 0..7.
   Фикс: в SP не проверять индекс; в MP разрешить sentinel `-4` для `CreativeGameModeManager` (при этом `TryGetHumanPlayerIndex` всё равно проверяет, что отправитель - известный игрок; `-5` неизвестный отклоняется).

## Minor

2. minor `src/CosmoteerGlobalWar/DamageAttribution.cs:37-40`: при источнике `-1/null` старое авторство не сбрасывается; корабль, ранее задетый игроком, но добитый коллизией/цепным взрывом, всё ещё проходит `WasLastDamagedBy` (`StrategyRuntime.cs:2267`) -> ложный `AttackedFaction`/репутация. Фикс: при `source < 0` писать `-1` в существующую запись.
3. minor `src/CosmoteerGlobalWar/BoostConfig.cs:145`: `Save` мигрированного конфига в `LoadOrCreate` без try/catch; read-only/заблокированный `globalwar.json` роняет загрузку мода (до 016 миграция была только в памяти). Фикс: try/catch, лог `CONFIG migrate save failed`, работать с мигрированным конфигом.
4. minor `src/CosmoteerGlobalWar/ModEntry.cs:16` + `GlobalWarModeManager.cs:479`: `_currentGame` не очищается при выходе из игры; после MP-сессии `IsMultiplayerGame()` в `ApplyDraft` может блокировать настройки, пока старый `GameRoot` не собран GC. Фикс: `SetCurrentGame(null)`/очистка по ссылке в `Dispose`.
5. minor `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:398-443` (T68): при смене конфига `_modes.Clear()` сбрасывает режим на Cone, но `BestMode` обновляется только при смене лучшего корабля/первом шаге, `_initLogged/_lastBestKey` не сброшены -> подпись режима старая, развёртка новая. Фикс: сбросить `_initLogged=false`, `_lastBestKey=""` в `ApplyConfigIfChanged`.
6. minor `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:746-754` (T65): исключение из `AdvanceMaterializeJob` в ветке `RunPass` ловится без `RollbackMaterializeJob`/`_matJob=null` (в Update/FlushJobs rollback есть), `NextIndex` сдвинут -> недо-спавненные корабли остаются, ключ failed, джоб доигрывается с пропуском. Фикс: тот же rollback+`_matJob=null` в catch.

## Nit

7. nit `DamageAttribution.cs:59`: `Clear()` не вызывается (мёртвый код).
8. nit `BoostPatches.cs:227`: `IsSavingAsync` пропускает подготовку кэша, но оригинал второй одновременный QuickSave всё равно выполнит со старым `_cachedStateJson`.

## Не покрыто тестами

- `AllowInputPostfix`/`MPBoostInput` SP/MP для Career и Creative (кейс индекса `-4`).
- `SavePreparePrefix` (fail-closed, `__result`, `InvalidateSaveCache`), `WriteTo/EnsureSaveJson` прямой `SaveTo`.
- `RadarGui` (fade<=0.01, клик/`Reacted` в `AfterFrameInput`, отписка), `WarMapGui` (LanguageLoaded/отписка, пустые строки T74).
- Runtime-пути `StrategyRuntime`: `PruneStateBytes` (priority/pinned/`_liveRevision`), `HandleMaterializeFailure`, `CommitMaterializeJob` с мёртвым кораблём, `DamageAttribution` (T51), `ApplyConfigIfChanged` (T68).
- `GlobalWarGameModeManager`: T11 missing StateJson, T12 Observer/DevShow money, T16 visibility reset, MP-лок настроек.
- `AsteroidFieldLod.AdoptExisting` (cap/детерминизм) - только смоук.
