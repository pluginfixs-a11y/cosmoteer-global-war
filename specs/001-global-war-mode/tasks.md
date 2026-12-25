# Tasks: Этап 3. Каркас режима «Глобальная война»

План: [plan.md](./plan.md). Спека: [spec.md](./spec.md). Отмечать `[x]` только после проверки из плана.

## T1. Чистая модель состояния (шаг 1 плана)
- [ ] `src/CosmoteerGlobalWar/GlobalWarState.cs`: enum-ы `GlobalWarDifficulty`/`GlobalWarPlayMode`, `GlobalWarProfile`, `GlobalWarSaveState`, `GlobalWarStateRules`, `GlobalWarStateMigrator`, `GlobalWarStateMigrations`, `GlobalWarStateCodec` (schema v1, JSON camelCase + enum строками, валидация, FNV-1a IntegrityHash, `CreateNew`).

## T2. Тесты состояния и конфига (шаг 2)
- [ ] `tests/GlobalWar.Tests/GlobalWar.Tests.csproj`: `<Compile Include="..\..\src\CosmoteerGlobalWar\GlobalWarState.cs" Link="GlobalWarState.cs" />`.
- [ ] `tests/GlobalWar.Tests/GlobalWarStateTests.cs`: новая игра/дефолты, roundtrip, будущая версия, битые/отсутствующие поля, миграция v1->v2->v3 синтетическими шагами, отсутствие шага, MP-правило, валидация, IntegrityHash.
- [ ] `tests/GlobalWar.Tests/GlobalWarConfigTests.cs`: `GlobalWarConfigIO.Save`/`LoadOrCreate` roundtrip, дефолты без файла, невалидные значения.

## T3. Конфиг и live-применение (шаг 3)
- [ ] `BoostConfig.cs`: `GlobalWarConfigIO.Save` (валидация, temp+move, лог), `Load`.
- [ ] `ModEntry.cs`: `ConfigPath`, `ApplyLiveConfig` (BoostManager.Configure + BoostGui.RefreshHotkey + лог).
- [ ] `BoostGui.cs`: установка HUD для `GlobalWarGameModeManager`, `InstalledWidgets`, `RefreshHotkey()` (кнопка + тултипы + лог), fallback K.

## T4. Режим и состояние в сейве (шаг 4)
- [ ] `GlobalWarInit.cs`: `[SerialDerivedType("GlobalWar")]`, поля difficulty/worldRadius/playMode, валидация, MP-запрет не-Main, `CreateGame`.
- [ ] `GlobalWarModeManager.cs`: `[SerialDerivedType("GlobalWarMode")]`, `StateJson` `[Serialize]`, new/generic ctor, `WriteTo`, `FinishInitNewGame` (Main/DevShow корабль Model-S, Observer без корабля), `OnGameStarting`, `CreateModeSpecificGui` + HUD профиля, `Update`, `FillSaveHeaderInfo`, `GetIntegrityHash`, `GetCurrentGameSettingsTab`.

## T5. Форма новой войны, настройки, иконка (шаг 5)
- [ ] `Resources/mode_large.png` 196x196 + EmbeddedResource в csproj.
- [ ] `GlobalWarModeConfigGui.cs`: `[SPGameModeConfig("GlobalWarMode", ...)]`, `LargeIcon`, поля Сид/Сложность/Размер/Режим, кнопка «Настройки мода», `CreateGame` (запись размера в конфиг при отличии от применённого + лог).
- [ ] `GlobalWarSettingsGui.cs`: панель всех полей `GlobalWarConfig` (секции live/restart), валидация, `GlobalWarSettingsTab` (`GetCurrentGameSettingsTab`), `GlobalWarSettingsDialog` (из формы новой войны).

## T6. Строки RU/EN (шаг 6)
- [ ] `mod/strings/ru.rules`, `en.rules`: все ключи `GlobalWar/...` (режим, форма, настройки, подсказки, HUD, ошибки); без длинного тире/средней точки/эмодзи.
- [ ] Сверка ключей `GlobalWar/` в коде с обоими файлами.

## T7. Сборка и проверки в игре (шаг 7)
- [ ] Закрыть игру, `scripts/build.ps1` (тесты + сборка), `scripts/install-mod.ps1`.
- [ ] Запуск: `PATCHES applied=14 failed=0`, `BOOT ok`, `GUI installed`; меню «Новая игра» -> кнопка «Глобальная война» (скриншот).
- [ ] Новая война (Main, фиксированный сид): лог `NEWGAME request`, `MODE new`, `NEWGAME spawned ship`, `MODE START loaded=False`, HUD профиля; скриншот.
- [ ] Сохранить, выйти, перезапустить, загрузить: `MODE loaded`, `MODE START loaded=True`, профиль/корабль на месте; скриншот.
- [ ] Наблюдатель: `OBSERVER mode: no player ship`; Dev-шоу: `DEV SHOW (skeleton)`; без ошибок.
- [ ] Настройки live: BaseMultiplier 5->6, Hotkey K->J: файл + лог `BOOST config ... base=6 ... hotkey=J`, `GUI hotkey updated to J`, `plannedM=6`; вернуть 5/K.
- [ ] Настройки WorldRadius: 1 000 000 -> файл -> перезапуск -> `LIMIT config worldRadius=1000000`, `LIMIT patched ... -> 1000000`; вернуть 2 000 000 и перезапустить.
- [ ] Дефолты без файла: переименовать `globalwar.json` -> запуск -> `CONFIG created defaults` + патчи ok.
- [ ] Сейв без мода: отключить мод, загрузить сейв -> `Misc/LoadGameError` + `DeserializeException` про `GlobalWarMode` в `Logs\log *.txt`; восстановить мод/`settings.rules`, убедиться, что сейв грузится.
- [ ] Логи без `error`/`exception` (кроме ожидаемого теста без мода), нет `MODE hud error`/`STATE load error`.

## T8. Документация и память (шаг 8)
- [ ] `docs/Tech_Mode.md`: результаты проверок, поведение без мода, диапазон версий схемы, способ проверки настроек.
- [ ] `AGENTS.md` (≤60 строк): состояние, файлы, `StateJson`/schema, тесты, что не проверено.
- [ ] `README.md`: короткое упоминание режима (если уместно).
- [ ] `memory_store`: сессия этапа 3 + `config:globalwar-mode` + обновление `project:cosmoteer-global-war`.

## T9. Ревью и приёмка (шаг 9)
- [ ] Goldfish drift-check (reviewer, `opencode-go/hy4-flash`) по `plan.md`/`tasks.md` и диффу.
- [ ] Гейт `reviewer` (1214, `opencode-go/deepseek-v4.1-flash`); blocker/major починены, minor в отчёт.
- [ ] Коммит и push в `main`; финальные строки отчёта: `goldfish:`, `goldfish-drift:`, `ревью:`, `git:`, `истина:`, `spec-kit:`.

## Отложено / вне этапа
- MP-вход режима (`MPModeConfigGui`) и синхронизация стратегического слоя — Этап 13.
- Генерация мира, фракции, флоты, экономика, бой — Этапы 4-9.
- Вкладка настроек мода в главном меню (TitleScreen) — без патча недоступна; меню есть в форме новой войны и в игровых настройках.
- Наполнение Dev-«шоу» флотами — Этапы 7/12c.
- Влияние сложности на баланс — Этапы 4-9 (сейчас выбор сохраняется в состоянии).
