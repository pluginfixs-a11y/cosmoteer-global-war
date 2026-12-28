# Итерация 016, quickwins GUI / строки / тесты / доки (hy4-15, read-only)

Проверено по исходникам без сборки и запуска игры. Паритет строк: `ru.rules`/`en.rules` 210/210 ключей в блоках (плюс `__Name`, `__DebugOnly`, всего 212 строк с `=`), `{N}` совпадают, 144 литеральных ключа из `src/` присутствуют, эмодзи / U+2014 / U+00B7 нет. Blocker/major в этой области не найдено.

## 1. minor, `src/CosmoteerGlobalWar/Radar/RadarGui.cs:231-335`, `Radar/RadarRuntime.cs:372`
Сценарий: клик по кнопке режима/пассива радара или по контакту не помечает `game.Gui.Reacted`, поэтому в тот же кадр движок обрабатывает клик и как мировой ввод (выбор/приказ). Риск: случайный выбор корабля/приказ под панелью радара при переключении режима.
Набросок фикса и риск: перенести обработку мыши из `RadarRuntime.Update` (фаза `Mode.Update`, после `GameRoot.Input`) в подписку `((IFrameEvents)game.Gui).AfterFrameInput` в `RadarGui.Install`, при обработанном клике ставить `game.Gui.Reacted = true` (private setter доступен через `<Publicize Include="Cosmoteer;HalflingCore" />` в `CosmoteerGlobalWar.csproj:21`); ~5 строк, риск средний (смена фазы ввода, нужен смоук кликов/хоткеев). Просто добавить `Reacted = true` в `TickInput` НЕЛЬЗЯ: `GameRoot.Input` уже отработал, а `BeforeFrameInput` перезаписывается `GuiRoot.cs:662`.
Проверено: `D:\Temp\decomp\cosmoteer\Cosmoteer.Game\GameRoot.cs:1568-1582`, `Cosmoteer.Game.Gui\GameGui.cs:802-814`, `D:\Temp\decomp\halfling\Halfling.Gui\GuiRoot.cs:210,645-663`, `Halfling.Gui.Components.Hierarchy\IFrameEvents.cs:43`, `RadarGui.cs:239`.

## 2. minor, `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:166-191,234`
Сценарий: при битом `globalwar.json` диалог настроек показывает игроку сырую английскую строку `CONFIG load error (...): <Exception>: <message>` через `SettingsInvalidFmt`. Если в `ex.Message` есть `{`/`}`, `Strings.FormatText` (`Strings.cs:175-186`) глотает `FormatException` и показывает шаблон с неразрешённым `{0}`. Риск: нарушение правила «без сырых английских строк в GUI» (отложено с 013) и битый текст ошибки.
Набросок фикса и риск: добавить пару `GlobalWar/SettingsLoadError` в `ru.rules`/`en.rules`, в `LoadConfigForUi` передавать в `error` только локализованное сообщение без аргументов, полный `ex` оставлять в `ModEntry.Log`; 2 строки + 2 ключа, риск минимальный.
Проверено: `GlobalWarSettingsGui.cs:173-190,242-249`, `mod/strings/{ru,en}.rules:44-48` (есть `SettingsApplyError`, нет `SettingsLoadError`), `D:\Temp\decomp\cosmoteer\Cosmoteer.Localization\Strings.cs:175-186`.

## 3. minor, `src/CosmoteerGlobalWar/BoostGui.cs:58-82,115-141`
Сценарий: тултип кнопки разгона строится из текущего языка при `Install` и обновляется только в `RefreshHotkey()` (при применении конфига); при смене RU/EN в настройках во время игры текст тултипа остаётся на старом языке (отложено с 013). Риск: смешанный язык HUD.
Набросок фикса и риск: один раз в `BoostGui.Patch` подписаться на `Strings.LanguageLoaded` и вызывать `RefreshHotkey()`; ~3 строки, риск минимальный (только пересборка тултипа, статический подписчик без утечки).
Проверено: `BoostGui.cs:115-141,160-168`, `D:\Temp\decomp\cosmoteer\Cosmoteer.Localization\Strings.cs:68,312`.

## 4. minor, `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:206,1353-1514`
Сценарий: подписи инспектора строятся через `new SimpleTextProvider(text, null)` и пересобираются только по `_inspectorDirty` (выбор, событие, смена strategy hash). При смене языка с открытой (пауза) картой войны текст инспектора остаётся на старом языке. Риск: смешанный язык инспектора при 1280x720/EN-проверке.
Набросок фикса и риск: подписаться на `Strings.LanguageLoaded` в конструкторе (`_inspectorDirty = true; _inspectorUrgent = true; PreloadLabelGlyphs();`), отписаться в `PoppedDelayed`; ~5 строк, риск минимальный. Слой карты уже обновляется по `CurrentLanguageId()` в `CacheKey` (`:1583-1586`).
Проверено: `WarMapGui.cs:206-234,590-628,1405-1407,1530-1533,1583-1586`.

## 5. quickwin (тест), `tests/GlobalWar.Tests/WarTests.cs:347-378`
Сценарий: тест строк проверяет лишь 11 ключей этапа 6 и шаблоны событий, не проверяя полный паритет ru/en и `{N}`. Риск: будущая рассинхронизация ключей даст сырой ключ в HUD или `FormatException`.
Набросок фикса и риск: добавить ~15 строк: разобрать оба файла в полные точечные ключи, сравнить множества, сравнить `{N}` попарно, проверить отсутствие эмодзи / U+00B7 / U+2014; риск нулевой (только тест).
Проверено: текущее состояние 210/210 ключей в блоках, плейсхолдеры совпадают, слоп-символов нет.

## 6. quickwin (guard), `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1446-1499`, `Radar/RadarGui.cs:347-357`
Сценарий: при битом шаблоне `FormatStrategyEvent` возвращает сырое имя enum (`StationCaptured`), `FormatDescription` возвращает шаблон с `{0}`, `RadarGui.T` возвращает сырой ключ `GlobalWar/...`. Риск: сырой английский/ключ в RU-интерфейсе при ошибке формата.
Набросок фикса и риск: возвращать пустую строку или локализованный `EventsEmpty`, детали оставлять в `ModEntry.LogOnce`; по 1 строке на точку, риск минимальный (диагностика остаётся в логе).
Проверено: `WarMapGui.cs:1457-1461,1491-1498`, `RadarGui.cs:347-357`.

## 7. nit (логи), `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:773-794`
Сценарий: `UpdateHeadingLog` пишет 2 строки в `global-war.log` каждую 0,5 с всё время, пока открыта карта войны, включая паузу. Риск: раздувание лога и шум при поиске ошибок.
Набросок фикса и риск: гейтить запись по `WorldPerfProbe.IsActive("map-open")` (метод уже есть, `WorldPerfProbe.cs:41`) либо поднять интервал до 2 с; 1 строка, риск минимальный (текущие улики использовали эти логи, поэтому гейт безопаснее удаления).
Проверено: `WarMapGui.cs:53,664,773-794`, `WorldPerfProbe.cs:41-51,67-118`.

## 8. nit (доки), `README.md:3-15`, `docs/Tech_Base.md:5`
Сценарий: README описывает только этап 4 («модель радаров/антирадара», «флоты, конвои и новости на карте ещё не добавлены», хотя сводка 4 событий в инспекторе уже есть); `docs/Tech_Base.md:5` упоминает несуществующий ключ `SettingsApplyErrorFmt` (реально `SettingsInvalidFmt` / `SettingsApplyError`). Риск: неверная картина объёма этапов 1-6 и имени ключа у читателя/ревьюера. Счётчик «198/198» против 210 актуальных ключей отдельно поднят в `hy4-17-docs-vs-code.md:13`.
Набросок фикса и риск: обновить README разделами 5/5.5/6 и списком `Tech_*.md`, поправить имя ключа на `SettingsInvalidFmt`; риск нулевой (проза, без кода).
Проверено: `README.md:1-39`, `docs/Tech_Base.md:5`, `mod/strings/{ru,en}.rules`, `WarMapGui.cs:1429-1444`.

Самопроверка: запущен 1 read-only `reviewer` с абсолютными путями и этим выводом; 6 пунктов подтверждены, в подсчёте ключей уточнено определение (210 ключей в блоках + `__Name`/`__DebugOnly`, то есть 211 проименованных записей, а не 211 ключей блоков), расхождений по существу нет. Поведение `AfterFrameInput` в рантайме не проверялось (только декомпиляция `GuiRoot.cs:641-667`, `GameRoot.cs:1568-1584`); сборка/тесты/игра не запускались.
