# 013-10: iceman — обещания владельца vs код + MP/сеть/кооп (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only. Волна 2.

**Источники:** `docs/Cosmoteer_Global_War_Questions_v1.md`, `docs/Radar_Questions_2026-12-26.md` (Q3/4/10/19/28/36-42), `docs/Owner_Feedback_2026-12-26.md`, `docs/plans/roadmap.md` (этапы 5.5/6-13), `docs/Tech_Coop.md`, `docs/Tech_Mode.md` §12, код `src/CosmoteerGlobalWar/*`, `src/GlobalWar.Core/*`.

## Обещано vs код (MP/радар/режимы)

- [major] Лок/СПО не влияет на бой/ИИ: владелец Q33/34/37/42 (`Radar_Questions_2026-12-26.md:83-84,100,115-116`) хотел «ИИ реально действует по СПО/лок даёт наведение и точность, влияет на автобой»; в коде только расчёт контактов/RWR/lock (`RadarRuntime.cs:603-625`, `GlobalWar.Core/Radar/*`), нет применения к оружию/ИИ/автобою. Статус: отложено (roadmap:150/146), не забыто, но контракт геймплея не закрыт.
- [major] «Свои станции как источники контактов радара» не сделано: отклонение зафиксировано (`RadarRuntime.cs:408-413` ставит `IsObserverOwn=false`, «deferred to 007c»); roadmap 007d/007e тоже откладывает (roadmap:146,150). Обещание владельца Q1/38 частично не выполнено.
- [minor] Ложные контакты/настройки/звуки радара: Q10/Q19/28/43 обещают ложные контакты, звук обнаружения/лока, настраиваемые числа. В коде только поле `FalseContactChance` без использования (`RadarTuning.cs:86`), звуков радара нет, числа есть в конфиге (`BoostConfig.cs:14,96-107,193-200`), отдельного GUI радара нет. Статус: ложные контакты/звуки отложены (roadmap:150), настройки частично есть (json).
- [minor] DevShow/Observer: DevShow — скелет (`GlobalWarModeManager.cs:283-286`), roadmap 12c требует доработать. Observer экономика обнуляется кодом, visibility через камеру (`WorldAnchors.cs:26-50`), ручного game-evidence нет. Статус: частично/не верифицировано.
- [minor] MP ограничения/кооп 2-4: G4 «кооп 2-4 обязателен». Реально в MP стратегия/радар/LOD отключены (`StrategyRuntime.cs:112-122,153-157`; `RadarRuntime.cs:186-196`; `AsteroidFieldLod.cs:64-72`; `WorldSpawner.cs:42-45`), MP-режим только Main (`GlobalWarInit.cs:29-42`). Статус: этап 13 осознанно не сделан.

## MP-путь (что реально есть)

- [major] Синхронизация есть только для буста: `BoostNetwork.RequestToggle` шлёт `MPBoostInput` (`BoostNetwork.cs:67-84`), разрешён `BoostPatches.AllowInputPostfix` (`BoostPatches.cs:243-249`), Execute валидирует sender/ownership (`BoostNetwork.cs:31-65`). Стратегический контракт не работает: `MPStrategyInputV1.Execute` no-op/log-once (`MPStrategyInputV1.cs:45-58`), input разрешён для любого GlobalWar sender (`BoostPatches.cs:210-217`) — безопасно сейчас, но протокол не применяет snapshot/delta/ack.
- [major] Десинк-риск буста (известный): авто-отмена и срыв зарядки локальные, не MPInput (`BoostManager.cs:307-354`; `BoostPatches.cs:200-203,190-198`), подтверждено `Tech_Coop.md:25-26,37`. Состояние буста не сериализуется (`ConditionalWeakTable` в `BoostManager.cs:110`) — при сейве/переподключении фазы потеряются.
- [minor] Static Active leak: `GlobalWarGameModeManager.Active` ставится в ctor/load (`GlobalWarModeManager.cs:84,154`), не очищается; `GlobalWarSimModeManager.AreEnemies` читает его. Риск stale-state после выхода/смены режима (один процесс).
- [minor] Карта войны в SP с `NetManager==null`: `WarMapPatches` открывает карту и при null netmanager (`WarMapPatches.cs:49-67`), но `WarMapGui.IssueOrder` жёстко отклоняет `reason=no-netmanager` (`WarMapGui.cs:788-792`) — приказ с карты невозможен в таком SP-контексте (не проверено, бывает ли null в SP).
- [minor] Save/load в MP: явной MP-синхронизации стратегии/сейва нет (стратегия выключена). Реконнект/late-join не поддержан ванилью (roadmap:245) — «не проверено» в коде.

## Недоделки/заглушки (похоже осознанно)

- `MPStrategyInputV1` «stage 13» (`MPStrategyInputV1.cs:10-13`); `DevShow` skeleton (`GlobalWarModeManager.cs:283-286`); `RadarRuntime` комментарий о 007a deviation (`RadarRuntime.cs:408-413`).

## Дешёвые улучшения

- [quickwin] Очистить `GlobalWarGameModeManager.Active=null` при выгрузке/смене режима (~10-20 строк).
- [quickwin] В `MPStrategyInputV1.Execute` проверять sender/host (как в Boost) до no-op (~15-30 строк).
- [quickwin] `WarMapGui.IssueOrder`: при `NetManager==null` локальный путь команды вместо reject (~30-60 строк, нужен vanilla API — не проверено).
- [quickwin] Логировать/считать `FalseContactChance` как not implemented или убрать из пользовательских ожиданий (~10-30 строк).
- [quickwin] Debug-log рассинхрона буста при входящем `MPBoostInput` (~20-40 строк).
