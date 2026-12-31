# WarMapGui bughunt (7.6 prewave, база b696ce8)

Область: `src/CosmoteerGlobalWar/Gui/WarMapGui.cs`, `WarMapPatches.cs`, `GlobalWarHotkey.cs`, Core `MapCamera/MapHitTest/MapSelectionInfo/MapDescription/MapOrder/MapLabelLayout/StrategyEventText.cs`.
Проверено: чтение кода b696ce8 (`git show b696ce8:<path>`), grep по UI-строкам/паттернам, сверка `specs/019-stage7/bughunt-7.5/audit.md` и `bughunt-7.5/reports/INDEX.md` (дубликатов нет), сравнение ключей `mod/strings/en.rules` vs `ru.rules` (WarMap-блок 95/95, паритет имён есть).
Не проверял: запуск игры/тестов, визуальный скриншот, реальный парсер `.rules` на поведение дублей (помечено гипотеза где нужно).

## Находки

[minor] [mod/strings/ru.rules:91,215] — дубли `FactionNeutral` с разным текстом (`"Нейтралитет"` на 91 и `"Нейтрал"` на 215; в en.rules оба `"Neutral"` на 91/215) → игрок может увидеть непоследовательное имя нейтральной фракции (какое значение победит зависит от парсера) → оставить одно каноническое значение в RU/EN и убрать дубль → риск низкий (только строка) → проверка: код/данные (`git show b696ce8:mod/strings/ru.rules`), поведение парсера — гипотеза.

[minor] [mod/strings/en.rules:132,195; mod/strings/ru.rules:132,195] — дубль ключа `UnitKm` в обоих локалях (одно и то же значение) → слоп/риск рассинхрона при будущем правке одной копии → удалить лишнюю строку в обоих файлах → риск низкий → проверка: код/данные.

[minor] [src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1509-1525] — `AddInspectorEvents()` безусловно добавляет метку для `FormatStrategyEvent()`; сам `FormatStrategyEvent()` при ошибке форматирования возвращает `""` (1539-1542) → в блоке «Сводка» появляется пустая строка вместо скрытия битого события (против intent T74 "не показывается ... пустая строка + лог") → `var text = FormatStrategyEvent(strategy.Events[i]); if (text.Length > 0) AddInspectorLabel(text, 15, TextMain);` → риск низкий → проверка: код.

[minor] [src/CosmoteerGlobalWar/Gui/WarMapGui.cs:618-624] — `OnBeforeFrameInput()` делает `return` при `GetWorld() == null` до обработки закрытия карты (ToggleMap 706-713, клик по кнопке карты 714-720, Esc/ClearSelection 722-733) → в деградировавшем состоянии (мир/режим недоступен) клавиатурное закрытие карты не сработает, остаётся только кнопка Close виджета → перенести обработку Close/ToggleMap выше раннего `return` или разрешить закрытие при `world == null` → риск низкий (затрагивает только редкий null-путь) → проверка: код; реальный сценарий — гипотеза.

[quickwin] [src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1559-1601] — `FormatDescription()` ловит только `FormatException` (1594-1600), но резолв аргумента через `L()` (1589-1592 вызов внутри метода) вызывает `Strings.GetText()` (1617-1620), который может бросить не-`FormatException` при отсутствующем ключе → исключение ломает `RebuildInspector()`, внешний catch логирует один раз и оставляет инспектор в dirty/retry-состоянии вместо пустой строки → ловить `Exception` (или `FormatException` + отсутствие ключа) и возвращать `""` как уже сделано для format error → риск низкий → проверка: код; отсутствие ключа сейчас не воспроизводится (паритет 95/95).

## Итог
- blocker: 0
- major: 0
- minor: 4
- quickwin: 1
- nit: 0

Самопроверка reviewer (opencode-go/iceman-contributor-free, ses_d36413888ffe6hsZ2bzWebcCTF): confirm 4/4 по b696ce8; ложных срабатываний не найдено. Уточнение: вызов `L()` в FormatDescription на 1589-1592, определение `L()`/`Strings.GetText()` на 1617-1620.
