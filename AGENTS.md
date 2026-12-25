# Cosmoteer: «Глобальная война» - источник истины

Обновлено: 25.12.2026. Держать ≤60 строк.

## Что это
Мод для Cosmoteer 0.30.5a: живой военный мир в одной огромной системе без варпов, кооп 2-4 (C# через YAML Mod Loader, свой загрузчик не пишем). Целимся в текущую 0.30.5a, Career 2.0 не ждём.
## Документы
- Видение: `docs/Cosmoteer_Global_War_Vision_v1.md` (v1.1).
- Ответы владельца (первоисточник): `docs/Cosmoteer_Global_War_Questions_v1.md`.
- План этапов: `docs/plans/roadmap.md`; план базы: `docs/plans/base-boost.md`.
- База (числа, конфиг, проверено/не проверено, чеклист): `docs/Tech_Base.md`; кооп/G1: `docs/Tech_Coop.md`; режим/API Этапа 3: `docs/Tech_Mode.md`, план `specs/001-global-war-mode/plan.md`.

## Текущее состояние (25.12.2026)
Установлено в профиль владельца (`Saved Games/Cosmoteer/76561199240971302/Mods/globalwar`); сборка 25.12.2026 20:58 (Этап 3) ставится и грузится: `BOOT ok`, `PATCHES applied=14 failed=0`, 41/41 тестов, режим «Глобальная война» в «Новая игра».
- Стена 2 000 000 м (2+1 замена `100000f` + prefix камеры), скорость `MaxAbsLinearVelocity = Infinity`, `MaxBorders` ±500. Проверено: >600 м/с (601.1 на x5, пик 944.4 на x7); >100 км, камера/pathfinder не проверены (макс. 49.3 км).
- Разгон: зарядка 10 с (drag x8, target 0.5), Active x5 (+1.0/сверх-двигатель, потолок 10, масса 3000-30000 т scale 1.0-0.5), Recovery 7.5-15 с, кулдауна нет. K (`Boost.Hotkey`), B = редактор; тепло/расплав удалены из рантайма (идея).
- Тяга не множится (`ThrustFactor=1`), drag `1/target^3`; обычное ускорение ~62 м/с^2, предельная скорость Model-S 125.8 м/с. HUD (статус+полоса) только в Charging и Recovery; в Active плашки нет, кнопка выбрана; в Idle скрыто (требование владельца 25.12.2026). Тултип кнопки «Сверх-разгон» с описанием показывается всегда, иконка без тёмного фона.
- Recovery: активное торможение `velocity = BrakeVelocity * exp(-rate*t)` до 1% скорости, drag отключён (factor 0), thrusters пропускают `ApplyForce` в Recovery; flight assist в Charging/Active доворачивает вектор скорости к точке `MoveCommand` (tau 0.35 с, до 1 рад/с).
- Авто-торможение (`BoostAutoCancel.Decide`): в Charging/Active по `MoveCommand` с точкой и `dist <= max(arriveRadius, BrakeDistance(speed, RecoveryDuration))` -> Recovery (без порога выравнивания); Active в точке назначения на скорости <=1 -> `CancelToIdle`; без MoveCommand авто-отмены нет (ручная отмена K). Новая логика торможения в полёте не проверялась (проверяет владелец, агент - только краши).
- Деталь `globalwar.super_engine` (наследует `base_med_part_terran_overclock.rules`), цена 60 steel/40 coil/10 tritanium/5 hyperium, ThrusterForce 1500, MaxHealth 5000, ProhibitBelow 18; 2 шт. -> x7.
- G1 пройден 25.12.2026 (MP 2 ПК, хост-лог без ошибок, протокол `docs/Tech_Coop.md`; лог клиента не приложен). Этап 3 (каркас режима «Глобальная война»): SP-режим `[SPGameModeConfig("GlobalWarMode",...)]` в «Новая игра» (форма: Main/Observer/DevShow, сложность NormalPlus, сид, размер 1/2/4 млн м с блокировкой Start до перезапуска), `GlobalWarInit` (`TypeName="GlobalWar"`), `GlobalWarGameModeManager` (`TypeName="GlobalWarMode"`, `StateJson` schema v1, профиль owner/money/reputation/shipSlots/fleetSlots, деньги = `PlayerState.Money`, HUD-строка, вкладка настроек), настройки `globalwar.json` из формы и в игре, live `Boost.*`/`Hotkey`, `Limits.*` после перезапуска. Проверено: сборка 41/41, краш-прогон, новая война Main и QuickSave/QuickLoad в изолированном профиле (`MODE loaded`, `MODE START loaded=True`), форма и диалог настроек в профиле владельца; ошибок в логе нет. Осталось: ручной тест владельца (live-настройки, WorldRadius, Observer/DevShow, сейв без мода, вкладка в игре) - чеклист `specs/001-global-war-mode/plan.md` шаг 7.2.
- Не проверено (база): >100 км, срыв зарядки уроном, save/load `super_engine`, `LIMIT SPEED>600` в MP; подробности `docs/Tech_Base.md`.
- Код базы, `mod/`, `scripts/`, `src/`, `tests/`, `docs/plans/` закоммичены; GitHub: `pluginfixs-a11y/cosmoteer-global-war` (public, релиз `v0.1.0`), контрибьютор `GGhanera` (write, приглашение отправлено, ожидает принятия).

## Структура
```
src/CosmoteerGlobalWar/   C#-мод (ModEntry, Limits, BoostConfig/Math/State/Manager/Patches/Network/Gui, PatchReport, GlobalWarState/Init/ModeManager/ModeConfigGui/SettingsGui/Hotkey)
mod/                      mod.rules, strings/{en,ru}.rules, ships/super_engine/
tests/GlobalWar.Tests/    xUnit: BoostMath/BoostTimers/BoostAutoCancel + GlobalWarState/GlobalWarConfig (41 штука)
scripts/                  build.ps1 (тесты+сборка+копирование mod в build/mod), install-mod.ps1, prepare-test-profile.ps1
docs/                     видение, опросник, Tech_Base.md, Tech_Coop.md, Tech_Mode.md, plans/, specs/001-global-war-mode/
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
- После удаления полей из `BoostConfig` удалять/пересоздавать `globalwar.json` (старый конфиг сохраняет старые значения). 25.12.2026 удалён `AutoBrakeLeadSeconds`.
- pwsh: нет heredoc и `\"` в двойных кавычках; правка файлов - через инструменты, длинные логи - `rg`/`Select-Object -Last`.

## Чего избегать
- Не считать непроверенное проверенным: факты только из логов/исходников/замеров.
- Не переписывать ответы владельца в опроснике; уточнения дописывать в видение (раздел 11) и план.
- Абордаж/пехота, экономика спрос-предложение, сюжетная кампания - антицели видения.
