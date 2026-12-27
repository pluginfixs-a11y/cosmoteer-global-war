# 013-01: iceman — стратегическое ядро (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only.

**Проверено:** `StrategySim/TickFleets/Convoys/Contacts/Sieges`, `StrategicAI`, `TerritoryState`, `WarState/FactionModel`, `Strategy*` (initializer/tuning/records/hash/eventtext/lifecycle/materialization/protocol), `SimHarness`, тесты `Strategy/War/Territory/StrategicAI/Faction`; docs `Tech_War/Factions/roadmap` (этапы 6-8).

## Находки (по важности)

- [major] `StrategySim.cs:597-700` — один юнит может попасть в 2+ записи `resolved` за тик (проверка кулдауна только до добавления, `NextBattleTick` ставится в цикле разрешения); результат: двойной автобой/потери/события/статистика. Фикс: перед `Resolve` перепроверить `tick < NextBattleTick` для обеих сторон и `continue`.
- [major] `StrategySim.cs:872-879`, `900-916` — ретаргет endpoint'а конвоя при захвате/уничтожении станции: если у владельца осталась 1 живая станция, `NearestLiving(..., excludeId=FromStationId)` возвращает её же (`:915`), `From==To`; торговый конвой крутит груз вхолостую, запись жива вечно. Фикс: если кандидат == excluded и альтернатив нет — оставить ссылку/пометить конвой остановленным.
- [minor] `StrategySim.cs:80-91,98-131` — пустые флоты/конвои удаляются только в конце `Tick`; до этого они проходят AI/движение/снабжение (без эффекта, но лишняя работа/событийная задержка).
- [minor] `StrategySim.cs:479-525,62-523` — экономика-заглушка несимметрична: производство ограничено `StationStock` (`supplies/ammo/fuel/iron/copper/carbon`), `gold/tritanium/sulfur/uranium/hyperium` только убывают; `Unload/Mining` кладут до `StationCap*4`, `Produce` не растит выше `max(cap,current)` (`:185-186`). Риск: долгий прогон вырождает торговлю в нули. Фикс: единый cap + периодический рефилл товаров/переработка ore.
- [minor] `WarState.cs:201-217` — `NotifyMotherShipLost` не блокируется после капитуляции/победы; можно накопить штраф/события в «песочнице». Фикс: `if (war.WinnerFactionId != -1) return;`.
- [minor] `StrategySim.cs:690-699`/`AutoBattle.cs:99-119` — NaN в `ShipRecord.HealthFraction`/силе пройдёт в siege/autobattle (`Math.Clamp/MathF.Max` с NaN дают NaN) и испортит `station.Health`; SimHarness ловит, рантайм-валидация состояния — нет. «Не проверено» на реальных сейвах.

## Тест-пробелы

- Нет теста на «один флот контактирует с двумя врагами в один тик» (ловит double-resolve);
- нет теста на ретаргет конвоя при 1 живой станции владельца;
- нет теста на `NotifyMotherShipLost` после капитуляции;
- нет теста на NaN/Infinity в полях записи при `Tick/Validate`.

## Дешёвые quickwin'ы

- [quickwin] Починить double-resolve в `TickContacts` (`StrategySim.cs:674-700`, ~3 строки).
- [quickwin] Guard в `NotifyMotherShipLost` после `WinnerFactionId!=-1` (`WarState.cs:203-207`, ~2 строки).
- [quickwin] В `RetargetStationReferences` детектировать self-loop endpoint'а (`StrategySim.cs:870-880`, ~10-20 строк).
- [quickwin] Нормализовать economy cap/рефилл (`StrategySim.cs:165-188,462-525`, ~20-40 строк).
- [quickwin] Добавить 2 регресс-теста (multi-contact one-tick, convoy retarget single-station) (~40-80 строк).
