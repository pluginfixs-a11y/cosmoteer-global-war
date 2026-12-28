# Score этап 2, раунд 2 (повторная оценка)

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only. Код `deaae86`, доки `9f749d0`.

| completeness | works | seams | tests/evidence | docs | weighted total |
|---|---:|---:|---:|---:|---:|
| 70 | 79 | 80 | 69 | 81 | **75** |

`0.30*70 + 0.25*79 + 0.20*80 + 0.15*69 + 0.10*81 = 75.2`

## Что закрыто

- `docs/Tech_Coop.md:39-61` - протокол G1 заполнен по хост-логу; сверено с реальным логом (`C:\Users\deaefer\Saved Games\Cosmoteer\76561199240971302\Mods\globalwar\global-war.log:2741-3299`): 6 запусков, Charging 10,0 с по `at=`, Recovery 7,5/7,97 с, 3 авто-торможения (19:11:44, 19:14:14, 19:17:19), в 19:10-19:19 нет `error`/`rejected`/`unauthorized`. Отсутствие клиентского лога, канала и desync-логов помечено честно.
- `BoostNetRules.cs:50-61` + `BoostPatches.cs:265-280` + `BoostNetRulesTests.cs:85-110` - правило источника входа вынесено в чистое и покрыто 3 тестами; 419 подтверждено подсчётом (339 `[Fact]` + 80 `[InlineData]`). Путь вызова сверен с декомпилом (`BaseMPManager.cs:901-908,1022`; `BaseSPManager.cs:81-87`; `SPManager.cs:73-88`; `CreativeGameModeManager.cs:409-416`; `CommandManager.cs:698-705`): дефекта нет.
- `BoostGui.cs:81-87` - `SetCurrentGame` только для `GlobalWarGameModeManager`, устаревший MP-лок после Career/Creative снят; `GlobalWarSettingsTab` отдаётся только через `GlobalWarModeManager.cs:474-477`, регрессии нет.

## Зазоры

- На текущих 18 патчах MP-транспорт (T05/T06/T08 переписали вход/подпись/отправителя) в реальном коопе 2 ПК не перепроверялся (`Tech_Coop.md:3,74`; `roadmap.md:370`); сессия 25.12 длилась ~9 мин (<10+), лога клиента/канала/сверки `at=` нет; рантайм (`AllowInputPostfix`, `RequestToggle`, `MPBoostInput.Execute`, `BoostGui`) вне xUnit - `GlobalWar.Tests.csproj:17-22` линкует только 4 файла; `.test-run` на `deaae86` только SP (`PATCHES applied=18 failed=0`, 15:54:11-15:55:28, MP-сессий нет).

## Новые огрехи доков (исправлены в `cbfcd47`)

- minor `docs/Tech_Coop.md:57`: неверный ship id у ручного тормоза 96,3 м/с (`1E4C1AAE` -> `725EDDC6`), фикс: поменять id местами с авто-торможением 71,3 м/с.
- minor `docs/Tech_Coop.md:37`: устарело после заполнения протокола.
- nit `docs/Tech_Coop.md:41,47`: окно сессии 19:10-19:18 при логе до 19:19:59; nit `docs/Tech_Base.md:5`: пометить блок «Актуальное на 27.12.2026» историей.
- Процессный major 016 (не этап 2): `scorecard.md` отсутствует на `9f749d0` (закрывается этим раундом).

## Найдено blocker/major по этапу 2: 0

## Не проверено

Сборка/`dotnet test` не запускались; живой MP 2 ПК на 18 патчах; клиентский лог и `at=`-сверка 25.12; буст в Creative SP/MP по умолчанию в игре; диалог блокировки настроек в MP в игре; 10+ мин без desync; `LIMIT SPEED>600`/`>100 км` и срыв зарядки уроном в MP; тест рантайма MP-входа в xUnit.
