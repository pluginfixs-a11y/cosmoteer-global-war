# Goldfish плана 7.5: полнота + исполнимость (hy4-flash, проход 1)

- major | план §1.6 `TickContacts`/`GetStationAttackerFaction` | пара `S<id>` создавалась для любого врага в 8 км (включая конвои и флоты не в `Attack`), `byFaction` эвристикой | гейтить пары `State==Attack && TargetStationId==station.Id && !HuntPlayer`, конвои исключить; `byFaction` из реального урона (`DamageAttribution.LastSourcePlayer` -> `TeamForPlayerIndex`), эвристика fallback.
- major | шаг 0, §1.6 | не разобран iceman-01 major про `ResolveRealBattle` при капитуляции | добавить Core-шаг резолва pending-пар при капитуляции + регрессионный тест.
- major | §1.5 `PirateRespawnRules.Tick` | респавн всегда брал базу с минимальным id, все 16 пиратов у одной базы | круг по живым базам, `PatrolCenter` у поля; тест привязки после респавна.
- major | §1.3, `StrategyRuntime.cs:1817` | `AttackCommand.Target` попадает в `EncodeShipState` и тянет граф цели в `StateBytes` | перед снимком заменять confirmed `AttackCommand` на `Move`/`NullCommand`, roundtrip-тест.
- minor | шаги 8, 11 | `PATCHES applied=30 failed=0` не включено в критерии смоука/ворот | добавить явную проверку.
- minor | шаг 7 | нет Core-тестов `RealBattleTracker.Sync`/`CloseForWipedUnits` и `ResolveRealBattle` для `S<id>` | добавить.
- minor | шаг 9 | в 50 ч `IsMaterialized` всегда false, «station-пары/pinned AI» хэш не меняют | указать фактические причины.

Все 4 major и minor учтены в `plan.md` до кода.
