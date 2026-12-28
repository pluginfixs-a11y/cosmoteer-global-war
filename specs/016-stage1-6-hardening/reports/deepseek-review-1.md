# DeepSeek review 1 (batch A: Core / validation / rules), 28.12.2026

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only.
Дифф: `075a85c..8551305`. Прочитано целиком: StrategicAI, WarState, TerritoryState, MapDescription, MapSelectionInfo, StrategySim, StrategyInitializer, StrategyMaterializationPlanner, StrategyProtocol, StrategyRuntimeRules, RadarSystem/RadarView/RadarTypes, GlobalWarState, BoostConfig, BoostNetRules; выборочно с вызовами: HexSectors, StrategyRuntime, RadarRuntime, GlobalWarModeManager, WarMapGui, тесты Iteration016Tests/StrategicAITests/StringsParityTests/BoostNetRulesTests/Iteration015Tests/MapSelectionInfoTests/StrategyTests.

**blocker/major: не найдено.**

## Находки

1. minor `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:344` + `src/GlobalWar.Core/Radar/RadarSystem.cs:281,337,550` (T43): на ревинде `ResetStepState()` ставит `LastStepTime=NaN`, `SweepDegrees=0`, поэтому в Core на первом шаге после отката `timeRewind=false` (защита мертва), `prevSweep=0`; для режима Sphere `BeamCrossed(0, sweep, bearing)` считает пересечённой дугу 0..sweep. Риск: затухающие/необсвеченные контакты получают `Revealed=true` и свежий снимок до подсветки. Фикс: `float prevSweep = timeRewind || double.IsNaN(observer.LastStepTime) ? sweep : observer.SweepDegrees;`.
2. minor `src/CosmoteerGlobalWar/BoostConfig.cs:142-146` + `ModEntry.cs:113,150-154`: `LoadOrCreate` пишет миграцию через `Save` без try/catch; легаси v0/v1 в read-only/залоченной папке теперь роняет загрузку мода (раньше конфиг грузился в память). Фикс: обернуть `Save` в try/catch, лог `CONFIG migrate save failed`, вернуть мигрированный конфиг.
3. minor `src/CosmoteerGlobalWar/GlobalWarState.cs:166-170,970` (T12): нормализация только при `version < 4`; v4-сейв DevShow из прошлой сборки с `Money != 0` теперь отвергается `ValidateState` и не грузится. Фикс: нормализовать и v4 для DevShow либо явно задокументировать разрыв.
4. minor `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2273` + `StrategySim.cs:1078` (T46): `RecordPlayerAction` бросает `ArgumentOutOfRangeException` из пофреймового `SyncRegistry` до `losses.Add`/`NotifyShipsLost`; сейчас недостижимо (`IsNearLocalPlayerShip`, стена), но при выходе за `eventMaxR` мёртвый корабль не удалится и исключение будет каждый кадр. Фикс: finite-guard/try-catch с `LogOnce`.
5. nit `MapSelectionInfo.cs:216-250,238-250`: ветки владельцев 2..5 после T45 недостижимы для валидных сейвов, но тесты `MapSelectionInfoTests.cs:388-399` и `StrategyOverride_NonCoalitionOwner_IsControlled` их закрепляют.
6. nit `tests/GlobalWar.Tests/Iteration016Tests.cs:203`: ветка `remaining < 0` (MapSelectionInfo.cs:459-481) набором не покрыта.

## Не покрыто тестами

- T22: нет теста `HexSectors.UpdatePlayerVisibility(world, pos, NaN/-1)` -> `ArgumentOutOfRangeException`.
- T46: нет теста `StrategySim.RecordPlayerAction` с NaN/вне мира.
- T54: нет теста `AddEventAt/AddNewsAt(tick)` в CaptureStation/DestroyStation.
- T29: нет теста чистки CoalitionA при `reason=cap/far` в живом runtime (Core-правила покрыты).
- T50: тест не проверяет, что проигравший не получает приказов, и путь через `ConvertToPirates`.

## Проверено мысленно, дефектов нет

(a) T50/T49: проигравший отсекается `IsCapitulated`, победитель собирает только живые пиратские станции, до капитуляции ветка не исполняется; (b) T47: H1-тесты имеют точки/станции, пустой мир с 5 потерями не капитулирует, таймеры сбрасываются; (c) T17: `strategy=null` даёт `BaseHostile`, рантайм-вызовы передают strategy, Own/Neutral/Other по Q25 и O-8; (d) T25: `GridScratch` чистится в `ResetScratch` в начале `Tick`, утечки индексов нет; (e) T27: компаратор тотален (Kind,Id,X,Y,ShipCount,IsCritical,IsPendingPair), без дублей порядок как раньше; (f) T28: `MoveToward` при NaN цели не портит позицию, `ClampToDisk` даёт (0,0); (g) T45 owner `{-1,0,1}` согласован с `ComputeOwner`/`RefreshOwner`/`NormalizeStage6`; (h) `ValidateDelta` `Seq<=BaseSeq` до `StaleSeq` существующие тесты не ломает.
