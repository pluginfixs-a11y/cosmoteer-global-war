# Goldfish drift-check 018: план Ш1-Ш9 / INDEX vs diff

Вердикт: все 46 уникальных «чиним» из `INDEX.md` реализованы в коде, 18 отложенных совпадают с `plan.md:65`/`audit.md:26`; функционального дрейфа нет. Ниже только расхождения в документации/отчёте.

## Находки

- **minor** | `specs/018-final-bughunt/audit.md:17` (и `plan.md:32`): заявленный тест `Step_Migration_Unclassified_DoesNotRevealIdentity` не существует; проверки F35 реально лежат в `tests/GlobalWar.Tests/Radar017Tests.cs:497-530` (`Step_Migration_BearingOnly_KeepsNoSnapshot`) и `tests/GlobalWar.Tests/RadarTests.cs:972-1000`. Поведение починено и заasserчено, но отчёт ссылается на несуществующий тест. Фикс: заменить имя в `audit.md:17`/`plan.md:32` на фактические.
- **nit** | `docs/Tech_Radar.md:152`: ссылка `RadarRuntime.cs:749` ведёт на `e.Mode = RadarMode.Sphere`, а `e.IsObserverOwn = false` находится в `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:754`. Фикс: `:754`.
- **nit** | `docs/Tech_Radar.md:132`: «актуальны 007b-007e, 016 и 017» не упоминает 018, хотя строки ниже уже дают числа 018 (457/457, 222/220). Фикс: добавить 018 в перечень.

## Чего нет в тестах

`RadarHotkey.IsValid/TryCreate` напрямую (game-dependent, покрыт только `GlobalWarHotkeySyntax` + stub-хуком `ValidateAll_ReportsInvalidRadarLockHotkey`); `RadarRuntime.Update` пин/сброс на паузе до хоткеев, `RadarGui` (альфа/дуга/fallback), `WarMapGui` (F13/F14), `GlobalWarModeManager`/`WorldAnchors`/`AsteroidFieldLod`/`ModEntry.LogOnce`, `scripts/build.ps1` и `prepare-test-profile.ps1` — только чтение кода и ручные проверки/смоук.

## Проверено мной

`git status`/`git diff` и чтение всех 40 изменённых файлов + `INDEX.md`, `audit.md`, `plan.md`, `scorecard.md`; подсчёт тестов 377 `[Fact]` + 80 `[InlineData]` = 457; строк ru/en 222 присваивания / 220 уникальных; `AGENTS.md` = 60 строк; `D:\Temp\gw_sim_50h_018.json` (`stateHash=404964cf66003765`, DoD/перф совпадают с `audit.md:41`); запуск уже собранного `SimHarness.exe` на 8 невалидных флагах (`--hours`, `--hours NaN/1e9`, `--radius 1e30`, `--records -1`, `--bucket-minutes 1e20`, `--report`, `--seed -1`): везде exit 2 и ожидаемое сообщение; `.test-run/save/Mods/globalwar` = белый список без stale-логов.

Не запускал: `dotnet test` и `build.ps1` (пишут в `bin`/`obj`), смоук в игре (запрет владельца). Установка в профиль владельца после ревью-правок всё ещё pending: хэши в `audit.md:44` до-ревью (`GlobalWar.dll` 1DA9882E… vs текущий `build/mod` 1E78635A…, `A_GlobalWarCore.dll` F8FFF53F… vs 7CD464F0…), раздел «Итог» пока не дописан основным агентом.
