# Tech_Coop: этап 2, кооп 2 ПК (стоп-гейт G1)

Обновлено: 25.12.2026. Статус: **G1 не пройден, тест не начат** (ждём второй ПК и второй аккаунт).

## Цель этапа 2

Доказать работу C#-мода на YAML Mod Loader в мультиплеере Cosmoteer 0.30.5a на двух машинах: реальный кооп на 2 ПК и 2 аккаунтах, один хост создаёт сетевую игру с модом, клиент подключается по сети (Steam invite, LAN или direct IP). Диагностика на одной машине (два изолированных клиента) допустима только как префлайт и не засчитывается как G1 pass. Без реального G1 этапы 3-14 стоп.

## Подготовка второго ПК

1. Cosmoteer 0.30.5a, YAML Mod Loader 1.4.4 (как на первом ПК; winmm.dll, ModLoader, доверие DLL по README загрузчика).
2. Скачать `globalwar-0.1.0.zip` из Releases: https://github.com/pluginfixs-a11y/cosmoteer-global-war/releases/tag/v0.1.0 (или свежую сборку из репозитория: https://github.com/pluginfixs-a11y/cosmoteer-global-war).
3. Распаковать в `Saved Games/Cosmoteer/<steam_id>/Mods/globalwar` так, чтобы внутри лежали `mod.rules`, `GlobalWar.dll`, `ships/`, `strings/`.
4. Включить мод `globalwar.cosmoteer_mod (0.1.0)` в меню модификаций (модов должно быть 2: `radistmorse.modloader` и `globalwar.cosmoteer_mod`).
5. Проверить на втором ПК `Mods/globalwar/global-war.log`: `PATCHES applied=14 failed=0`, `BOOT ok: all required patches applied`, затем `GUI installed for CareerGameModeManager` (или Creative).

## Что проверять в мультиплеере (G1)

Записывать в этот файл: кто хост, версии игры/YAML/мода, способ подключения, режим (Career/Creative), корабли, пути к логам, хвосты логов и время событий.

1. **Загрузка и патчи на обоих ПК.** В обоих `global-war.log`: `CONFIG loaded`, `LIMIT config worldRadius=2000000`, `LIMIT patched SimShipsManager.FixedUpdate replacements=2 -> 2000000`, `LIMIT patched PathfinderState.IsPassable replacements=1 -> 2000000`, `PATCHES applied=14 failed=0`, `BOOT ok`, `GUI installed`. `LIMIT ShipPhysics.MaxAbsLinearVelocity rules=∞ applied=∞`.
2. **Хост и клиент видят друг друга.** Хост создал кооп-игру с модом, клиент подключился; оба видят корабли, каждый управляет только своим (правый клик MoveCommand, H очищает приказ).
3. **Транспорт разгона.** Хост и клиент по очереди нажимают K (или кнопку разгона) на своём корабле: в логах обоих ПК `BOOST toggle ... -> Charging` и `BOOST ... Charging->Active`, затем `BOOST ... Active->Recovery/Idle` для одного и того же ship id примерно в одно время. Попытка управлять чужим кораблём не должна проходить (`BOOST net unauthorized`/`rejected`). Транспорт: `BoostNetwork.RequestToggle` -> `NetManager.EnqueueInput(new MPBoostInput(payload))`, `BoostPatches.AllowMPInput` разрешает `MPBoostInput`.
4. **Синхронизация фаз.** Зарядка 10 с, переход в Active и Recovery на обоих клиентах в один тик (сверить `at=` в строках `BOOST ship=...` и `TELEMETRY` на обоих логах). Кулдауна нет: после Recovery сразу повторный запуск.
5. **Авто-торможение.** Корабль летит по MoveCommand к точке на сверх-скорости: в логах обоих ПК `BOOST auto-cancel: approaching destination ship=... dist=... speed=... lead=...` и `->Recovery` в одну фазу; остановка у цели, без перелёта больше радиуса прибытия. Авто-отмена сейчас локальная (не отдельный `MPInput`) и полагается на детерминизм симуляции: если фазы разошлись, добавить сетевое действие и повторить. Отдельно проверить: Active в точке назначения -> `CancelToIdle` на обоих, ручной разгон без MoveCommand не отменяется сам.
6. **Срыв зарядки уроном.** Выстрелить по заряжающемуся кораблю (или ударить/столкнуть): на обоих ПК `BOOST charge cancelled by damage ship=... part=... oldPhase=Charging newPhase=Recovery` в одну фазу (сейчас `OnPartDamaged` -> локальный `ForceRecovery`).
7. **Щиты, оружие, системы.** В Charging/Active/Recovery щиты и оружие boosted-корабля не работают на обоих клиентах (выстрел не проходит, щит не держит); после Idle восстанавливаются. Сверх-двигатель работает только при `SuperEnginesActive`, в Idle/Recovery отключён.
8. **Лимиты и скорость.** Разогнаться выше 600 м/с (x5 хватает 601+ на Model-S; x6/x7 со сверх-двигателями): `LIMIT SPEED>600` на обоих, `maxLinear=∞`. Проверить, что корабль на сверх-скорости не телепортируется/не рассинхронизируется, столкновение/таран без NaN и краша. Дальность >100 км (стена 2 000 000 м, камера, pathfinder) проверить по возможности.
9. **HUD и кнопка.** HUD только в Charging (статус и полоса зарядки) и Recovery (статус и полоса торможения); в Active плашки нет, кнопка разгона выбрана; в Idle пусто. Тултип кнопки «Сверх-разгон» с коротким описанием и K; тёмного фона у иконки нет.
10. **Стабильность.** 10+ минут в одной сессии с разгонами, торможениями, уроном и перестрелками: нет desync-диалога, checksum mismatch, крашей; в обоих `global-war.log` нет `BOOST tick error`, `BOOST assist error`, `BOOST bind drag error`, `GUI update error`.

## Известные ограничения и что уже проверено (одиночка)

- База в одиночном режиме: 14/14 тестов, 14 патчей, загрузка сейва без крашей (сборка 25.12.2026 18:47, коммит `e6db86c` / `d657346`).
- В одиночном режиме владелец проверил базовый разгон, торможение, медленный разгон, HUD и кнопку; новая логика Recovery (активное торможение, drag 0, пропуск `Thruster.ApplyForce`) и авто-торможение в полёте проверены только краш-тестом, числа перелёта (overshoot) не сняты.
- Не проверено в одиночке: `>100 км` и камера/pathfinder, срыв зарядки уроном, save/load `super_engine` и сейв без мода.
- Авто-торможение, срыв зарядки уроном и HUD в MP не проверялись; `Tech_Coop` протокол ниже заполняется по итогам теста.

## Протокол G1 (заполнить после теста)

- Дата/время:
- Хост (ПК, аккаунт, Steam/YAML/версия мода):
- Клиент (ПК, аккаунт, Steam/YAML/версия мода):
- Способ подключения (Steam invite / LAN / direct IP):
- Режим и сценарий:
- Результаты пунктов 1-10 (pass/fail + хвосты логов обоих ПК):
- Desync/краши за 10+ минут:
- Вывод: G1 pass / G1 blocked (причина):
