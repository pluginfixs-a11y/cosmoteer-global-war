# Аудит: локализация, тексты, мёртвый код, тесты (GlobalWar)

Проверено: `mod/strings/en.rules` + `ru.rules` (184/184 ключа `GlobalWar/*`, паритет 1:1), все статические литералы `GlobalWar/*` в `src` (79) присутствуют в обоих словарях; динамические ключи тоже резолвятся (`Settings/<Name>[Tip]` 12×2, `WarMap/Event*` 6 видов, `Faction0-3/Neutral`, `Kind*/BodyKind*/Status*/Class*/Planet*/Ore*/Desc*` через `MapSelectionInfo`/`MapDescription`). Плейсхолдеры `{n}` совпадают (0 расхождений). Запрещённые символы U+2014/U+00B7/emoji в обоих `.rules`: не найдены. `RadarDevHooks`/`radar-dev`/`dev geo`/`TEMP`/TODO/FIXME/HACK в `src`: не найдены.

## Находки
- low | `mod/strings/ru.rules:44` | `SettingsTitle = "Настройки «Глобальной войны»"` содержит кавычки-ёлочки `«»` (не запрещённый символ, но другой стиль, чем остальной UI); не баг. | Оставить или унифицировать со стилем проекта.
- low | `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:154,184,197` | Ошибки настроек показывают игроку сырой `message`/`ex.Message` (`SettingsInvalidFmt`), возможна утечка английского текста исключения. | Маппить известные ошибки на ключи; для неизвестных показывать короткий локализованный fallback + лог.
- low | `mod/strings/ru.rules:40` | `ModeNameDevShow = "Dev-шоу"` / подсказка с «Dev-шоу» - смешение латиницы и кириллицы (не сырой ключ, но заметно). | Решение владельца: оставить как имя режима или русифицировать.

## Мёртвый код/хуки
- medium | `src/CosmoteerGlobalWar/World/WorldPerfProbe.cs:10` | Класс `WorldPerfProbe` (101 строка) не имеет ссылок в `src` (ни вызовов `Begin/Tick/Cancel`, ни упоминаний типа). | Удалить файл или подключить к реальному профилированию с явным флагом.
- medium | `src/CosmoteerGlobalWar/BoostNetwork.cs:67` | `BoostNetwork.RequestToggle` не вызывается нигде в `src`; `MPBoostInput` при этом разрешён патчем (`BoostPatches.cs:29,197`) - MP-отправка буста мёртвая. | Либо вызвать `RequestToggle` из GUI/хоткея в MP, либо удалить неиспользуемый sender (оставив тип, если нужен контракт).
- info | `src/CosmoteerGlobalWar/Strategy/StrategyNetwork.cs:1` | Имя файла `StrategyNetwork.cs`, а тип внутри `MPStrategyInputV1` (не dead code, но рассинхрон имени). | Переименовать файл в `MPStrategyInputV1.cs` или дать типу имя файла.
- info | `src/CosmoteerGlobalWar/BoostMath.cs:178`, `src/CosmoteerGlobalWar/Radar/RadarGui.cs:194,1436`, `src/GlobalWar.Core/Radar/RadarSystem.cs:241` | Комментарии `//` похожи на код по форме, но по содержанию пояснительные (формула/guard/геометрия/тайминг) - не закомментированные блоки. | Нет действия.

## Пробелы тестов
- high | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:608,684,745` | Нет тестов на `AdoptExisting`/`SyncRegistry`/`IsJunkShip`: junk не должен усыновляться, `SyncRegistry` должен помечать tagged-junk как потерянный (`reason=junk`) и чистить stale-теги. Логика game-side, текущий тест-проект (`GlobalWar.Tests`) ссылается только на Core + link BoostConfig/BoostMath/GlobalWarState. | Вынести чистое решение (adopt/stale/junk классификация по входным флагам) в Core/adapter helper и покрыть юнит-тестами; или добавить отдельный тестовый хост с фейками.
- high | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs` (StateBytes/материализация) | Нет теста roundtrip материализации/дематериализации: gzip+base64 `StateBytes` v2, очистка после материализации, retention 100 км/лимит 2 МБ. Core JSON roundtrip есть (`StrategyTests.cs:277`), но не покрывает байтовое состояние корабля. | Добавить тест на encode/decode StateBytes (версия 2 и чтение v1), порог размера/retention на чистых данных.
- medium | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1210` | `FormatStrategyEvent` не покрыт тестами на все 6 `StrategyEventKind` (BattleResolved, BattlePendingReal, FleetDestroyed, ConvoyRaided, ShipLost, StationResupplied) и на битый `Summary` (`winner/lostA/lostB`). Формат/аргументы строк проверены статически, runtime-форматирование нет. | Вынести форматирование в чистую функцию (Core/utility) и добавить тесты на 6 видов + отсутствующие/некорректные поля summary.
- medium | `src/GlobalWar.Core/World/MapSelectionInfo.cs:82` | `FactionKey` для 2/3 есть в коде, но прямого теста нет (в `MapSelectionInfoTests.cs` совпадений нет). | Добавить тест на FactionKey 0..3 и neutral/unknown.
- medium | `src/GlobalWar.Core/Strategy/StrategySim.cs` / `StrategyTests.cs` | Нет прямых тестов на `StationResupplied` событие, `NotifyShipLost` очистку pending-пар, zero-strength guard, дедуп планера, сброс `_tickAccumulator` при откате времени (всё упомянуто в 007c заметках). | Добавить регрессионные тесты на эти 5 кейсов в `StrategyTests`.
- low | `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:154-201` | Валидация/ошибки настроек GUI не покрыты тестами (кроме части config-логики в `GlobalWarConfigTests`); пути invalid hotkey/parse error только косвенно. | Покрыть `TryParseHotkey`/валидацию диапазонов через выделенный чистый валидатор.

## Quick wins
- Удалить `WorldPerfProbe.cs` или пометить как осознанно отключённый инструмент (сейчас мёртвый код).
- Решить судьбу `BoostNetwork.RequestToggle` (вызвать в MP-пути или удалить sender).
- Добавить 2 маленьких теста: `MapSelectionInfo.FactionKey` (0-3/neutral) и `FormatStrategyEvent`-эквивалент для 6 kinds после выноса в чистую функцию.
- Добавить регрессионный тест StrategySim на `StationResupplied` + `NotifyShipLost` очистку пар (Core, без игры).
- Для `SettingsInvalidFmt` заменить сырой `ex.Message` на локализованный fallback + лог деталей.
