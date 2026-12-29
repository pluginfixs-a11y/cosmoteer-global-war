# Recheck 018: scripts / docs / harness / tests

Область: `scripts/build.ps1`, `scripts/prepare-test-profile.ps1`, `tests/GlobalWar.SimHarness/Program.cs`, docs (README/Tech_*/roadmap/Next_Prompt_Radar), `AGENTS.md`, `specs/018-final-bughunt/{audit,plan}.md`, тесты (по диффу).

## Проверено
- `scripts/build.ps1`: удаляет только `build/mod` (`$out`) при наличии, потом `dotnet build -o $out`, затем `Copy-Item mod\*` в `$out`; проверяет наличие `GlobalWar.dll` и `A_GlobalWarCore.dll`, удаляет stale `GlobalWar.Core.dll`. Входы (`mod/`, src, tests) не удаляются.
- `scripts/prepare-test-profile.ps1`: whitelist копирования = `mod.rules, GlobalWar.dll, A_GlobalWarCore.dll, ships, strings` (совпадает с `scripts/install-mod.ps1:18-22`); перед копированием удаляет только целевой `.../Mods/globalwar`, проверяет наличие каждого источника. Поведение с settings отличается от install-mod (replace vs append) - для чистого тест-профиля допустимо, не дефект whitelist.
- `tests/GlobalWar.SimHarness/Program.cs`: все value-флаги (`--hours/--seed/--radius/--report/--records/--bucket-minutes`) проверяют наличие значения, парсинг, `IsFinite`/диапазоны; ошибки -> stderr + `return 2` (`:38-107`). `--hours <= 1000` даёт `totalTicks <= 3_600_000` (`:134`), переполнения массивов/счётчиков нет; `bucketTicks = Max(1, Round(bucketMinutes*60))` (`:135`) закрывает нулевой/микро bucket. `dotnet build tests/GlobalWar.SimHarness/GlobalWar.SimHarness.csproj -c Release --nologo` - успешно.
- Строки игрока: `mod/strings/ru.rules`, `mod/strings/en.rules` и ключевые GUI/strategy-text файлы не содержат `U+00B7`/`U+2014`.
- `AGENTS.md` = 60 строк (`(Get-Content AGENTS.md).Count`).
- `specs/018-final-bughunt/audit.md`: прямо фиксирует, что смоук `.test-run` НЕ запускался по запрету владельца 29.12.2026 15:23, запуск не состоялся, ручные проверки перечислены; раунды ревью/гейты описаны.

## Подтверждённые находки
- [minor] [specs/018-final-bughunt/plan.md:21] - план не синхронизирован с фактом выполнения: все шаги Ш1-Ш10 остались `- [ ]`, хотя `specs/018-final-bughunt/audit.md:9-65` описывает те же шаги как выполненные и гейты зелёные. Риск: следующая итерация/агент воспримет 018 как незакрытый план. Фикс: проставить `[x]`/статусы по факту audit или добавить явную пометку "выполнено, чеклисты не обновлялись" (но лучше чеклисты).
- [minor] [tests/GlobalWar.SimHarness/Program.cs:30] - `--hours` принимает значения >0, которые после округления дают 0 тиков (пример: `0.0001` => `Math.Round(0.36)=0`, `:134`), прогон молча создаёт пустой отчёт/0-tick результат без ошибки. Риск: ложный "успешный" smoke/отчёт при опечатке. Фикс: после вычисления `totalTicks` отклонять `totalTicks <= 0` с сообщением/exit 2.

## Не подтверждено / не дефекты
- Старые числа 191/208/214/229/272/283/421 в Tech_*/roadmap/Next_Prompt помечены историческим контекстом итераций; текущие числа 457/457 и 018 вынесены отдельно - ложных текущих claims не нашёл.
- Отложенные F07,F10-F12,F15,F17,F27,F28,F30,F34,F43,F46,F49,F51-F53,F62,F63 не репортил.
