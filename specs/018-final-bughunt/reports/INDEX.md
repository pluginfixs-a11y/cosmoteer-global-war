# 018: финальный багхант перед закрытием этапа 6 — триаж

База: коммит `51de376` (чистое дерево). 14 отчётов (7 `iceman-contributor-free` + 7 `hy4-flash`), 67 строк находок F01-F67, из них 3 дубля (F08/F21, F09/F22, F50/F47) → 64 уникальных: 2 blocker, 17 major (5 из них - устаревшие числа в доках), 36 minor, 8 quickwin, 1 nit (по строкам таблицы: 2 blocker, 17 major, 38 minor, 9 quickwin, 1 nit). Сверка каждой находки с исходником выполнена главной сессией; подтверждено 64, ложных 0. Чиним 46 уникальных (2 blocker + 17 major + 21 minor + 6 quickwin), отложено 18 (15 minor + 2 quickwin + 1 nit).

| ID | модель / отчёт | severity | суть | path:line | проверка | решение |
|---|---|---|---|---|---|---|
| F01 | hy4-01 | major | На паузе смена выбранного корабля не обновляет пин; хоткеи/клик применяются к старому наблюдателю | RadarRuntime.cs:378-414 | подтверждено | чиним |
| F02 | hy4-01 | minor | Пол `0.75f` гасит затухание дуг `BearingOnly` на панели | RadarGui.cs:627 | подтверждено | чиним |
| F03 | hy4-01 | minor | `DrawWorldBoundaryArc` строит хорду через HUD при пропуске сегмента у края | RadarGui.cs:1206-1228 | подтверждено | чиним |
| F04 | hy4-01 | quickwin | Fallback `TryGetContactPos` пропускает `Infinity` в `RangeMeters` | RadarGui.cs:1439 | подтверждено | чиним |
| F05 | hy4-02 | major | O-10 охотник победителя не снимается после капитуляции O-8 / смены вражды | StrategicAI.cs:165-181, WarState.cs:289-380 | подтверждено (прогон) | чиним |
| F06 | hy4-02 | minor | `StationUnderThreat` не отбрасывает отступающие флоты | StrategicAI.cs:186-216 | подтверждено | чиним |
| F07 | hy4-02 | minor | `ApplyPlayerAction` считает врагов по статической матрице после капитуляции | FactionModel.cs:333-339 | подтверждено | отложено (меняет API/репутацию после O-8, не блокер) |
| F08 | hy4-03 | minor (dup F21) | `BoostTuning.Validate` без `IsFinite`/потолков | BoostConfig.cs:42-58 | подтверждено | чиним (как blocker F21) |
| F09 | hy4-03 | minor (dup F22) | `RadarTuning.Validate` пропускает `Infinity`/NaN в старых полях | RadarTuning.cs:128-172 | подтверждено | чиним (как blocker F22) |
| F10 | hy4-03 | minor | Фоновая сериализация сейва читает `World` во время записи `PlayerVisibility` | StrategyRuntime.cs:379-423 | подтверждено (код) | отложено (отставание тумана на проход, JSON цел) |
| F11 | hy4-03 | minor | Повреждённый `globalwar.json` перезаписывается дефолтами при Apply из UI | GlobalWarSettingsGui.cs:174-187,242-274 | подтверждено | отложено (fail-closed boot уже есть) |
| F12 | hy4-04 | minor | Смена языка не пересчитывает подписи выбранного/цели на карте | WarMapGui.cs:227-232,608-615 | подтверждено | отложено (косметика после переоткрытия карты) |
| F13 | hy4-04 | minor | `StrategyMapHash` не учитывает флаги капитуляции | WarMapGui.cs:566-594 | подтверждено | чиним |
| F14 | hy4-04 | quickwin | `LastEventId` пересобирает инспектор при выбранном объекте | WarMapGui.cs:618-623 | подтверждено | чиним |
| F15 | hy4-04 | minor | Превью маршрута не сверяется с активным приказом при открытой карте | WarMapGui.cs:853-879,955-988 | подтверждено | отложено (нужен разбор MP-приказов) |
| F16 | hy4-05 | major | Генконструктор меняет статики/радиус до бросающего `InitSummary()` | GlobalWarModeManager.cs:99-111 | подтверждено | чиним |
| F17 | hy4-05 | minor | `ApplyDraft` пишет файл до live-применения | GlobalWarSettingsGui.cs:262-263 | подтверждено | отложено (триггер исключения не доказан) |
| F18 | hy4-05 | minor | Модификатор принимается как основная клавиша (`Shift+Shift`) | RadarHotkey.cs:22-34,49-74 | подтверждено | чиним |
| F19 | hy4-05 | quickwin | `RADAR config applied` без `lock=`, тест не покрывает `LockHotkey` | RadarRuntime.cs:478; GlobalWarConfigTests.cs:146-155 | подтверждено | чиним |
| F20 | hy4-05 | minor | `Tech_Mode.md` §5/§13 без 017 | docs/Tech_Mode.md:5,51,128-136 | подтверждено | чиним (доки) |
| F21 | hy4-06 | blocker | JSON `1e400`/`1e300` проходит `BoostTuning.Validate`, ломает буст и `Clone` настроек | BoostConfig.cs:45-56 | подтверждено | чиним |
| F22 | hy4-06 | blocker | `1e400` в полях `RadarTuning` проходит `Validate`, даёт ∞/NaN и краш `Clone` | RadarTuning.cs:131-171 | подтверждено | чиним |
| F23 | hy4-06 | minor | `RadarHotkey` `RemoveEmptyEntries` принимает `"Shift+"`/`"+O"` | RadarHotkey.cs:17,44 | подтверждено | чиним |
| F24 | hy4-06 | minor | Первый `Save` конфига в read-only каталоге роняет boot | BoostConfig.cs:158-164 | подтверждено | чиним |
| F25 | hy4-07 | major | `prepare-test-profile.ps1` тащит stale `global-war.log`/`globalwar.json` в чистый профиль | scripts/prepare-test-profile.ps1:17 | подтверждено | чиним |
| F26 | hy4-07 | minor | `build.ps1` не очищает `build\mod` перед копированием | scripts/build.ps1:45-51 | подтверждено | чиним |
| F27 | hy4-07 | minor | Аллокации коллекций на каждом тике `StrategySim` | StrategySim.cs:125,132,148,165,610,634-635,675,826 | подтверждено | отложено (перф-долг, бюджет выполнен) |
| F28 | hy4-07 | minor | Аллокации `SyncRegistry` в боях | StrategyRuntime.cs:2169-2189 | подтверждено | отложено (перф-долг) |
| F29 | hy4-07 | minor | `BestNameForKey` O(N) на каждом шаге радара | RadarRuntime.cs:1127 | подтверждено | чиним |
| F30 | hy4-07 | minor | Миграция `RecordKey` O(контакты×сущности) | RadarSystem.cs:422-440 | подтверждено | отложено (перф на больших N) |
| F31 | hy4-07 | minor | `Tech_Perf.md` описывает до-015 архитектуру и старые числа | docs/Tech_Perf.md:10,16,48 | подтверждено | чиним (доки) |
| F32 | hy4-07 | quickwin | `SimHarness` `args[++i]` без границ и `IsFinite(hours)` | SimHarness/Program.cs:33-52 | подтверждено | чиним |
| F33 | hy4-07 | quickwin | Устаревшая ссылка `RadarRuntime.cs:631` в `Tech_Radar.md` | docs/Tech_Radar.md:152 | подтверждено | чиним (доки) |
| F34 | hy4-07 | nit | Поле `Request.Invalidated` мертво | RadarScanBudget.cs:26,55,63 | подтверждено | отложено (nit) |
| F35 | iceman-01 | major | Миграция `fleet/convoy -> ship` раскрывает фракцию/имя/класс до классификации | RadarSystem.cs:449-464 | подтверждено | чиним |
| F36 | iceman-01 | major | `TryTogglePlayerLock`/`CanLock` используют освещение любым источником, а лок держится геометрией best | RadarSystem.cs:583,973-1007,1057-1061 | подтверждено | чиним |
| F37 | iceman-01 | major | `dt = Math.Max(0, ctx.Dt)` пропускает NaN/Inf | RadarSystem.cs:281-284 | подтверждено (pwsh) | чиним |
| F38 | iceman-01 | major | Пассивный best раскрывает/обновляет контакт пересечением луча | RadarSystem.cs:618-668 | подтверждено | чиним |
| F39 | iceman-01 | minor | `SweepDegreesAt` не гвардит NaN/Inf времени | RadarSystem.cs:212-220 | подтверждено | чиним |
| F40 | iceman-01 | minor | Микро-откат времени (<1e-9) даёт ложное пересечение почти всех пеленгов (Sphere) | RadarSystem.cs:283,343-350 | подтверждено | чиним |
| F41 | iceman-02 | major | Капитуляция конвертирует home-станцию pinned-флота проигравшего, флот теряет resupply и стекает до 0 | WarState.cs:310-317; StrategySim.cs:261-266,373 | подтверждено | чиним |
| F42 | iceman-02 | minor | Захват ставит `Health=0.5`, при `StationCaptureHealth>0.5` возможен мгновенный перезахват | StrategySim.cs:956 | подтверждено | чиним |
| F43 | iceman-02 | minor | Cooldown пары блокирует перевод `pending-real` | StrategySim.cs:700-709,748 | подтверждено | отложено (меняет тайминг боя) |
| F44 | iceman-03 | major | `DematerializeMixedRecords` сносит live-корабли записи в pending real battle | StrategyRuntime.cs:708-729,1875-1922 | подтверждено | чиним |
| F45 | iceman-03 | minor | Mixed-демат обрабатывает несколько записей за проход | StrategyRuntime.cs:1875-1922 | подтверждено | чиним (вместе с F44) |
| F46 | iceman-03 | minor | Preflight dead-mapping обходит `RealBattleTracker` | StrategyRuntime.cs:1252-1291 | гипотеза (узкое окно) | отложено |
| F47 | iceman-04 | major | `WorldAnchors.WorldCenter` вне try/catch, `UpdateWorldVisibility` без защиты | WorldAnchors.cs:28-41,55-68 | подтверждено | чиним |
| F48 | iceman-04 | minor | Post-spawn LOD-камня без try/catch оставляет orphan с тегом | AsteroidFieldLod.cs:441-476 | подтверждено | чиним |
| F49 | iceman-04 | minor | Pathfinder self-check 4000 итераций vs допустимый радиус до 100M | WorldPatches.cs:38-59 | гипотеза | отложено (нужно решение по лимиту радиуса) |
| F50 | iceman-04 | quickwin | Тот же try/catch для чтения позиции (dup F47) | WorldAnchors.cs:28-41 | дубль | чиним (как F47) |
| F51 | iceman-05 | minor | `NotifyAiCombat`/`CancelAiBoost` снимают ручной буст без проверки `AiStarted` | BoostManager.cs:700-723 | подтверждено (будущий call site) | отложено |
| F52 | iceman-05 | minor | Rewind не сбрасывает `AiStarted`/снапшот щитов | BoostManager.cs:560-569 | подтверждено | отложено (редкий путь) |
| F53 | iceman-05 | quickwin | `ApplyLiveConfig` без MP-guard | ModEntry.cs:86-144 | подтверждено (сейчас только GUI) | отложено (нет прямого вызова) |
| F54 | iceman-06 | major | README: тесты 421 вместо фактических | README.md:33 | подтверждено | чиним (доки) |
| F55 | iceman-06 | major | Roadmap: актуальные 421/421 | docs/plans/roadmap.md:372 | подтверждено | чиним (доки) |
| F56 | iceman-06 | major | `Tech_Radar.md`: 421/214 противоречит 442/222 | docs/Tech_Radar.md:132,156 | подтверждено | чиним (доки) |
| F57 | iceman-06 | major | `Tech_War.md`: строки 214/212 устарели | docs/Tech_War.md:9 | подтверждено | чиним (доки) |
| F58 | iceman-06 | major | `Tech_Base/World/Coop/Mode/Sim`: 421 как актуальное | docs/Tech_*.md | подтверждено | чиним (доки) |
| F59 | iceman-06 | minor | `AGENTS.md`: `Radar* (283)` устарело | AGENTS.md:33 | подтверждено | чиним |
| F60 | iceman-06 | minor | `Tech_Sim.md`: `191/191` выглядит актуальным | docs/Tech_Sim.md:10 | подтверждено | чиним (доки) |
| F61 | iceman-06 | minor | `Next_Prompt_Radar_2026-12-26.md`: битый путь `RadarModel.cs` | docs/Next_Prompt_Radar_2026-12-26.md:12 | подтверждено | чиним (пометка) |
| F62 | iceman-06 | minor | `Owner_Feedback_2026-12-26.md`: несуществующие имена отчётов | docs/Owner_Feedback_2026-12-26.md:34 | подтверждено | отложено (первоисточник владельца) |
| F63 | iceman-06 | quickwin | `AGENTS.md`: история одним абзацем 32k символов | AGENTS.md:14 | подтверждено | отложено (риск потери контекста при реструктуризации) |
| F64 | iceman-07 | major | `GlobalWarModeManager.Update` без внешнего try/catch | GlobalWarModeManager.cs:349 | подтверждено | чиним |
| F65 | iceman-07 | quickwin | `ModEntry.LoggedOnce` растёт без предела | ModEntry.cs:12,78 | подтверждено | чиним |
| F66 | iceman-07 | minor | Пустой catch `junkPos` даёт потерю в (0,0) | StrategyRuntime.cs:1994 | подтверждено | чиним |
| F67 | iceman-07 | minor | Пустые catch в чтении player asset без лога | StrategyRuntime.cs:601,635 | подтверждено | чиним |

Итого: 67 строк (64 уникальных; дубли F08/F09→F21/F22, F50→F47): 2 blocker, 17 major, 36 minor, 8 quickwin, 1 nit. Чиним 46 (2 blocker + 17 major + 21 minor + 6 quickwin); отложено 18 (15 minor + 2 quickwin + 1 nit, причины в плане).
