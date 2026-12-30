# Goldfish drift-check 02 (code truth vs documented claims), 30.12.2026

Проверено по исходнику и файлам (`build.ps1`/`dotnet` не запускал): `512/512` в `gw72_bugfix_build2.log` (строки 8, 3472-3474), `PATCHES applied=30 failed=0` и все значения смоука в `gw72_bugfix_smoke2.txt:248,284,290-296` и `gw72_bugfix_smoke2_game.txt:241`, `stateHash=f25168f0ecb7b5a2` и все счётчики в `gw_sim_50h_022.json`, SHA256 DLL/`mod.rules` в `build\mod` и профиле владельца, `AGENTS.md` = 60 строк, 30 целей в `CombatPatches.cs:48-63` + 18, 512 тестовых кейсов в `tests/GlobalWar.Tests`. `audit.md:47-52` и `INDEX.md` по числам/хешам/файлам подтверждены.

## Находки (не повторяют `goldfish-drift-01.md` и отложенное `audit.md:30-38`)

- minor | `docs/plans/roadmap.md:172` | «чистый смоук 30/0 + 44/0 (`D:\Temp\gw72_bugfix_smoke_legacy.txt`)» указан как доказательство багфикса, хотя этот лог от 18:01 собран до правок ревью/регрессии; финальный чистый смоук 18:19 - `D:\Temp\gw72_bugfix_smoke2.txt` (`audit.md:50`) | заменить путь на `gw72_bugfix_smoke2.txt`, legacy оставить отдельно с пометкой «до правок ревью».
- minor | `reports/regression-hy4-01-scripts-docs.md:3` | ссылка «SHA256 в `audit.md:42-44`» устарела после правок аудита: хэши теперь в `audit.md:48-49`, строки 42-44 содержат итоги ревью/регрессии | поправить ссылку на `audit.md:48`.
- minor | `audit.md:20` | «копируются все top-level элементы кроме dev-мусора (`*.pdb`, `*.deps.json`, лог/json, `GlobalWar.Core.dll`)» шире кода: `install-mod.ps1:51` и `prepare-test-profile.ps1:46` пропускают только `globalwar.json`, `*.log`, `*.tmp`, `*.bak`, `*.deps.json`, `*.pdb`; произвольный `.json` из `build\mod` будет установлен в профиль | уточнить в аудите «`globalwar.json`/`*.log`» либо расширить фильтр скриптов.
- minor | `docs/Tech_World.md:21` | «Тесты: `WorldGeneratorTests.cs` (86 тестов всего в наборе)» противоречит коду: в файле 44 тестовых кейса (16 `[Fact]` + 28 `[InlineData]`), всего 512; правка добавила в него ещё 5 кейсов | обновить число до 44/512 или убрать устаревшую цифру.

## Подтверждено независимо от drift-01

- `plan.md:19,59,22,15` и `docs/Tech_Combat.md:118,132,133`: те же 5 расхождений подтверждены по коду/тестам/логам (нет `CreateNew(100k)`+`ValidateState`, legacy-hot только точка, 6 итераций вместо 4, нет раскладки в `Tech_Combat.md`, предфинальные пути `021`/`legacy`), дублировать не повторяем.
- Код `WorldGenerator.cs:78,143,419,534`, `StrategyInitializer.cs:250,417,443-509`, `StrategyAdapter.cs:274-305`, `StrategyRuntimeRules.cs:45-50`, `CombatPatches.cs:94-421,425-437,627-637`, `CombatRuntime.cs:23-100`, скрипты `scripts/{build,install-mod,prepare-test-profile}.ps1` согласны с описанием правок в `audit.md:16-28` и `Tech_World.md:19`.
