# DeepSeek re-review 3 (round-2 fixes), 28.12.2026

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only.
Дифф: `8551305..623affa` (фиксы по deepseek-review-1/2). Прочитано с вызовами и декомпилом: BoostNetwork/BoostPatches/BoostGui/BoostNetRules, DamageAttribution, BoostConfig, GlobalWarState, ModEntry, GlobalWarModeManager, RadarRuntime, RadarSystem, StrategyRuntime, StrategicAI, WarState, MapSelectionInfo, HexSectors, тесты; `CreativeGameModeManager.cs:409-420`, `PlaceShipState.cs:111,299-311`, `NewShipState.cs:52`, `ShipAllegianceMenu.cs:98-105`, `CommandManager.cs:698-705`, `BaseSPManager.cs:87`, `SPManager.cs:83`, `RecordableSPManager.cs:110-114`, `BaseMPManager.cs:901-936,1016-1027`, `GameModeManager.cs:716-759`, `GameRoot.cs:1073-1136`, `Part.cs:1898-1909`, `DamageEffectRules.cs:83`, `GameRoot.cs:628-634`.

**Итог раунда 2: 0 blocker, 1 major, 3 minor, 4 nit.**

## Major

1. major `src/CosmoteerGlobalWar/BoostNetwork.cs:59` + `BoostGui.cs:229,237,285`: фикс T05 не закрывает Creative по умолчанию. В Creative SP/MP `LocalPlayerIndex = -4`, но корабли НИКОГДА не имеют `Metadata.PlayerIndex == -4`: `PlaceShipState.GetShipPlayerIndex` при `LocalPlayerIndex < 0` отдаёт 0 (`PlaceShipState.cs:299-311`), `NewShipState.cs:52` тоже 0, `ShipAllegianceMenu` даёт только 0..7/-1..-3. `BoostGui` не включает кнопку (`owned=false`), а `Execute` (`ship.Metadata.PlayerIndex == playerIndex`) пишет `BOOST net unauthorized ship=... owner=0 player=-4`. Работает только Creative с явным PlayAs 0..7. Фикс: при `playerIndex == CreativePlayerIndex` в `CreativeGameModeManager` опираться на `ship.Commands.IsCommandableBy(playerIndex)` (для -4 ваниль возвращает true); в `BoostGui` вынести `owned` в helper с тем же правилом.

## Minor

2. minor `BoostGui.cs:89-92`: наблюдатель в Creative MP тоже имеет `LocalPlayerIndex == -4` (`GetInitObserverPlayerIndex` возвращает -4, `CreativeGameModeManager.cs:417-420`), поэтому sentinel-проверка пропускает установку GUI наблюдателю. Фикс: `game.TryGetHumanPlayerIndex(game.NetManager.LocalPlayerID, out int self) && self == -4`.
3. minor `RadarRuntime.cs:443-444`: сброс `_initLogged/_lastBestKey` не ставит `_forceStep = true`; при применении конфига на паузе `Step` не вызывается, `BestMode`/подписи остаются старыми до снятия паузы. Фикс: `_forceStep = true` в конце `ApplyConfigIfChanged`.
4. minor `RadarSystem.cs:339`: на первом шаге после `ResetStepState` (NaN) в Sphere `prevSweep = sweep` подавляет дугу текущего интервала `(sweep - dt·speed, sweep]`; bouncing-режимы считают интервал через `prevSweepTime = ctx.Time - dt` - несогласованно. Фикс: при NaN брать `SweepDegreesFor(..., ctx.Time - dt, t)`.

## Nit

5. nit `ModEntry.cs:32-35`: `catch` обнуляет `_currentGame` безусловно, мог бы стереть более новую игру.
6. nit `StrategyRuntime.cs:750-769`: catch в `RunPass` не логирует `STRAT job error record=... failReason`.
7. nit `tests/GlobalWar.Tests/StrategicAITests.cs:379-392`: T50-тест не проверяет `fleetA.FactionId == Pirates` и конверсию `Ships`; «LoserIdle» проверен на тике 301, когда пиратская ветка не решает.
8. nit `MapSelectionInfo.cs:459-481`: ветка `remaining < 0` недостижима при `n <= 6` долях (`floor(x+1e-4) <= x+1e-4`, сумма <= 100); для 101 нужно >= 101 доли. Тестом не покрыть на валидных данных.

## Проверено, дефектов нет

(a) `-4` действительно у всех людей в Creative SP/MP и у наблюдателей; `-5` отбивается `TryGetHumanPlayerIndex`; в Career/GW отрицательных индексов нет, `creativeSentinel` требует `is CreativeGameModeManager`; `OverridePlayerIndex = -4` только в dev-replay. (b) `game.Mode` валиден в `BaseSPManager.EnqueueInput` и `SPManager.Update`; SP передаёт `LocalPlayerIndex` и `LocalPlayerID = Zero`; `SetHumanPlayerIndex(Zero, GetInitHumanPlayerIndex(null,0))` даёт `TryGetHumanPlayerIndex(Zero) == LocalPlayerIndex` для Career/Creative/GW. (c) очистка при source<0 соответствует контракту T51 «последний урон». (d) catch окружает только `Save`, дефолт-ветка бросает, миграция идемпотентна. (e) Observer v4 остаётся строгим, DevShow v4 нормализуется. (f) `Game` get-only, `Mode.Dispose()` вызывается из `GameRoot.Dispose()`; `ReferenceEquals` не даёт стереть новую игру. (h) catch в `RunPass` делает rollback только при `_matJob != null`, затем `_matJob = null; inProgress = false`; `HandleMaterializeFailure` вызывается один раз; `RollbackMaterializeJob` идемпотентен.

## Не покрыто тестами (на момент раунда 2)

- `MPBoostInput.Execute` / `AllowInputPostfix` / `RequestToggle` для Creative с `-4` (корабль с `PlayerIndex=0`, отправитель `-4`).
- `LoadOrCreate` при незаписываемом `globalwar.json`.
- `DamageAttribution` «игрок ударил, затем безысточниковый урон -> атрибуция снята».
- `ApplyConfigIfChanged` и rollback в `RunPass`.
- `RadarSystem` первый Sphere-шаг после `ResetStepState` (NaN).
