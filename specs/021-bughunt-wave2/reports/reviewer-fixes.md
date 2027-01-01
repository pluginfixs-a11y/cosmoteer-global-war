# Reviewer 036 (uncommitted wave-2 fixes)

[blocker] `src/CosmoteerGlobalWar/Comms/GlobalWarCommsGui.cs:380` (ctor `:411`, `OnUpdating :637-641`) — `WindowBox.AutoClose=true` (`D:\Temp\decomp\halfling\Halfling.Gui\WindowBox.cs:75,274-279`): closing the station window with X/Escape only sets `SelfActive=false`, `Parent` stays non-null, so `Open()`'s `holder.Window.Parent != null` guard refuses every later Hail forever (comms button effectively dead after first close; `gw21_scenario.log` only opened once, never closed). Fix: in `GlobalWarCommWindow` ctor add `RenderingDeactivated += (_, _) => CloseSelf();` (vanilla `CommWindow.cs:296-299` pattern), and/or close when `!SelfActive` in `OnUpdating`.

[minor] `src/CosmoteerGlobalWar/Comms/GlobalWarCommsGui.cs:301-305` (init `:242`) — `_empty.SelfActive` starts `false` and is only set in the changed-IDs branch; on first open with no stations in range `_stationIds` and `_shownIds` are both empty, `SameIds` is true, so the panel returns via `RefreshRows()` with "Нет станций в зоне связи" hidden (blank box). Fix: set `_empty.SelfActive = _rows.Count == 0;` in the `SameIds` branch too (or unconditionally before return).

[nit] `src/CosmoteerGlobalWar/Comms/GlobalWarCommsGui.cs:185-187` — `StationRow` derives relation only from `ship.IsEnemiesWithLocalPlayer`, so own-faction stations are labelled "нейтральна"/"neutral" in the list while `RelationText:494` correctly says "ваша фракция"/"your faction". Fix: use the same `station.FactionId == 0` check in `SetStation`.

[nit] `mod/strings/ru.rules:270`, `en.rules:270`, `GlobalWarCommsGui.cs:558` — `SuperEngineUnavailableFmt` renders "Сверх-двигатель: недоступен (недоступно)" when the reason is `ReasonNotAllowed` (already flagged in `goldfish-drift-fixes.md:8`). Fix: give `ReasonNotAllowed` its own wording ("запрещено"/"restricted") or omit parentheses for that reason.

[nit] `src/CosmoteerGlobalWar/Comms/GlobalWarCommsGui.cs:424-428` — `AddButton(string key, string fallback)` ignores `fallback` (`Strings.KeyString(key)` only). Fix: drop the unused parameter or bind a provider that falls back to `L(key, fallback)`.

## Проверено (без находок)
- Main wallet: `StrategyRuntime.cs:175-187,193-230,564-571`, `CompanyMoneyRules.cs`, `GlobalWarModeManager.cs:465-495`; NPC economy counters no longer reach `PlayerState.Money`, company bridge/baseline/negative clamp/LiveRevision sound.
- Save v6: `GlobalWarState.cs:1778-1789,1818` T12 legacy/DevShow normalization precedes `ValidateState`, Observer v4+ rejection unchanged; strings 254/254 keys, placeholders and slop parity clean.
- Convoys `PlanTrip` (`ConvoyRoutes.cs:230-280`), `WarState.cs:305-324,392-423`, `StationLod.cs:231-253`, `AsteroidFieldLod.cs:371-372,478-479`, `StrategySim.cs:50-83,1689-1710`, `SyncRegistry`/`EmptyResolutions`, `WorldPerfProbe.Tick`, Boost guards/`Toggle`/`ThrusterApplyForcePrefix`/`PartHealthChangedPrefix` — verified against source and decompiled vanilla signatures; no additional defects.

## Не проверено
- Сборка/тесты/50 ч не запускал (по заданию); проверено статически и по декомпиляции ванили. Клик по X/закрытие окна связи в живом `.test-run` не прогонялся, но дефект подтверждён цепочкой `WindowBox.AutoClose -> SelfActive=false -> Parent!=null -> Open() early return`.
