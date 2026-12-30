# Goldfish-ревью разбивки этапа 7 на подэтапы 7.1-7.8

Дата: 30.12.2026. План: `specs/019-stage7/breakdown.md`. Рыбки: `reviewer` на `opencode-go/hy4-flash`, свежая сессия на подэтап, read-only (нулевой контекст: только план и репозиторий). 2 раунда по 8 рыбок (по одной на подэтап), третий раунд не гонялся (лимит скилла goldfish - 2 раунда).

## Раунд 1 (8 рыбок)

| Подэтап | Находки | Что исправлено в плане |
|---|---|---|
| 7.1 | 2 major, 3 minor | Принятие чертежа: редактор, `BlueprintPartsManager.InvalidReasons`/`AreBlueprintsValid`, `LoadFullShip`, спавн NPC; 10v10 убран из 7.1; путь `mod/ships`+`mod.rules`; `Limits.cs` не про сетку; порог FPS и метод замера |
| 7.2 | 5 major, 2 minor | Сцена 10v10 и измеримые критерии; GW-only vs глобальные rules; список исключённых ракет/торпед; `g(d)` 100% до ванильной дальности и до 1% на 4x; луч - время воздействия; точка отсчёта жара; константы/конфиг |
| 7.3 | 3 major, 7 minor | H3-M2 уже закрыт в 015 (убрано дублирование); LOD-радиус 2.5 км, не 30 км; структурный критерий руды (`deposit_*`, 100% giant); требования к правилу `GeneratedShipDoodadRules`; пересчёт констант и тест 300k/600k; критерий старого v4-сейва; FPS-порог; зависимость от 7.1 убрана; MP- fallback без giants; гейт трактовки «500+ тайлов» |
| 7.4 | 1 blocker, 3 major, 3 minor | Реальная осада/гибель перенесена в 7.5, DoD 7.4 сужен до материализации/HP-синка; порядок 7.3 -> 7.4; архитектура - отдельный station-LOD/бюджет; сейв v4 по умолчанию или v5 с `MigrateV4ToV5`; kinds/радарные источники; зазор баз уже закрыт в 015 - проверка; сценарии раненого ремата и вытеснения |
| 7.5 | 5 major, 3 minor | H1-B1/H2-M6/H2-M7/I1/I5 закрыты в 015 - оставлен только `IsCritical` CoalitionB; `CommandPinnedShips` - единственный владелец confirmed-очереди; `NotifyAiCombat` по факту боя и `AiStarted`; снятие/перевыдача при смерти цели; политика `IsCritical` и тест переполнения; критерии пиратов; `--stage7-loop` остаётся синтетическим; точная формулировка про `AttackCommand` |
| 7.6 | 1 blocker, 2 major, 5 minor | Правило разрыва pending при уходе якорей за 35 км; H1-B1 закрыт в 015 (уточнено); радар в Observer выключен (`RADAR no observer`), в DevShow работает; путь `WorldAnchors.cs`; сценарий движущегося якоря в `SimHarness`; смены режима в рантайме нет; I3 - регрессия; сценарий pan/прыжка |
| 7.7 | 5 major, 2 minor | `WorldPerfProbe` - авто-зонды (не команда), нужен battle-зонд до конца боя; единая лестница Q143 с триггерами; pending обходят бюджет - рычаг на живых участников боя; бюджет категорий с константами; пол 30 FPS и проверка 60 FPS, согласование владельца; проверка удаления dev-хука |
| 7.8 | 3 major, 2 minor | Сцена 10v10 (A/B, 20 кораблей, сид); измеримые критерии и ветка провала; разгон раздельно: игрок в бою, ИИ только вне боя; номера строк roadmap; маркеры логов, наличие таблицы G2, триггер багханта, `build.ps1` перед установкой |

## Раунд 2 (8 свежих рыбок)

| Подэтап | Находки | Что исправлено в плане |
|---|---|---|
| 7.1 | 2 major, 2 minor | Регистрация чертежа только через `AddMany` в builtin ships (`StrategyAdapter.cs:247`); один метод FPS-замера, режим Career/Creative, масса/тяга/экипаж, порог и согласование при провале; гейт глобального ±500 у владельца; `BlueprintPartsManager.InvalidReasons` вместо `Ship.UpdateBlueprintValidity` |
| 7.2 | 2 major, 4 minor | Жар - только Harmony transpiler `ProximityEffects.FixedUpdate` (rules-only невозможен, `InstantKillRadius=10 км`); dev-зонд `(shot, distance, effectScale, damage, sunDistance, heatScale)` и фиксированная стартовая дистанция; гейт «насыщенности» перед реализацией; coverage `GetEffectiveRange`, falloff снарядов - Harmony; все 4 файла 18 целей; приоритет 300-350 и таблица в `Tech_Base.md` |
| 7.3 | 4 major, 2 minor | xUnit только чистые `AsteroidFieldLayout`/`AsteroidLodRules`, реальный спавн - в `.test-run`; политика re-LOD/версии раскладки и `AdoptExisting` без проверки руды; путь правил в `mod/` + whitelist скриптов; кросс-объектные зазоры и тест 300k/600k; ванильные `doodad_asteroid_<ore>_xxl` с рудой в spike; исправлены ссылки (`ShipSafetyMarginMeters`, `GiantSlotWeight`, `AdoptExisting`) |
| 7.4 | 3 major, 2 minor | Подавление абстрактной осады `TickStationSieges` для материализованных станций до 7.5 + реакция на `FactionId`/`Health`/`DestroyedAtTick`/`PlayerIndex`; отдельный station-job (не делить `_matJob`); путь ранения для смоука; зазор базы с максимальным giant; ссылка `WorldRadarSources:40-63`; тесты захвата/ребилда/арбитража |
| 7.5 | 5 major, 3 minor | Полный перечень точек станционной пары (`UnitKey`, `PendingPairs`, `ValidateStrategy`, `RealBattleTracker:126`); сброс `_commandTargets` и ID цели в `targetKey`; пополнение пиратских флотов из 8 баз; уточнение Q113 (`OnPartDamaged` уже отменяет, гейт `AiStarted`); способ тестирования - Core-правило команд; создание `ShipAI`; `IsCritical` в Core для двух мест; закрытие боя - регрессия 015 |
| 7.6 | 4 major, 4 minor | Порядок разрыва pending (демат в обход `IsPendingPair` -> снять `Pinned` -> `StateBytes`/отмена in-flight job -> pending/автобой); владелец grace-состояния (Core v5 или runtime); якорь-камера только в Observer; сценарий pan в Observer; режим `SimHarness` в `build.ps1`; Observer-сцена в 7.7; формулировка загрузки v4-сейва |
| 7.7 | 4 major, 5 minor | `p5 FPS = 1000 / p95(frameMs)`; `End(label)` + хук в `ApplyRealBattleResolutions`, снять лимит 12 с, таймаут, буфер перцентилей; сохранить анти-deadlock pending-пар и тест переполнения; механизм постановки сцен и `StasisPreloadRange=3750 м`; буквы Q143 A/B/C/D и §5 п.3; battle-зонд остаётся штатным; пороги по сценам; источник метрик радара/стратегии |
| 7.8 | 5 major, 3 minor, 1 nit | Сценарный хук из 7.7 живёт до приёмки 7.8; критерии на `fpsMin>=30` или пост-фоллбэк 7.7; метрики battle-зонда; корабль <=3000 т и 5 `globalwar.super_engine` для x10 + `BOOST ... m=5/m=10`; числа до прогона (сид, 600 тиков, урон/потери); 2 фракции A/B в мире этапа 6; негативные сценарии; «запустить build.ps1» |

## Итог

- Все blocker/major и minor обоих раундов учтены в `specs/019-stage7/breakdown.md`; трётий раунд не гонялся по лимиту скилла goldfish (2 раунда). Открытые вопросы владельца для spike: трактовка «режут насыщенность» (7.2), «500+ тайлов» (7.3), глобальный ±500 для NPC (7.1), окно запуска игры для замеров (7.7).
