# Bughunt 7.6 prewave: tests / SimHarness / build / install / mod.rules / strings

Область: `tests/GlobalWar.Tests/*.cs`, `tests/GlobalWar.SimHarness/Program.cs`, `scripts/build.ps1`, `scripts/install-mod.ps1`, `scripts/prepare-test-profile.ps1`, `mod/mod.rules`, `mod/strings/{ru,en}.rules`, `ModEntry.cs`, `PatchReport.cs`, `Limits.cs`, `GlobalWarInit.cs`, `GlobalWarSimModeManager.cs`, `GlobalWarSettingsGui.cs`, `GlobalWarModeConfigGui.cs`, `GlobalWarHotkey.cs`.
База: `b696ce8` (`git show b696ce8:<path>`). Незакоммиченные 7.6-правки игнорировались. Сборку/тесты не запускал (read-only).

## Находки

[major] [tests/GlobalWar.SimHarness/Program.cs:944-950,917-928] — `Validate.PendingUnitExists` принимает только ключи `F`/`C`; для `S` (станция) возвращает `false`, а `Validate` проверяет pending-пары только по fleet/convoy наборам. → Сценарий: pending-пара со станцией (`S`) активна в момент `Validate` (вызывается каждый тик) => harness ставит `invariants=true` и завершает run с ошибкой, хотя состояние легитимно для 7.4/7.5. → Фикс: учитывать station-id set (принимать `key[0]=='S' && stationIds.Contains(id)`), собирать stationIds для проверки pending-пар. → Риск: низкий (только SimHarness). → Проверка: код (`StrategyUnitKey.cs:18-23,44-46` подтверждает S-ключи; reviewer подтверждён).

[minor] [tests/GlobalWar.SimHarness/Program.cs:270-285,294-355,386-398,400-421] — при mismatch детерминизма и main, и stage7-loop делают `return 3` до записи `--report` (report пишется позже/только на обычном завершении). → Сценарий: `--determinism --report out.json` с mismatch => JSON-отчёта нет, разбор сложнее. → Фикс: записывать report (или failure-report с hash/counters/ok=false) до `return 3`. → Риск: низкий. → Проверка: код (reviewer: PARTIAL к исходной формулировке, уточнено).

[minor] [scripts/build.ps1:47-55] — проверка payload требует `ships\giant_asteroid`, но не проверяет `ships\super_engine` и `ships\heavy_grid`, хотя `mod/mod.rules` добавляет оба (`mod/mod.rules:30,38,47`). → Сценарий: отсутствующий/битый super_engine или heavy_grid проходит build.ps1 и smoke на DLL/детерминизме, но мод ломается в игре при загрузке ассета. → Фикс: добавить `ships\super_engine`, `ships\heavy_grid` (или конкретные файлы) в `$required`. → Риск: низкий. → Проверка: код.

[minor] [scripts/prepare-test-profile.ps1:68-81] — тестовый профиль перезаписывает `TrustedMods` только на `globalwar` (`$modFwd`), при этом `EnabledMods` включает workshop-зависимость `$yaml` и `globalwar`; `install-mod.ps1` сохраняет существующие trusted/enabled и только добавляет нужные (`install-mod.ps1:72-95`). → Сценарий: чистый smoke-профиль может оставить workshop-мод недоверенным (зависит от поведения Cosmoteer), хотя он включён. → Фикс: включать `$yaml` в TrustedMods тест-профиля или явно документировать причину. → Риск: низкий. → Проверка: код; эффект в игре не проверял (гипотеза).

## Исключено reviewer-проверкой

- [false] SimHarness stage7-loop: `NotifyShipsLost` после `ResolveRealBattle` для последнего ship — не двойной side-effect; контракт `StrategySim.ResolveRealBattle` требует удалять корабли через `NotifyShipsLost` после resolve (`StrategySim.cs:1518-1521`, `Program.cs:572-586`).

## Проверено без находок

- `mod/strings/ru.rules` и `mod/strings/en.rules`: ключи 1:1, плейсхолдеры совпадают (`StringsParityTests`), `—`/`·`/астральные символы не найдены.
- `mod/mod.rules`: ссылки на super_engine/heavy_grid/giant_asteroid/8 giant doodads присутствуют в `b696ce8`.
- `ModEntry/PatchReport/Limits/GlobalWarInit/GlobalWarSimModeManager/GlobalWarHotkey/GlobalWarSettingsGui/GlobalWarModeConfigGui`: явных crash/тихой деградации не увидел; patch rollback fail-closed и MP-lock на live apply есть.
- `scripts/install-mod.ps1`: валидация payload, бэкап settings, защита same-folder, очистка stale payload.

## Самопроверка

- Reviewer: `opencode-go/iceman-contributor-free`, session `ses_d3644c454ffet1VMWD2jMxlKk7` (completed). Итог: 3 CONFIRMED, 1 PARTIAL (уточнено), 1 FALSE (исключено), пропущенных blocker/major не названо.
