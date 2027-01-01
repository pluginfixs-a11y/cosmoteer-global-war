# Goldfish drift-check 8.7 (01.01.2027, свежий контекст)

План: `plan.md` §1.1-1.8/§2/§3; требования `requirements.md`, breakdown `specs/020-stage8/breakdown.md:220-239`. `git status`: 27 modified + untracked 8.7-файлы; база `83d6125`.

## Чеклист
- 1.1 Якорь (`AnchorRules.cs`, `AnchorManager.cs`): done, все 10 констант совпали (80/1.5/60/4/3/200/6/40/4/0.75), CWT/откат/MP fail-closed/отдельный try/catch в `BoostPatches.cs:111-123`; см. minor 2, nit 2.
- 1.2 Гравитация (`SolarGravityRules.cs`): done (60000/30000/3.0, вектор к (0,0), только `EverHadAnchor`/чертёж `globalwar.anchor_station`); см. minor 1.
- 1.3 Деталь/спрайты/строки/чертёж/сборка: done (`station_anchor.rules`, 15 PNG, RU/EN +3 ключа, `mod.rules`, `build.ps1`, `build_anchor_station_ship.py`, `anchor_station.ship.png`+meta); nit 1.
- 1.4 Core-обломки/схема/SimHarness: done (`Wrecks.cs`, 7200/600/60000/64/0.25, +4 счётчика, `NormalizeWrecksV6` безусловно в `Deserialize`, `ValidateWrecks`, `WRECK`/JSON/DETERMINISM); minor 3.
- 1.5 Физслой (`StationLod.cs`, `WreckRuntime.cs`): done (7200 с, кап 12, `globalwar.wreck.<id>`, `core-gone`, `SyncLive` в `PrepareSaveAsync`); minor 4.
- 1.6 Dev-хук/G2: хук удалён (`AnchorScenario`/`gw87`/`ANCHOR drift` в `GlobalWar.dll` = 0); G2 3 повтора записаны, но sustained не пройден (major 1).
- 1.7 Тесты/50 ч: done, `Stage87Tests` 14 `[Fact]`, 758/758, `f1d21f89b235d2f0`, `invariants=0`, `wrecksCreated=3536/Salvaged=2577`; пробелы minor 3.
- 1.8 Пре-фиксы багханта: done (7 подтверждённых исправлены, 2 приняты без изменения по контракту 7.5/ванили, `reports/INDEX.md`).
- §2 шаги 1-7,9: done (`audit.md`, `game-evidence.md`, `docs/Tech_Stations.md`, `AGENTS.md` 60 строк, `breakdown.md` 8.7 `[x]`); шаг 8 (post-code багхант + reviewer) in progress: `audit.md:52` `GATES_SECTION_PLACEHOLDER`, свежих отчётов в `reports/` нет.

## Находки
- major `specs/020-stage8/8.7-stations/game-evidence.md:63-74` (`audit.md:45`): G2 sustained не проходит порог 60/30 (база 40.8-41.9 / p5 22.0-22.6, шторм гибели 48 станций 6.4-6.9 / p5 2.3-2.4), т.е. требует §1.6/§3 «вердикт по sustained» не закрыт формально. Фикс: снизить цену взрыва/junk на разрушении станции либо зафиксировать явное принятие владельцем.
- minor `src/CosmoteerGlobalWar/AnchorManager.cs:133`: нет проверки `gm.State?.World != null` из плана §1.2; при GW-режиме без мира якорь/гравитация всё равно крутятся. Фикс: `game.Mode is GlobalWarGameModeManager gm && gm.State?.World != null`.
- minor `src/GlobalWar.Core/Stations/AnchorRules.cs:84`: нефинитный `batteryFraction` проверяется только в `CanActivate` (Off); в `Activating`/`Anchored` NaN не сбрасывает удержание, противоречит §1.1 «любой нефинитный вход -> Off». Фикс: добавить `!float.IsFinite(batteryFraction)` в условие на строке 84.
- minor `tests/GlobalWar.Tests/Iteration015Tests.cs:192-198`, `Stage87Tests.cs`: сортировка `lossList` ослабила прежнюю проверку детерминизма при перемешанном порядке потерь; в `Stage87Tests` нет капа 64 при массовой гибели в одном тике и переработки вне радиуса 60 км (план §1.7). Фикс: вернуть шафл с допуском порядка Id обломков и добавить 2 теста.
- minor `src/CosmoteerGlobalWar/Strategy/WreckRuntime.cs:49-50,90,174-183`: лог `WRECK cleanup` троттлится на 1 с вместо 5 с (§1.5), а `junk.Count != _lastCount` мертво (`_lastCount` перезаписан на строке 90). Фикс: отдельный `_nextLogAt = now + 5.0`, убрать мёртвое сравнение.
- nit `scripts/gen_anchor_sprites.py:62-66`: `_33`/`_66` побайтово равны базовым (§1.3 обещал уменьшенную детализацию; у `roof` отличается только толщина кольца).
- nit `src/GlobalWar.Core/Strategy/StrategyRecords.cs:689-691`: в `CloneTuning` добавлены 3 поля туннелей 8.6b вне плана 8.7 (починен пропуск, без вреда); `AnchorManager.cs` не имеет `DebugSnapshot()` из §1.2 (логирует счётчики в `Tick`).

Не запускал `dotnet test`/`build.ps1` (пишут bin/obj в рабочее дерево): проверено по `git diff`, исходникам, `audit.md`, `game-evidence.md`, `D:\Temp\gw_sim_50h_087.log` и байтам `build\mod\GlobalWar.dll`.
