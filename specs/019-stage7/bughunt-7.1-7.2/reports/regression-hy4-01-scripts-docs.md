# Регрессионный багхант багфикса 7.1/7.2 (скрипты, тесты, доки)

База: `db11c0c` + uncommitted багфикс. Проверено: `dotnet test` 512/512, `build\mod` 30 целей (12 в `CombatPatches.cs` + 18), SHA256 в `audit.md:42-44` совпали с файлами, `AGENTS.md` = 60 строк, `strings/ru,en` не менялись (`StringsParityTests` зелёный), `.gitignore` покрывает `__pycache__/`/`*.pyc` (`git check-ignore`), прогоны install/prepare на изолированном `D:\Temp`: missing source /OwnerSettings / 0,1,2 профиля с `Logs` / `-NoSettings` / первый запуск / preserve list отработали корректно. Вложенный `reviewer` (`opencode-go/hy4-flash`): 7/7 подтверждено, ложных 0.

## Находки (minor, регрессии/противоречия багфикса)

- minor | `scripts/install-mod.ps1:22-37` | валидация `$ModSource` идёт до очистки, но равенство `$ModSource` и `$target` не проверяется → при `-ModSource "$SaveRoot\Mods\globalwar"` очистка (`:34-36`) удаляет payload самого источника, затем `Copy-Item` (`:38-41`) падает и оставляет пустую папку (проверено на изолированном профиле: 9 → 0 файлов, `Cannot find path ...\mod.rules`) | сравнить `[IO.Path]::GetFullPath($ModSource)` и `[IO.Path]::GetFullPath($target)` и `throw` до `:30` | риск фикса: только отказ от бессмысленной самокопии | проверка: код + изолированный прогон.

- minor | `scripts/prepare-test-profile.ps1:22-37` | та же самодеструкция при `-ModPath == $modsDst`: `Remove-Item -Recurse` (`:36`) удаляет директорию-источник, `New-Item` (`:37`) создаёт пустую, копирование падает | сравнить resolved full paths `$ModPath`/`$modsDst` и `throw` до `:36` | риск: минимален, не затрагивает штатные пути | проверка: код (reviewer подтвердил).

- minor | `specs/019-stage7/bughunt-7.1-7.2/audit.md:10` vs `:30-38` | сводка «Отложено с причиной: 5 minor», раздел содержит 7 пунктов (`:32-38`) → расхождение в учёте отложенного | заменить «5 minor» на «7 пунктов» (или разделить по категориям) | риск: только-doc | проверка: `audit.md:32-38`.

- minor | `specs/019-stage7/bughunt-7.1-7.2/plan.md:73` vs `:77`, `audit.md:38` | `[x] §5 Ворота` отмечен выполненным, хотя два пункта гейта 14 (не-GW живой прогон и вход/выход корабля за 30 км) не выполнялись и отложены в `audit.md:38`, `Tech_Combat.md:126-127` | снять `[x]` или явно перечислить отложенные пункты 14 в строке статуса | риск: только-doc | проверка: код/доки.

- minor | `specs/019-stage7/breakdown.md:97` | статус 7.2 не обновлён после багфикса: «Обзор в GW x4» противоречит глобальному sight x4 (`CombatPatches.cs:60`, `Tech_Combat.md:9`), числа 498/498 и `stateHash=60a271252146656e` устарели против 512/512 и `f25168f0ecb7b5a2` (`audit.md:42,44`) | дописать статус багфикса (глобальный sight, 512/512, новый хэш), как сделано для 7.1 в `:65` | риск: только-doc | проверка: `audit.md:42-44`, `CombatPatches.cs:60`.

- minor | `specs/019-stage7/breakdown.md:41,59` | `:59` ссылается на `build.ps1:47`, `prepare-test-profile.ps1:19`, `install-mod.ps1:17` (копирование `ships` теперь на `build.ps1:33`, `prepare:40-50`, `install:38-49`); `:41` называет профиль «чистым whitelist», хотя `prepare-test-profile.ps1:44-50` копирует все top-level элементы кроме dev-мусора | поправить номера строк и формулировку «копирование payload за вычетом dev-артефактов» | риск: только-doc | проверка: исходники скриптов.

## Проверено, багов не найдено
- `docs/Tech_Combat.md`, `Tech_Grid.md`, `Tech_World.md`, `Tech_Sim.md`, `Tech_Perf.md`, `Tech_Base.md`, `docs/plans/roadmap.md`, `AGENTS.md`: счётчики 512/512, 30 патчей, приоритеты 340/330/320, хэши DLL/`mod.rules`, `stateHash`, лог smoke и 50 ч сверены с исходником и файлами `D:\Temp`.
- Тесты `CombatRulesTests`, `GlobalWarStateTests`, `HeavyGridBlueprintTests`, `StrategyTests`, `WorldGeneratorTests`: якорные regex, проверки 5 радиусов/24 сидов/legacy-hot не вакуумны, `dotnet test` зелёный.
- `build.ps1` порядок (payload до smoke), `.gitignore`, `COSMOTEER_GAME` в `build_heavy_grid_ship.py`, auto-детект профиля с `Logs`, `-NoSettings`, preserve `globalwar.json`/`global-war.log`, проверки источника/`OwnerSettings` до очистки: корректны.
