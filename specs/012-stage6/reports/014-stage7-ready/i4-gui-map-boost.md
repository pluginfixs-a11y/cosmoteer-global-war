# I4 (iceman): GUI карты войны, буст-GUI и настройки — готовность к этапу 7

Модель: `opencode-go/iceman-contributor-free`, read-only (файл записан основным агентом из ответа). HEAD `c558c7b`.

## Находки

- [major] Карта/инспектор умеют владение/контроль только A/B (0/1). `WarMapGui.AddSector` считает контролируемыми только owner 0/1, иначе классифицирует по `ControlA/ControlB` и красит non-0 как красный (`src/CosmoteerGlobalWar/Gui/WarMapGui.cs:2014-2077`). `MapSelectionInfo.StrategyControl/ClassifyStrategySector/BuildSectorInfo` тоже только A/B (`src/GlobalWar.Core/World/MapSelectionInfo.cs:202-245,307-340`). На этапе 7 фракции 2–5 будут отображаться неверно (нейтрал/контест/не тот цвет), контроль-шары их не покажут.
- [minor] GUI настроек не показывает Radar, хотя конфиг его хранит/валидирует/мигрирует (`src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:46-147`, `src/CosmoteerGlobalWar/BoostConfig.cs:18-25,73-124,145-185`). Исправить плохой radar hotkey/значение из UI нельзя.
- [minor] Обновление инспектора обнуляет `_inspectorDirty` до `RebuildInspector()` и чистит детей внутри; при исключении форматирования события инспектор может остаться пустым до следующего dirty (`src/CosmoteerGlobalWar/Gui/WarMapGui.cs:552-561,1290-1354`, `src/GlobalWar.Core/Strategy/StrategyEventText.cs:38-76`).

## Проверено как ок

- Приказы/выбор/маршрут: RMB-заказ идёт через `MPEnqueueCommandsInput` с `AllowMPInput`, цель/маршрут валидируются (`WarMapGui.cs:773-985,1106-1151`; `MapOrder.cs:18-72`).
- Буст-GUI ставится и для `GlobalWarGameModeManager` (`BoostGui.cs:43-75`).

## Не проверено

Наличие строк локализации (`GlobalWar/WarMap/*`) в ресурсах; реальный рантайм, сборка, тесты, SimHarness; изменения core-модели этапа 7.
