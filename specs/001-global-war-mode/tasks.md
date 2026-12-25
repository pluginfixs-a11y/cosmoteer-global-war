# Tasks: Этап 3. Каркас режима «Глобальная война»

План: [plan.md](./plan.md). Спека: [spec.md](./spec.md). Отмечать `[x]` только после проверки из плана (факт: лог/тест/скриншот/подтверждение владельца).

## T0. Goldfish до реализации
- [x] 3 Goldfish-ревьюера (`opencode-go/hy4-flash`) по плану 25.12.2026: полнота, правда о коде, исполнимость; отчёты получены, blocker/major внесены в plan.md.
- [ ] 1 повторный проход свежим Goldfish (`opencode-go/hy4-flash`) по обновлённому плану (после правок).

## T1. Модель, миграции и запись конфига (шаг 1)
- [ ] `src/CosmoteerGlobalWar/GlobalWarState.cs`: `GlobalWarDifficulty`/`GlobalWarPlayMode`, `GlobalWarProfile`, `GlobalWarSaveState`, `GlobalWarStateRules` (дефолты, пресеты 1/2/4 млн, money `Main?100000:0`, валидация, MP-правило), `GlobalWarStateMigrator`, `GlobalWarStateMigrations`, `GlobalWarStateCodec` (schema v1, JSON camelCase + enum строками, диапазон `[1..1]`, `InvalidDataException` на битые/отсутствующие/будущие версии, FNV-1a IntegrityHash).
- [ ] `src/CosmoteerGlobalWar/BoostConfig.cs`: `GlobalWarConfigIO.Save` (ValidateAll + верхняя граница радиуса `<= 100_000_000`, temp+move, лог `CONFIG saved`), `Load`, `Clone`.

## T2. Юнит-тесты (шаг 2)
- [ ] `tests/GlobalWar.Tests/GlobalWar.Tests.csproj`: link `GlobalWarState.cs`.
- [ ] `tests/GlobalWar.Tests/GlobalWarStateTests.cs`: дефолты/Main/Observer/DevShow; roundtrip всех полей и трёх режимов; `schemaVersion` нет/0/-1/99 -> ошибка; битый/отсутствующий профиль; синтетическая миграция 1->2->3; отсутствие шага; MP-правило; валидация радиуса/слотов/денег; IntegrityHash; прод-реестр пуст при v1.
- [ ] `tests/GlobalWar.Tests/GlobalWarConfigTests.cs`: Save/Load roundtrip; дефолты без файла; невалидные значения (включая радиус > 100_000_000) -> ошибка; Clone независим.
- [ ] `pwsh -File scripts/build.ps1`: все тесты зелёные, сборка 0 ошибок.

## T3. Строки RU/EN (шаг 3)
- [ ] `mod/strings/ru.rules`, `en.rules`: все ключи раздела «Строки RU/EN» плана (форма, режимы, настройки 15 полей + тултипы, HUD, ошибки, подсказки перезапуска); без длинного тире/средней точки/эмодзи; EN-аналоги.
- [ ] Сверка: каждый `GlobalWar/...` из кода есть в обоих файлах.

## T4. Live-применение конфига и Hotkey (шаг 4)
- [ ] `ModEntry.cs`: `ConfigPath`, `ApplyLiveConfig`, `GlobalWarHotkey.TryParse` (не число, `Enum.TryParse<ViKey>` + `Enum.IsDefined`), проверка hotkey при загрузке (иначе `InvalidDataException`).
- [ ] `BoostGui.cs`: `ConditionalWeakTable<GameGui, InstalledWidgets>`; `GlobalWarGameModeManager` в условии postfix; `CreateHotkey` без K-fallback; `RefreshHotkey()` (Hotkey + ToolTips + лог `GUI hotkey updated to ...`).

## T5. Init и ModeManager (шаг 5)
- [ ] `GlobalWarInit.cs`: `[SerialDerivedType("GlobalWar")]`, `[Serialize]` на КАЖДОМ из трёх полей (`DifficultyIndex`, `WorldRadiusMeters`, `PlayModeIndex`), валидация, MP-запрет не-Main, `CreateGame`.
- [ ] `GlobalWarModeManager.cs`: `[SerialDerivedType("GlobalWarMode")]`, `[Serialize] StateJson`, new/generic ctor (`STATE missing` fallback из Init), `WriteTo` (`SyncProfileFromGame` + Serialize), `FinishInitNewGame` (Main/DevShow корабль Model-S, деньги 100000/0; Observer без корабля, деньги 0), `OnGameStarting` (sync + лог), `CreateModeSpecificGui` + HUD профиля, `Update` (sync + HUD), `FillSaveHeaderInfo`, `GetIntegrityHash`, `SyncProfileFromGame`, `ProfileHudText` (без тихого fallback). `GetCurrentGameSettingsTab` НЕ здесь (шаг 6).

## T6. Форма, настройки, иконка, вкладка (шаг 6)
- [ ] `Resources/mode_large.png` 196x196 + EmbeddedResource.
- [ ] `GlobalWarModeConfigGui.cs`: `[SPGameModeConfig("GlobalWarMode", ...)]`, `LargeIcon`, форма (PlayMode/Difficulty/Seed/WorldSize: пресеты + варианты `SizeAppliedCustomFmt`/`SizeConfigCustomFmt` для применённого/конфигного радиуса, выбор по умолчанию = применённый радиус, блокировка Start при `selected != Limits.WorldRadius`, запись в `globalwar.json` при выборе != применённого/возврате к применённому, подсказки), кнопка «Настройки мода», `CreateGame` (без перезаписи размера).
- [ ] `GlobalWarSettingsGui.cs`: панель 15 полей (таблица плана), `GlobalWarSettingsTab` (состояние `_draft`/`_saved` в полях, `CreateSettingsGui` с `Clear` + построение из `_draft`, `HasChanges`/`IsDraftValid`/`RequiresRestart` = `LimitsDifferFromApplied(_saved) || (IsDraftValid && LimitsDifferFromApplied(_draft))`, `ApplySettings`: `if (!HasChanges()) return;`, ошибки -> `OneButtonDialog` без записи, успех -> Save + ApplyLiveConfig), `RevertSettings` перечитывает файл и перестраивает виджеты; `GlobalWarSettingsDialog` (та же логика, `SettingsRestartHint` при валидном черновике/сохранённом конфиге с неприменёнными `Limits.*`, callback в форму).
- [ ] `GlobalWarModeManager.GetCurrentGameSettingsTab()` -> `new GlobalWarSettingsTab(this)`.

## T7. Сборка, краш-прогон агента, ручной тест владельца (шаг 7)
- [ ] Агент: закрыть игру, `scripts/build.ps1`, `scripts/install-mod.ps1`.
- [ ] Агент: краш-прогон на изолированном профиле (`prepare-test-profile.ps1`, запуск `Cosmoteer.exe --rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`, лог `build\mod\global-war.log`): `BOOT ok`, `PATCHES applied=14 failed=0`, нет `INIT ERROR`/исключений; закрыть игру.
- [ ] Владелец (ручной тест, профиль владельца, чеклист 7.2): меню «Новая игра» -> «Глобальная война» (скриншот); новая война Main (лог `NEWGAME request`, `MODE new`, `NEWGAME spawned ship`, `MODE START loaded=False`, HUD); сохранить/выйти/загрузить (`MODE loaded`, `MODE START loaded=True`, без `STATE missing`); Observer (без корабля, деньги 0, save/load Observer); DevShow (`DEV SHOW (skeleton)`, деньги 0).
- [ ] Владелец (ручной тест): настройки live BaseMultiplier 5->6 + Hotkey K->J (файл, `BOOST config ... base=6 ... hotkey=J`, `GUI hotkey updated to J`, `plannedM=6`; вернуть 5/K); невалидные настройки -> диалог, файл не изменён.
- [ ] Владелец (ручной тест): WorldRadius в настройках 2 000 000 -> 1 000 000 -> файл -> перезапуск -> `LIMIT config worldRadius=1000000`, `LIMIT patched ... -> 1000000`; вернуть 2 000 000; размер в форме: выбор 4 000 000 блокирует Start и пишет файл, после перезапуска применяется и Start доступен; кастомный радиус (3 000 000 в файле) показывается как «Из настроек (3 000 000 м)» и не перезаписывается.
- [ ] Владелец (ручной тест): переименовать `globalwar.json` -> запуск -> `CONFIG created defaults` + патчи ok.
- [ ] Владелец (ручной тест): сейв без мода (бэкап `settings.rules` и `Mods\globalwar` в `D:\Temp\stage3-backup\`, убрать мод, загрузка сейва, в `ModsSyncDialog` пропуск без мода, `Misc/LoadGameError`, в `Logs\log *.txt` `Type name 'GlobalWarMode'` и `is not a deserializable subclass of 'Cosmoteer.Modes.GameModeManager'`, восстановить, сейв грузится).
- [ ] Агент: разбор логов после ручного теста (нет `error`/`exception` кроме ожидаемого теста без мода; нет `MODE hud error`/`MODE profile sync error`/`STATE load error`/`CONFIG invalid` кроме намеренного); результаты в `docs/Tech_Mode.md`.

## T8. Документация и память (шаг 8)
- [ ] `docs/Tech_Mode.md`: результаты проверок, поведение без мода (точный текст), диапазон схемы `[1..1]`, способ проверки настроек; исправить перечень `Halfling.Gui` vs `Cosmoteer.Gui` и точный текст ошибки загрузки без мода.
- [ ] `AGENTS.md` (≤60 строк): состояние, файлы, `StateJson`/schema, тесты, проверки/что не проверено, ссылки.
- [ ] `README.md`: коротко упомянуть режим (если уместно).
- [ ] `memory_store`: `session:2026-12-25-stage3-mode`, `config:globalwar-mode`, обновить `project:cosmoteer-global-war`.

## T9. Ревью и приёмка (шаг 9)
- [ ] Goldfish drift-check (reviewer, `opencode-go/hy4-flash`) по `plan.md`, `tasks.md`, `spec.md`, `roadmap.md` (Этап 3), видению §11 п.16-18 и Приложению A, `AGENTS.md`, `Tech_Mode.md`, диффу и матрице DoD.
- [ ] Гейт `reviewer` (1214, `opencode-go/deepseek-v4.1-flash`); blocker/major починены, minor в отчёт.
- [ ] Коммит и push в `main`; финальные строки: `goldfish:`, `goldfish-drift:`, `ревью:`, `git:`, `истина:`, `spec-kit:`.

## Отложено / вне этапа
- MP-вход режима (`MPModeConfigGui`) и синхронизация стратегического слоя — Этап 13.
- Генерация мира, фракции, флоты, экономика, бой — Этапы 4-9.
- Вкладка настроек мода в главном меню (TitleScreen) — без патча недоступна; меню есть в форме новой войны и в игровых настройках.
- Наполнение Dev-«шоу» флотами — Этапы 7/12c.
- Влияние сложности на баланс — Этапы 4-9 (сейчас выбор сохраняется в состоянии).
