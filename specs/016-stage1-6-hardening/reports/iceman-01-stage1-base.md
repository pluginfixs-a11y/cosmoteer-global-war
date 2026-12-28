# 016 iceman-01: этап 1 (база, разгон, лимиты, конфиг, строки)

Область: `Boost*.cs`, `Limits.cs`, `ModEntry.cs`, `GlobalWarSettingsGui.cs`, `mod/strings/{ru,en}.rules`, `mod/mod.rules`, `mod/ships/super_engine/*`, тесты `BoostMathTests.cs`, `GlobalWarConfigTests.cs`. Код/тесты/конфиги не менял, build/тесты не запускал (read-only).

Проверено в исходнике: state machine/timers (`BoostTimers`/`BoostMath`/`BoostAutoCancel`/`BoostAiPolicy`), drag/turn cap/brake, damage cancel, AI boost API, shield snapshot/restore, MP input (`MPBoostInput` payload/id/auth), patch targets/priorities/fail-fast, config load/save/migration/validation (hotkey hooks), limits wall/pathfinder/camera/velocity + non-GW reset, settings GUI apply/revert/validation, строки ru/en (208/208 ключей, паритет), super_engine rules/ID/paths.

## Находки

1. **major** `src/CosmoteerGlobalWar/BoostGui.cs:241-247,258,267,276`
   - Сценарий: выбрать корабль, запустить разгон, дождаться конца Recovery -> Idle; или выбрать не-eligible корабль после показа HUD.
   - Риск: HUD противоречит принятому контракту этапа 1 («Idle - HUD пуст, ... нет подсказок», Tech_Base; комментарий кода «no indicators and no hints at all»). Полоса/текст/выделение кнопки могут остаться от прошлого состояния.
   - Причина (по исходнику): `Hide(BoostGuiWidgets widgets)` принимает struct по значению и мутирует только копию; реальные `button/indicator/bar` не очищаются. Вызовы в `UpdateFrame` при `!eligible` и при `phase == Idle`.
   - Фикс (набросок): `private static void Hide(ref BoostGuiWidgets widgets)` + `Hide(ref widgets)` или передавать реальные объекты/сделать widgets классом. Риск низкий, 1-3 строки.

2. **minor** `mod/ships/super_engine/super_engine.rules:1-120,152-279` (и наследование `<./Data/ships/terran/base_med_part_terran_overclock.rules>/Part`)
   - Сценарий: поставить `globalwar.super_engine`, использовать ванильный overclock детали; наблюдать тепловую механику/secondary tooltip.
   - Риск: расхождение с формулировкой «Тепло и расплав отключены и удалены из рантайма (отложенная идея)» (Tech_Base/AGENTS/roadmap этап 1). C#-разгон тепла не добавляет, но YAML детали содержит overclock heat producer/storage/thermal ports/effects и tooltip `ThrusterHeatGeneration`.
   - Доказательство: в rules есть `OverheatEffects`, `Overclock_CombinedHeatInput`, `Overclock_ThrusterHeatProducer`, thermal ports, `HeatGenerationStatProvider`; `GlobalWar` C# не патчит тепло.
   - Фикс (набросок): если heat отложен полностью - убрать/обнулить heat-компоненты/secondary heat stat в part rules; если сохраняем ванильный overclock детали намеренно - уточнить в Tech_Base/описании детали, что речь только о тепле сверх-разгона. Риск средний (меняет поведение детали, нужен in-game smoke).

3. **minor** `src/CosmoteerGlobalWar/BoostManager.cs:748-767,517-528`
   - Сценарий: во время Active внешний код/другой патч сбрасывает `PhysicsWrapper.MaxAbsAngularVelocity`; до следующей фазовой смены нет повторного применения.
   - Риск: медленный поворот Active (`ActiveTurnRateFactor`) может потеряться до Recovery/Idle. Комментарий в `ApplyTurnCap` говорит про идемпотентное пере-применение, но вызов только в `OnTransition` при входе в Active.
   - Фикс (набросок): вызывать `ApplyTurnCap` в `Tick` пока `phase == Active` (или периодически) с уже существующей idempotent-логикой. Риск низкий.

4. **quickwin** `src/CosmoteerGlobalWar/BoostGui.cs:241-276`
   - Эффект: чинит п.1 и убирает stale HUD после разгона.
   - Фикс: `ref` struct или прямые параметры; 1-5 строк, без изменения логики фаз.

5. **nit** `src/CosmoteerGlobalWar/BoostManager.cs:330-339`
   - Сценарий: `AttackCommand` / `MoveCommand` без `Location` в Charging.
   - Риск: автo-отмена идёт в `ForceIdle` (минуя Recovery). Для Charging это обычно безопасно (скорость уже снижена), но отличается от пути «Active -> Recovery/Idle» и от общего текста «с торможением»; поведение стоит подтвердить владельцем.
   - Фикс: для Charging в этом случае выбирать `ForceRecovery` (или явно задокументировать как intentional). Риск низкий/средний (меняет UX торможения).

## Не дефекты этапа 1 (по границе задачи)
- Этап 7: AI boost/радиальные настройки/кооп-поведение beyond G1, физические станции, мост реального боя.
- Q115/Q116/Q121/Q125/Q113 как будущие фичи (визуал/звук, энергия в двигатели, продажа/конвои, расширение AI).
- 007b+ radar/кооп runtime замечания из AGENTS (только если не ломают этап 1).

## Самопроверка
- Вложенный проверяющий субагент: **не запускался** (read-only анализ небольшой области; проверка выполнена вручную повторным чтением указанных строк/команд `Select-String`).
- Ограничение: игра/сборка/тесты не запускались; п.2 по overclock heat требует in-game подтверждения.