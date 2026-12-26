# Cosmoteer: «Глобальная война» - источник истины

Обновлено: 26.12.2026. Держать ≤60 строк.

## Что это
Мод для Cosmoteer 0.30.5a: живой военный мир в одной огромной системе без варпов, кооп 2-4 (C# через YAML Mod Loader, свой загрузчик не пишем). Целимся в текущую 0.30.5a, Career 2.0 не ждём.
## Документы
- Видение: `docs/Cosmoteer_Global_War_Vision_v1.md` (v1.1); ответы владельца (первоисточник): `docs/Cosmoteer_Global_War_Questions_v1.md`; отзыв 26.12.2026: `docs/Owner_Feedback_2026-12-26.md`.
- План этапов: `docs/plans/roadmap.md`; база: `docs/Tech_Base.md`, `docs/plans/base-boost.md`; кооп: `docs/Tech_Coop.md`; Этап 3: `docs/Tech_Mode.md`, `specs/001-global-war-mode/plan.md`; Этап 4: `docs/Tech_World.md`, `specs/002-global-war-world/plan.md`; карта и поля: `specs/003-war-map-gui/plan.md`, `specs/004-map-controls/plan.md`, `specs/005-asteroid-fields/plan.md`; Этап 5: `docs/Tech_Sim.md`, `docs/Tech_Perf.md`, `specs/006-strategic-layer/plan.md`.

## Текущее состояние (26.12.2026)
Принято владельцем 26.12.2026: этапы 4, 4.5, 4.5++ (планы `specs/003`, `004`, `005`) закрыты и не переделываются. Этап 5 «Стратегический слой» (план `specs/006-*`, ответы О-1/О-4 26.12.2026) реализован, ждёт приёмки владельца: сборка 26.12.2026 кладёт `A_GlobalWarCore.dll` (148 480 Б) + `GlobalWar.dll` (186 368 Б), 191/191 тестов, `PATCHES applied=18 failed=0`.
- Этап 5 (факты - `docs/Tech_Sim.md`, `docs/Tech_Perf.md`): Core `Strategy/` - записи (на сторону 12 Large/32 Medium/64 Small флотов, 104 станции, 32 Trade + 2 Mining конвоя; пираты 16 флотов + 8 баз; торговцы 8 конвоев; старт 2462 записи), тик 1 с, автобой (Power Small 1/Medium 3/Large 10/Transport 0.6/Escort 2/Miner 0.2, кулдаун 1800 тиков, `NextBattleTick`), хэш-сетка 8 км, кламп 0.9R, `Pinned`-записи никогда не в автобое (`BattlePendingReal`); `SimHarness`: 50 ч - 1274 записи, 282 автобоя, 450 событий, `negative=0 nan=0 outside=0`, avg 0.0507 / p99 0.1317 мс (хэш `533dac3065a75f93`); 1000 записей - avg 0.1622 / p99 0.7022 мс (бюджет <=1/<=5 мс выполнен).
- Сейв schema v3 (`strategy`, миграция v2->v3 строит стратегию, мир/`worldSpawned` не трогает; лог `STATE migrated v2->v3 world=kept strategy=init spawn=true`); старый v2-автосейв владельца грузится: `WORLD loaded ... ships=103`, `STRAT blueprints ok=44 missing=0`, QuickLoad `adopt tagged=66 stale=0`, `ships=169`.
- Адаптер в игре (SP): 30 км вход / 35 км выход, бюджет 200 реальных кораблей (вытеснение дальних некритичных), одна целая запись за проход 0.25 с, `Add(..., reseedShipRand:false)`, тег `globalwar.strat.<ShipRecordId>`, адопция/stale, сверка реестра каждый `Update` + `NotifyShipLost` (`STRAT shiplost`); `StateBytes` = полный OBNode корабля + gzip `Fastest` + base64 (`StateBytesVersion=2`, декодер читает и v1), очищается после материализации; retention 100 км, бюджет `StateBytes` 2 МБ (базовый `StateJson` 1.76 МБ, при сохранении 1.99 МБ <= 4 МБ). В игре: `STRAT materialize ... ms=`, `STRAT roundtrip ok record=C10002 ship=101419 hp=1.000 crew=8`, `STRAT dematerialize ... bytes= raw=`, `STRAT state prune ... reason=far|cap`, `adopt tagged=70 stale=0`; просадка кадра Large 16 кораблей 1.6-2.3 с (Medium 0.06-0.25 с, Small <=0.15 с) - порог тяжёлых записей в `Tech_Perf.md`.
- Сохранение: `WriteTo`/`FillSaveHeaderInfo` на фоне только из кэшей главного потока; `StateJson` пересобирается префиксом `strategy.GameSaveHandler.TrySaveAsAsync` (18-й патч, 5.6-16 мс зрелое / 121-154 мс первый раз); профиль - `SyncProfileFromGame` только в `Update`. Кооп: `StrategyProtocol` (`snapshot/delta/ack/reject`, `StrategyAuthority`) и скелет `MPStrategyInputV1` (`GWStratV1`, 17-й патч `AllowMPInput`); в MP тик/материализация выключены (`STRAT disabled reason=multiplayer`, код).
- Этап 4.5 + 004/005: `WarMapGui.cs` - полноэкранная «Карта войны» в ванильном стиле (hex, туман, объекты, инспектор RU/EN, зум/пан, курс корабля, ПКМ-заказ полёта через `MoveCommand`/`AllowMPInput`, маршрут pathfinder, подписи без наложений), кнопка вместо «Карты галактики» вне режима - ванильная, легенда убрана 26.12.2026; `AsteroidFieldLod` в SP спавнит ближайшие камни (80, радиус 2500 м, тег `globalwar.rock.<field>.<index>`), `AsteroidFieldLayout` 253-364 камня/поле (4.25-5.1 км на 425k); FPS 60/30 пройден (чистый старт 75.3/37.4, карта 77-78/42-56) - детали в `docs/Tech_World.md` §7-§8.
- Стена: вне GlobalWar 2 000 000 м, в GlobalWar радиус из сейва; пресеты 300k/425k/600k (дефолт 425k); старые сейвы 500k/1M/1.5M/2M/4M валидны; скорость `MaxAbsLinearVelocity=Infinity`, `MaxBorders` ±500; `BoostAutoCancel` и `LIMIT DIST>100km` ограничение - как в `Tech_Base.md`.
- Разгон: зарядка 10 с (drag x8, target 0.5), Active x5 (+1.0/с, потолок 10, масса 3000-30000 т), Recovery 7.5-15 с, кулдауна нет; K (`Boost.Hotkey`), B = редактор; тепло/расплав удалены из рантайма; тяга `ThrustFactor=1`, drag `1/target^3`; HUD-плашка только в Charging/Recovery, тултип кнопки всегда; Recovery - активное торможение, flight assist доворачивает в Charging/Active; авто-торможение по `MoveCommand` (`BoostAutoCancel.Decide`); деталь `globalwar.super_engine` (2 шт. -> x7).
- G1 пройден 25.12.2026 (MP 2 ПК, `docs/Tech_Coop.md`); этап 3: `GlobalWarMode` в «Новая игра» (Main/Observer/DevShow, сложность, сид, 3 размера), `globalwar.json`, HUD профиля удалён; этап 4: Core `World/`, схема v2, мир 1 солнце + 30 тел + 34 поля + 120 точек + 151 сектор + 40 радаров, pathfinder 4000; `IntegrityHash` без локального профиля (MP), с `StrategyHash` (этап 5).
- Не проверено: MP-лог `STRAT disabled reason=multiplayer` и `STRAT mp contract only` (код, MP 2 ПК - этап 13), Observer/DevShow якорь-камера в игре (код/юнит-тесты), 300k/600k со стратегией, гибель материализованного корабля после правки `Pinned` в игре (раньше `STRAT shiplost` наблюдался, Core-тест зелёный), G2 15/25/50 (этап 7), срыв зарядки уроном, `LIMIT SPEED>600` в MP, 1280x720 Dpi100/EN для этапа 5 (строк игрока нет). GitHub: `pluginfixs-a11y/cosmoteer-global-war` (public, `v0.1.0`), контрибьютор `GGhanera` (write).
## Структура
```
src/CosmoteerGlobalWar/   C#-мод (ModEntry, Limits, Boost*, PatchReport, WarMapPatches, GlobalWarState/Init/ModeManager/SimModeManager, Strategy/, World/, Gui/WarMapGui.cs, Data/)
src/GlobalWar.Core/       World/ (модель, генератор, hex, радар, MapCamera/HitTest/SelectionInfo/Description/Order/LabelLayout), Strategy/ (записи, инициализатор, тик, автобой, планировщик, протокол, хэш, каталог) - A_GlobalWarCore.dll без ссылок на игру
mod/                      mod.rules, strings/{en,ru}.rules, ships/super_engine/
tests/GlobalWar.Tests/    xUnit: Boost*, GlobalWarState/Config, WorldGenerator/HexSectors/RadarModel, MapView/HitTest/SelectionInfo/Order/LabelLayout, Strategy* (191)
tests/GlobalWar.SimHarness/ консольный прогон 50 ч / --records 1000 --report <json> (только Core, в solution и build.ps1)
scripts/                  build.ps1 (тесты + Core + SimHarness + мод), install-mod.ps1 (обе DLL), prepare-test-profile.ps1
docs/                     видение, опросник, Owner_Feedback, Tech_Base.md, Tech_Coop.md, Tech_Mode.md, Tech_World.md, Tech_Sim.md, Tech_Perf.md, plans/, specs/001-006/
```

## Сборка, установка, запуск
- Сборка и тесты: `pwsh -File D:\work\cosmoteer-global-war\scripts\build.ps1` (net10.0, публикатор Krafs.Publicizer, ссылки на Cosmoteer/HalflingCore/0Harmony с `Private=false`). Выход: `build\mod\`; 50 ч отдельно: `dotnet run -c Release --project tests\GlobalWar.SimHarness -- --hours 50 --seed 123456789 --radius 425000 --report D:\Temp\gw_sim_50h.json`.
- Установка в профиль владельца (игра закрыта): `pwsh -File D:\work\cosmoteer-global-war\scripts\install-mod.ps1` (бэкап settings.rules, копирует mod.rules/DLL/ships/strings в Mods\globalwar, прописывает EnabledMods/TrustedMods).
- Запуск: через Steam (кнопка «Играть»), модов должно быть 2: `radistmorse.modloader` и `globalwar.cosmoteer_mod (0.1.0)`. Логи: `Mods\globalwar\global-war.log` сразу; игровые логи `Logs\log <дата>.txt` буферизуются до выхода. Изолированный профиль: `scripts\prepare-test-profile.ps1` + `--rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`. Декомпил: `D:\Temp\decomp\{cosmoteer,halfling,modloader,gforpg}`.

## Инварианты
- Ответы владельца - первоисточник (последнее требование владельца сильнее старых инвариантов плана; дефолты не выдавать за ответы, пометка `*`). Изменение поведения/баланса начинается с плана/видения. Кооп 2-4 обязателен для релиза; реальный кооп 2 ПК - стоп-гейт.
- Отказ от тихой деградации: при несовпадении числа замен/патчей мод бросает исключение и не грузится. Тепло сверх-разгона - отложенная идея, не возвращать без одобрения владельца. Кулдауна нет.
- План на >=3 шага/>=2 файла - Goldfish-ревью до реализации (2-3 reviewer на `opencode-go/hy4-flash` по правке владельца 25.12.2026); код - `reviewer` (deepseek-v4.1-flash); в отчёте строка `ревью: ...`, после реализации - Goldfish drift-check.
- Тексты/HUD для игрока - по `D:\work\harness\slop.md` (без эмодзи, длинного тире, средней точки); не добавлять игроку очевидные пояснения и легенды.

## Грабли и решения
- `Thruster.Force = 0` у неактивного сверх-двигателя -> NaN/краш в `ThrusterManager.CalculateDesiredSRF`; отключать через postfix `MinActivation`/`MaxActivation` = 0. Нагрев (если вернут) считать на деталь один раз.
- Пути в `super_engine` rules/particles - только `./Data/...`. После удаления полей из `BoostConfig` удалять/пересоздавать `globalwar.json`. `SimRoot.Mode` сериализуется: нужен свой `GlobalWarSimModeManager` и repair старых сейвов (`SimMode=None`).
- Сохранение идёт в `Task.Run`: `WriteTo`/`FillSaveHeaderInfo` не трогают `Game`/`Sim`/`State`; `StateJson` кэшируется на главном потоке перед сохранением (18-й патч), профиль - `_cachedMoney/_cachedReputation`.
- `SimShipsManager.Add` по умолчанию пересоздаёт `Rand` и тратит `Sim.Rand` - для материализации только `reseedShipRand:false`; `Remove` дематериализации - `dispose:false, handleLostShip:false`; воскрешение/дубли ловятся тегом и `adopt stale=0`.
- `StateBytes` без сжатия ~14 МБ на Large-флот - хранить gzip v2; после материализации чистить; лимит 2 МБ + retention 100 км; при `reason=cap/far` теряются повреждения/груз до сводки (`Tech_Sim.md` §5).
- pwsh: нет heredoc и `\"` в двойных кавычках; правка файлов - через инструменты, длинные логи - `rg`/`Select-Object -Last`.

## Чего избегать
- Не считать непроверенное проверенным: факты только из логов/исходников/замеров. Не переписывать ответы владельца в опроснике; уточнения - в видение (раздел 11) и план.
- Абордаж/пехота, экономика спрос-предложение, сюжетная кампания - антицели видения; не добавлять игроку очевидные пояснения и легенды (легенда карты войны убрана 26.12.2026).
