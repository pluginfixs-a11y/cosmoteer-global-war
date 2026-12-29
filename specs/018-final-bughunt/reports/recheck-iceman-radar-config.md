# Recheck iceman (radar/config/mode) — iter 018

Объём: diff `51de376..HEAD` по Radar/Config/Mode (BoostConfig, RadarHotkey, RadarRuntime, RadarGui, RadarSystem, RadarTuning, GlobalWarModeManager, ModEntry, WorldAnchors, AsteroidFieldLod) + связанные тесты. Билд/тесты не гонял (в задании уже 457/457 green); проверки — чтение кода и трассировка путей.

## Находки

- [minor] [src/GlobalWar.Core/Radar/RadarTuning.cs:138,180] — `CabinClarity` проверяется на finite/>0, но отсутствует в upper-bound блоке (рядом Cone/Hemisphere/SphereClarity ограничены `<=100`). Конфиг с `"CabinClarity": 1e30` (finite) проходит `Validate()`/`Load()`, дальше значение уходит в clarity (runtime: `RadarRuntime.cs:948`) и может разогнать прогресс/математику до Inf. → при битом/злонамеренном конфиге радар получает неконтролируемую clarity вместо отказа загрузки. → фикс: добавить `|| CabinClarity > MaxFactor` в проверку mode factors (1 строка). → риск низкий. → проверка: код + аналогия с уже исправленным F22/upper-bound review (проверено кодом; тест на huge finite для CabinClarity отсутствует).
- [minor] [src/GlobalWar.Core/Radar/RadarSystem.cs:691,783,907] — при не-finite `ctx.Time` (NaN/Inf) `Step` всё равно пишет `observer.LastStepTime = ctx.Time` и `Snapshot()` пишет `SnapshotTime = (float)time`. `SweepDegreesAt` NaN уже гасит (стр.179), но `ContactWorldPosition` при finite времени и NaN `SnapshotTime` получает `NaN` age (`time < NaN` = false) и возвращает false, т.е. контакт теряет world-позицию до следующего finite snapshot. → единичный NaN-time тик может на время «сломать» позицию/отрисовку контакта. → фикс: если `!double.IsFinite(ctx.Time)`, нормализовать к `LastStepTime`/0 и форсировать `dt=0` (3-5 строк). → риск низкий. → проверка: трассировка кода (гипотеза по достижимости в рантайме; защита дефенсивная).

## Проверено, явных дефектов не подтверждено

- F36/F38: `Illuminated` считается по геометрии best-корабля (`litByBest`, сектор+DetectionRange), совпадает с `UpdatePlayerLocks` (тот же набор условий по геометрии); новые контакты создаются с `Illuminated=false`, но они в этот тик ещё не Tracked/Classified, поэтому `TryTogglePlayerLock` их всё равно не берёт.
- F37/F40: dt санитизируется (`float.IsFinite && >0`), micro-rewind (`time < LastStepTime`) считается rewind, beam crossing требует `dt>0 && !timeRewind`; пассивный best не даёт reveal/refresh (`observer.BestActive`).
- F01/F29: выборка пере-пинится до hotkey (и на паузе), pin-step идёт с `dt=0` и `pinTime=LastStepTime` чтобы не сдвигать время; имя best не сканируется каждый шаг.
- F02/F03: alpha arc для BearingOnly имеет низкий пол (0.12), дуга не соединяет точки через clipped/вне viewRect.
- Hotkey/config: `TryParseRadarHotkey` режет пустые части/модификатор как main key; Boost/Radar валидируют NaN/Inf и верхние границы (кроме CabinClarity выше). `ApplyLiveConfig` ловит исключение и не ломает цикл.
- WorldAnchors/AsteroidFieldLod/GlobalWarModeManager/ModEntry: try/catch не прячут обязательное состояние, только локальный fail-safe/лог/cleanup.

## Итог

Blocker/major: 0. Minor: 2 (1 validation gap, 1 defensive non-finite-time). Quickwin: оба <=5 строк.
