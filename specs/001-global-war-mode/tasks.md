# Tasks: Этап 3. Каркас режима «Глобальная война»

План: [plan.md](./plan.md). Спека: [spec.md](./spec.md). Отмечать `[x]` только после проверки из плана (факт: лог/тест/скриншот/подтверждение владельца).

> Актуальные правки после ручного теста владельца 25.12.2026: раздел T10 в конце (HUD профиля удалён, размер мира фиксируется в сейве 500/1000/1500 км, загрузка сейвов исправлена через `GlobalWarSimModeManager`, тестов 42, патчей 15); старые пункты T1/T2/T5/T6/T7/T8/T9 с пресетами 1/2/4 млн, 41 тестом, HUD и WorldRadius в настройках считать историей первого прохода.

## T0. Goldfish до реализации
- [x] 3 Goldfish-ревьюера (`opencode-go/hy4-flash`) по плану 25.12.2026: полнота, правда о коде, исполнимость; отчёты получены, blocker/major внесены в plan.md.
- [x] 1 повторный проход свежим Goldfish (`opencode-go/hy4-flash`) по обновлённому плану 25.12.2026: 1 major (RequiresRestart по невалидному черновику) и 3 minor внесены.

## T1. Модель, миграции и запись конфига (шаг 1)
- [x] `src/CosmoteerGlobalWar/GlobalWarState.cs`: `GlobalWarDifficulty`/`GlobalWarPlayMode`, `GlobalWarProfile`, `GlobalWarSaveState`, `GlobalWarStateRules` (дефолты, пресеты 1/2/4 млн, money `Main?100000:0`, валидация, MP-правило), `GlobalWarStateMigrator`, `GlobalWarStateMigrations`, `GlobalWarStateCodec` (schema v1, JSON camelCase + enum строками, диапазон `[1..1]`, `InvalidDataException` на битые/отсутствующие/будущие версии, FNV-1a IntegrityHash).
- [x] `src/CosmoteerGlobalWar/BoostConfig.cs`: `GlobalWarConfigIO.Save` (ValidateAll + верхняя граница радиуса `<= 100_000_000`, temp+move, лог `CONFIG saved`), `Load`, `Clone`.

## T2. Юнит-тесты (шаг 2)
- [x] `tests/GlobalWar.Tests/GlobalWar.Tests.csproj`: link `GlobalWarState.cs`.
- [x] `tests/GlobalWar.Tests/GlobalWarStateTests.cs`: дефолты/Main/Observer/DevShow; roundtrip всех полей и трёх режимов; `schemaVersion` нет/0/-1/99 -> ошибка; битый/отсутствующий профиль; синтетическая миграция 1->2->3; отсутствие шага; MP-правило; валидация радиуса/слотов/денег; IntegrityHash; прод-реестр пуст при v1.
- [x] `tests/GlobalWar.Tests/GlobalWarConfigTests.cs`: Save/Load roundtrip; дефолты без файла; невалидные значения (включая радиус > 100_000_000) -> ошибка; Clone независим.
- [x] `pwsh -File scripts/build.ps1`: 41/41 тестов зелёные, сборка 0 ошибок.

## T3. Строки RU/EN (шаг 3)
- [x] `mod/strings/ru.rules`, `en.rules`: все ключи раздела «Строки RU/EN» плана (форма, режимы, настройки 15 полей + тултипы, HUD, ошибки, подсказки перезапуска); без длинного тире/средней точки/эмодзи; EN-аналоги.
- [x] Сверка: каждый `GlobalWar/...` из кода (кроме динамического префикса `GlobalWar/Settings/`) есть в обоих файлах; 15 меток/тултипов настроек на месте.

## T4. Live-применение конфига и Hotkey (шаг 4)
- [x] `ModEntry.cs`: `ConfigPath`, `ApplyLiveConfig`, `GlobalWarHotkey.TryParse` (не число, `Enum.TryParse<ViKey>`, `Enum.IsDefined`, `Enum.GetName` совпадает с вводом), проверка hotkey при загрузке (иначе `InvalidDataException`).
- [x] `BoostGui.cs`: `ConditionalWeakTable<GameGui, InstalledWidgets>`; `GlobalWarGameModeManager` в условии postfix; `CreateHotkey` без K-fallback; `RefreshHotkey()` (Hotkey + ToolTips + лог `GUI hotkey updated to ...`).
- [ ] Live-применение в игре (BaseMultiplier/Hotkey) - ручной тест владельца (шаг 7.2).

## T5. Init и ModeManager (шаг 5)
- [x] `GlobalWarInit.cs`: `[SerialDerivedType("GlobalWar")]`, `[Serialize]` на КАЖДОМ из трёх полей (`DifficultyIndex`, `WorldRadiusMeters`, `PlayModeIndex`), валидация, MP-запрет не-Main, `CreateGame`.
- [x] `GlobalWarModeManager.cs`: `[SerialDerivedType("GlobalWarMode")]`, `[Serialize] StateJson`, new/generic ctor (`STATE missing` fallback из Init), `WriteTo` (`SyncProfileFromGame` + Serialize), `FinishInitNewGame` (Main/DevShow корабль Model-S, деньги 100000/0; Observer без корабля, деньги 0), `OnGameStarting` (sync + лог), `CreateModeSpecificGui` + HUD профиля, `Update` (sync + HUD), `FillSaveHeaderInfo`, `GetIntegrityHash`, `SyncProfileFromGame`, `ProfileHudText` (без тихого fallback). `GetCurrentGameSettingsTab` НЕ здесь (шаг 6).

## T6. Форма, настройки, иконка, вкладка (шаг 6)
- [x] `Resources/mode_large.png` 196x196 + EmbeddedResource.
- [x] `GlobalWarModeConfigGui.cs`: `[SPGameModeConfig("GlobalWarMode", ...)]`, `LargeIcon`, форма (PlayMode/Difficulty/Seed/WorldSize: пресеты + варианты `SizeAppliedCustomFmt`/`SizeConfigCustomFmt` для применённого/конфигного радиуса, выбор по умолчанию = радиус из конфига (при pending-расхождении с применённым Start заблокирован), блокировка Start при `selected != Limits.WorldRadius`, запись в `globalwar.json` при выборе != применённого/возврате к применённому, подсказки), кнопка «Настройки мода», `CreateGame` (без перезаписи размера).
- [x] `GlobalWarSettingsGui.cs`: панель 15 полей (таблица плана), `GlobalWarSettingsTab` (состояние `_draft`/`_saved` в полях, `CreateSettingsGui` с `Clear` + построение из `_draft`, `HasChanges`/`IsDraftValid`/`RequiresRestart` = `LimitsDifferFromApplied(_saved) || (IsDraftValid && LimitsDifferFromApplied(_draft))`, `ApplySettings`: `if (!HasChanges()) return;`, ошибки -> `OneButtonDialog` без записи, успех -> Save + ApplyLiveConfig(Clone(_draft))), `RevertSettings` перечитывает файл и перестраивает виджеты; `GlobalWarSettingsDialog` (та же логика, `SettingsRestartHint` при валидном черновике/сохранённом конфиге с неприменёнными `Limits.*`, callback в форму).
- [x] `GlobalWarModeManager.GetCurrentGameSettingsTab()` -> `new GlobalWarSettingsTab(this)`.
- [ ] Диалог/форма/вкладка в игре: форма и диалог настроек открываются в профиле владельца без ошибок (скриншоты `D:\Temp\gw_s3_form.png`, `gw_s3_settings.png`; после правок HUD проверен в изолированном профиле `D:\Temp\gw_s3b_newgame.png`); вкладка «Текущая игра» и применение - ручной тест владельца.

## T7. Сборка, краш-прогон агента, ручной тест владельца (шаг 7)
- [x] Агент: игра закрыта, `scripts/build.ps1` (41/41, 0 ошибок), `scripts/install-mod.ps1` (бэкап `settings.rules.bak-globalwar-20261225-202012`).
- [x] Агент: краш-прогон на изолированном профиле (`prepare-test-profile.ps1`, запуск с `--rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`, лог `build\mod\global-war.log`): прогон 20:20 (`D:\Temp\gw_s3_isolated_boot.log`): `CONFIG created defaults`, `PATCHES applied=14 failed=0`, `BOOT ok`; прогон 20:43 после правок по ревью: `CONFIG loaded`, `PATCHES applied=14 failed=0`, `BOOT ok`, нет `INIT ERROR`/исключений; новая война Main 20:44 (`NEWGAME request`, `MODE new`, `NEWGAME spawned ship=D6FEF0DA Model-S`, `GUI installed for GlobalWarGameModeManager`, `MODE START loaded=False`, HUD одной строкой `D:\Temp\gw_s3b_newgame.png`); QuickSave/QuickLoad (`MODE loaded: schemaVersion=1 seed=9875755014074992292 ...`, `MODE START loaded=True`, без `STATE missing/STATE load error`, приватный `[GenericConstructor]`); процесс отвечает; игра закрыта.
- [ ] Владелец (ручной тест, профиль владельца, чеклист 7.2): меню «Новая игра» -> «Глобальная война» (скриншот `D:\Temp\gw_s3_newgame_owner2.png`); новая война Main (лог `NEWGAME request`, `MODE new`, `NEWGAME spawned ship`, `MODE START loaded=False`, HUD); сохранить/выйти/загрузить (`MODE loaded`, `MODE START loaded=True`, без `STATE missing`); Observer (без корабля, деньги 0, save/load Observer); DevShow (`DEV SHOW (skeleton)`, деньги 0).
- [ ] Владелец (ручной тест): настройки live BaseMultiplier 5->6 + Hotkey K->J (файл, `BOOST config ... base=6 ... hotkey=J`, `CONFIG live applied: base=6 ...`, `GUI hotkey updated to J`, `plannedM=6`; вернуть 5/K); невалидный Hotkey `"999"` -> диалог, файл не изменён (числовые `FloatEditField` клампятся по Min/Max).
- [ ] Владелец (ручной тест): WorldRadius в настройках 2 000 000 -> 1 000 000 -> файл -> перезапуск -> `LIMIT config worldRadius=1000000`, `LIMIT patched ... -> 1000000`; вернуть 2 000 000; размер в форме: выбор 4 000 000 блокирует Start и пишет файл, после перезапуска применяется и Start доступен; при pending-размере форма выбирает его (Start заблокирован), кастомный радиус (3 000 000 в файле) показывается как «Из настроек (3 000 000 м)» и не перезаписывается.
- [ ] Владелец (ручной тест): переименовать `globalwar.json` -> запуск -> `CONFIG created defaults` + патчи ok.
- [ ] Владелец (ручной тест): сейв без мода (бэкап `settings.rules` и `Mods\globalwar` в `D:\Temp\stage3-backup\`, убрать мод, загрузка сейва, в `ModsSyncDialog` пропуск без мода, `Misc/LoadGameError`, в `Logs\log *.txt` `Type name 'GlobalWarMode'` и `is not a deserializable subclass of 'Cosmoteer.Modes.GameModeManager'`, восстановить, сейв грузится).
- [ ] Агент: разбор логов после ручного теста (нет `error`/`exception` кроме ожидаемого теста без мода; нет `MODE hud error`/`MODE profile sync error`/`STATE load error`/`CONFIG invalid` кроме намеренного); результаты в `docs/Tech_Mode.md`.

## T8. Документация и память (шаг 8)
- [x] `docs/Tech_Mode.md`: раздел 8 «Результаты проверок 25.12.2026» (сборка, краш-прогон, меню/форма/диалог, новая война, QuickSave/QuickLoad, замечание про изолированный профиль), поведение без мода (ожидаемый текст) и способ проверки настроек.
- [x] `AGENTS.md` (60 строк): состояние, файлы, `StateJson`/schema, тесты 41, проверки/что осталось.
- [x] `README.md`: режим «Глобальная война» и меню настроек упомянуты.
- [x] `memory_store`: `session:2026-12-25-stage3-mode`, `config:globalwar-mode`, обновить `project:cosmoteer-global-war` (после ревью/фиксов).

## T9. Ревью и приёмка (шаг 9)
- [x] Goldfish drift-check (reviewer, `opencode-go/hy4-flash`) по `plan.md`, `tasks.md`, `spec.md`, `roadmap.md` (Этап 3), видению §11 п.16-18 и Приложению A, `AGENTS.md`, `Tech_Mode.md`, диффу и матрице DoD: 2 прохода 25.12.2026 (раунд 1: 1 major HUD-перенос и minor hotkey/доки; раунд 2: blocker/major нет, minor по докам и памяти) - всё внесено.
- [x] Гейт `reviewer` (1214, `opencode-go/deepseek-v4.1-flash`): 2 раунда 25.12.2026. Раунд 1: 3 major (`BoostManager.Configure` не обновлял существующий `Cfg`, `ApplyDraft` передавал `_draft` без клона, `Size*CustomFmt` без форматирования) + minor (загрузка конфига в UI, подсказка вкладки/диалога, pending-радиус `LocalPlayerIndex`, hotkey-списки) - починено. Раунд 2: 2 major (синхронный `OneButtonDialog` из `LoadConfigForUi` в ctor/`RevertSettings` ломал стек диалогов; отложенный показ ошибки) + minor (ошибка сохранения размера, PascalCase ключи в доках, `BoostTimers` до следующего разгона) - починено; отложено: float-точность `FloatEditField`, `RequiresRestart` при pending `Limits.*` в `_saved` (по плану). Сборка 41/41, краш-прогон 20:58/21:00 (включая отложенный диалог при битом конфиге `D:\Temp\gw_s3c_corrupt_form.png`).
- [x] Коммит и push в `main` (`c3a415b`); финальные строки: `goldfish:`, `goldfish-drift:`, `ревью:`, `git:`, `истина:`, `spec-kit:`.

## Отложено / вне этапа
- MP-вход режима (`MPModeConfigGui`) и синхронизация стратегического слоя - Этап 13.
- Генерация мира, фракции, флоты, экономика, бой - Этапы 4-9.
- Вкладка настроек мода в главном меню (TitleScreen) - без патча недоступна; меню есть в форме новой войны и в игровых настройках.
- Наполнение Dev-«шоу» флотами - Этапы 7/12c.
- Влияние сложности на баланс - Этапы 4-9 (сейчас выбор сохраняется в состоянии).

## T10. Правки после ручного теста владельца 25.12.2026
- [x] Краш загрузки: `GlobalWarSimModeManager` (`GlobalWarSim`), `CreateSimMode`, repair legacy `SimMode=None` подменой `SimRoot.<Mode>k__BackingField`; проверено загрузкой нового сейва (21:41) и старого сейва владельца 21:06:40 (21:43, `SIM legacy mode repaired`, без Exception).
- [x] HUD профиля удалён (`_profileLabel`, `UpdateProfileHud`, `ProfileHudText`, `ProfileHudFmt`); скриншот `D:\Temp\gw_fix_newgame.png` без строки профиля.
- [x] Размер мира: пресеты 500 000 / 1 000 000 / 1 500 000 (дефолт 1 000 000), фиксируется в сейве, убран из настроек и `globalwar.json`; runtime `GlobalWarWorld.WorldRadius` через `ldsfld`, `Limits.SetWorldRadius` в new/load, postfix для не-GlobalWar 2 000 000; форма упрощена, `WorldSizeFixedHint`; старый ключ конфига игнорируется. Сборка 21:39/42 теста/15 патчей.
- [x] Дефолты без файла: агент удалил `build\mod\globalwar.json`, запуск дал `CONFIG created defaults` и 15 патчей (пункт 5 владельца).
- [ ] Владелец после установки 21:54: загрузка своих сейвов (Main/Observer/DevShow, старых и новых), три пресета размера в форме, отсутствие HUD профиля, вкладка настроек без WorldRadius. Сейв без мода отдельно не проверялся (владелец: «сейв и так крашится»).
- [x] Документы синхронизированы (`docs/Tech_Mode.md` §9, `AGENTS.md`, `README.md`, `spec.md`, `roadmap.md`, видение §11, `Tech_Base.md`).
