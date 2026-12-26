# Cosmoteer: «Глобальная война» - источник истины

Обновлено: 26.12.2026. Держать ≤60 строк.

## Что это
Мод для Cosmoteer 0.30.5a: живой военный мир в одной огромной системе без варпов, кооп 2-4 (C# через YAML Mod Loader, свой загрузчик не пишем). Целимся в текущую 0.30.5a, Career 2.0 не ждём.
## Документы
- Видение: `docs/Cosmoteer_Global_War_Vision_v1.md` (v1.1).
- Ответы владельца (первоисточник): `docs/Cosmoteer_Global_War_Questions_v1.md`.
- План этапов: `docs/plans/roadmap.md`; база: `docs/Tech_Base.md`, `docs/plans/base-boost.md`; кооп: `docs/Tech_Coop.md`; Этап 3: `docs/Tech_Mode.md`, `specs/001-global-war-mode/plan.md`; Этап 4: `docs/Tech_World.md`, `specs/002-global-war-world/plan.md`; карта: `specs/003-war-map-gui/plan.md`.

## Текущее состояние (26.12.2026)
Установлено в профиль владельца (`Saved Games/Cosmoteer/76561199240971302/Mods/globalwar`); сборка 26.12.2026 (план 004, карта как база управления) кладёт `A_GlobalWarCore.dll` (88 064 Б) + `GlobalWar.dll` (149 504 Б), 147/147 тестов, `PATCHES applied=16 failed=0`; в изолированном профиле `BOOT ok`, 425k, RU, 1920x1080 Dpi125, `map-open` 163.6/50.5, `WORLD map slow` нет.
- Этап 4.5 + план 004 (`specs/003-war-map-gui/plan.md`, `specs/004-map-controls/plan.md`, `docs/Tech_World.md` §7/§8.1/§8.2): `WarMapGui.cs` - полноэкранная карта в ванильном стиле (звёзды, планеты `planet_*.png` с альфа-маской, hex-секторы с туманом/контролем, поля-пылинки, маркеры точек, туннели, радар, тогглы, колесо/пан/клик, инспектор, Esc, RU/EN); ось Y как в игре (мир +Y вниз); маркер корабля повёрнут по `DetWorldFlightDirection`; ПКМ `UIAltClick` - `MoveCommand` через `MPEnqueueCommandsInput`/`AllowMPInput` (объект/пустое место, выделение, маркер цели + подпись «Цель», линия маршрута `Sim.Nebulas.FindShortestPath`, восстановление цели из `CurDisplayedCommand`); кнопка - Harmony prefix `WarMapPatches.OnToggleMapClicked` на ванильной кнопке карты галактики (40x40, только GlobalWar, вне режима - ванильная карта); подписи без наложений (`MapLabelLayout`) и без числовых ID; описания `Desc*` 1-2 предложения (`MapDescription`, RU/EN); лаги: `PreloadLabelGlyphs`, `VisibilityHash` 1/кадр, Stopwatch-лог `WORLD map slow` >25 мс. Core: `MapCamera`, `MapHitTest`, `MapSelectionInfo`, `MapDescription`, `MapOrder`, `MapLabelLayout`, `HexSectors.FindSector`; тесты `MapView/MapHitTest/MapSelectionInfo/MapOrder/MapLabelLayout` (147). Схема сейва v2 не менялась; флоты/конвои/новости - 12a.
- Стена: вне GlobalWar 2 000 000 м (как в базе), в GlobalWar радиус из сейва; пресеты 300 000 / 425 000 / 600 000 м, дефолт 425 000 (правка владельца 25.12.2026 22:03), старые сейвы 500k/1M/1.5M/2M/4M валидны (`ValidateRadius >= 100_000`); 2+1 замена `ldc.r4 100000f` -> `ldsfld GlobalWarWorld.WorldRadius` + prefix камеры, скорость `MaxAbsLinearVelocity = Infinity`, `MaxBorders` ±500. Проверено: >600 м/с; спавн/selfcheck pathfinder на 425k и 2M. Фоллбэк 100 км - только по решению владельца.
- Разгон: зарядка 10 с (drag x8, target 0.5), Active x5 (+1.0/сверх-двигатель, потолок 10, масса 3000-30000 т scale 1.0-0.5), Recovery 7.5-15 с, кулдауна нет. K (`Boost.Hotkey`), B = редактор; тепло/расплав удалены из рантайма (идея).
- Тяга не множится (`ThrustFactor=1`), drag `1/target^3`; обычное ускорение ~62 м/с^2, предельная скорость Model-S 125.8 м/с. HUD (статус+полоса) только в Charging и Recovery; в Active плашки нет, кнопка выбрана; в Idle скрыто (требование владельца 25.12.2026). Тултип кнопки «Сверх-разгон» с описанием показывается всегда, иконка без тёмного фона.
- Recovery: активное торможение `velocity = BrakeVelocity * exp(-rate*t)` до 1% скорости, drag отключён (factor 0), thrusters пропускают `ApplyForce` в Recovery; flight assist в Charging/Active доворачивает вектор скорости к точке `MoveCommand` (tau 0.35 с, до 1 рад/с).
- Авто-торможение (`BoostAutoCancel.Decide`): в Charging/Active по `MoveCommand` с точкой и `dist <= max(arriveRadius, BrakeDistance(speed, RecoveryDuration))` -> Recovery (без порога выравнивания); Active в точке назначения на скорости <=1 -> `CancelToIdle`; без MoveCommand авто-отмены нет (ручная отмена K). Новая логика торможения в полёте не проверялась (проверяет владелец, агент - только краши).
- Деталь `globalwar.super_engine` (наследует `base_med_part_terran_overclock.rules`), цена 60 steel/40 coil/10 tritanium/5 hyperium, ThrusterForce 1500, MaxHealth 5000, ProhibitBelow 18; 2 шт. -> x7.
- G1 пройден 25.12.2026 (MP 2 ПК, хост-лог без ошибок, `docs/Tech_Coop.md`). Этап 3: `GlobalWarMode` в «Новая игра» (Main/Observer/DevShow, сложность, сид, размер), `GlobalWarGameModeManager` (`GlobalWarMode`), `GlobalWarSimModeManager`, `globalwar.json`, HUD профиля удалён; размер фиксируется при создании и не меняется в сейве. Владелец подтвердил Observer/DevShow, live-настройки и вкладку; агент - QuickSave/QuickLoad, старый сейв с `SIM legacy mode repaired` (`docs/Tech_Mode.md`).
- Этап 4 (план `specs/002-global-war-world/plan.md`, факты `docs/Tech_World.md`): Core `A_GlobalWarCore.dll` (`WorldMath/Model/Generator/HexSectors/RadarModel`) без ссылок на игру; схема сейва v2 (`world`, `worldSpawned`; миграция v1->v2 только модель, лог `STATE migrated v1->v2 world=generated spawn=false`, без физического спавна: `WORLD legacy spawn skipped`); мир 1 солнце + 30 тел + 34 поля (102 астероида) + 120 стратегических точек (10 вышек: 2+2 коалициям, остальные с нейтральными, антирадар 2+2) + 3 пары туннелей-данных + 151 hex-сектор + 40 источников радара, старт в `HomeSpawn` 0.2R, граница 0.9R (данные); pathfinder 4000 в GlobalWar, сброс 500 вне, selfcheck; `StaticHash` без тумана/контроля/`IsActive` + кэш, `IntegrityHash` без локального профиля (MP); карта «Карта войны» (кнопка в панели команд, Esc/«Закрыть»); FPS-проба `WORLD perf` (чистый старт 75.3/37.4 и 91.8/51.5, карта 77-78/42-56, после закрытия 76.3/42.1 - критерий 60/30 пройден, лестница не нужна); строки мода требуют `__Name`/`__DebugOnly` первыми двумя строками, тестовый профиль копирует мод в `RootSavePath\Mods\globalwar` (`prepare-test-profile.ps1`). Проверено в изолированном профиле: новый мир, русская карта/форма, QuickSave/Load, старый сейв v1 (2M), спам `LIMIT DIST>100km` ограничен `IsHumanPlayerShip`. Ручная проверка полёта, Observer/DevShow и старых сейвов в профиле владельца - за владельцем.
- Не проверено: полёт/камера за 100 км, Observer/DevShow и 300k/600k в игре, MP-хеш Этапа 4, срыв зарядки уроном, save/load `super_engine`, `LIMIT SPEED>600` в MP. GitHub: `pluginfixs-a11y/cosmoteer-global-war` (public, `v0.1.0`), контрибьютор `GGhanera` (write).
## Структура
```
src/CosmoteerGlobalWar/   C#-мод (ModEntry, Limits, Boost*, PatchReport, WarMapPatches, GlobalWarState/Init/ModeManager/SimModeManager, World/, Gui/WarMapGui)
src/GlobalWar.Core/       World/: модель мира, генератор, hex-секторы, радар, MapCamera/MapHitTest/MapSelectionInfo/MapDescription/MapOrder/MapLabelLayout (A_GlobalWarCore.dll, без ссылок на игру)
mod/                      mod.rules, strings/{en,ru}.rules, ships/super_engine/
tests/GlobalWar.Tests/    xUnit: Boost*, GlobalWarState/Config, WorldGenerator/HexSectors/RadarModel, MapView/MapHitTest/MapSelectionInfo/MapOrder/MapLabelLayout (147)
scripts/                  build.ps1 (тесты+сборка Core и мода), install-mod.ps1 (обе DLL), prepare-test-profile.ps1
docs/                     видение, опросник, Tech_Base.md, Tech_Coop.md, Tech_Mode.md, Tech_World.md, plans/, specs/001-005/
```

## Сборка, установка, запуск
- Сборка и тесты: `pwsh -File D:\work\cosmoteer-global-war\scripts\build.ps1` (net10.0, публикатор Krafs.Publicizer, ссылки на Cosmoteer/HalflingCore/0Harmony с `Private=false`). Выход: `build\mod\`.
- Установка в профиль владельца (игра должна быть закрыта): `pwsh -File D:\work\cosmoteer-global-war\scripts\install-mod.ps1` (бэкап settings.rules, копирует mod.rules/DLL/ships/strings в Mods\globalwar, прописывает EnabledMods/TrustedMods).
- Запуск: через Steam (кнопка «Играть»), модов должно быть 2: `radistmorse.modloader` и `globalwar.cosmoteer_mod (0.1.0)`.
- Логи: мод пишет `Mods\globalwar\global-war.log` сразу; игровые логи `Logs\log <дата>.txt` буферизуются до выхода. Изолированный профиль: `scripts\prepare-test-profile.ps1` + `--rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`.
- Декомпил игры/загрузчика/GF ORPG: `D:\Temp\decomp\{cosmoteer,halfling,modloader,gforpg}` (пересоздать через ilspycmd при отсутствии).

## Инварианты
- Ответы владельца - первоисточник (последнее требование владельца сильнее старых инвариантов плана: тултип кнопки разгона с названием и описанием показывается всегда); дефолты не выдавать за ответы (пометка `*`). Изменение поведения/баланса начинается с плана/видения.
- Кооп 2-4 обязателен для релиза; одиночный прототип - этап. Реальный кооп 2 ПК - стоп-гейт.
- Отказ от тихой деградации: при несовпадении числа замен/патчей мод бросает исключение и не грузится.
- Тепло сверх-разгона - отложенная идея (раздел 4 roadmap), не возвращать без явного одобрения владельца. Кулдауна нет.
- План на ≥3 шага/≥2 файла - Goldfish-ревью (2-3 reviewer на `opencode-go/hy4-flash` по правке владельца 25.12.2026, было beam-contributor) до реализации; код - `reviewer`. В отчёте строка `ревью: ...`.
- Тексты/HUD для игрока - по `D:\work\harness\slop.md` (без эмодзи, длинного тире, средней точки).

## Грабли и решения
- `Thruster.Force = 0` у неактивного сверх-двигателя приводил к NaN/крашу в `ThrusterManager.CalculateDesiredSRF` (0/0); отключать через postfix `MinActivation`/`MaxActivation` = 0, не через нулевую тягу. Торможение Recovery не отключает тягу через Force=0, а перекрывает `LinearVelocity` каждый fixed tick.
- Нагрев (если вернут) считать на деталь один раз: у 2-/3-way движков несколько компонентов `Thruster` на одной детали, выключенный компонент иначе охлаждал работающий.
- Пути в `super_engine` rules/particles должны ссылаться на `./Data/...` (сначала игра падала на недостающих `sounds/thruster_overclocked_*.wav` и `particles/...`).
- `CreateModeSpecificGui` postfix + `game.Gui.ShipGui.ShipsCard._commandsBox.AddChild` (как в GF ORPG CruiseMode); подписка на `((IFrameEvents)game.Gui).BeforeFrameInput`.
- После удаления полей из `BoostConfig` удалять/пересоздавать `globalwar.json` (старый конфиг сохраняет старые значения). 25.12.2026 удалён `AutoBrakeLeadSeconds`, из LimitsConfig убран `WorldRadiusMeters` (лишний ключ игнорируется). `SimRoot` сериализует `SimMode`; у базового `SimModeManager` нет `[GenericConstructor]` (`Sim` и `CullLocks` null после загрузки, краш в `AreAllies`), нужен свой `GlobalWarSimModeManager` и repair старых сейвов с `SimMode=None` подменой `SimRoot.<Mode>k__BackingField`.
- pwsh: нет heredoc и `\"` в двойных кавычках; правка файлов - через инструменты, длинные логи - `rg`/`Select-Object -Last`.

## Чего избегать
- Не считать непроверенное проверенным: факты только из логов/исходников/замеров.
- Не переписывать ответы владельца в опроснике; уточнения дописывать в видение (раздел 11) и план.
- Абордаж/пехота, экономика спрос-предложение, сюжетная кампания - антицели видения.
