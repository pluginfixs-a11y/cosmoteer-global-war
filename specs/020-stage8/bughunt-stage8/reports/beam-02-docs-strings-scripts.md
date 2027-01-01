# Bughunt 8.8: docs/strings/scripts parity (beam-02)

Область: README.md, docs/Tech_Economy.md, docs/Tech_Stations.md, mod/strings/*, scripts/*, tests count. Проверено: dotnet test = 763/763; build.ps1 зелёный; StringsParityTests 4/4; parse nested keys 229/229, code slash-keys 96 all present; slop scan ru/en = 0.

[minor] [README.md:30] — "xUnit-тесты (680)" устарело → сейчас 763 тестов (`dotnet test` 763/763) → обновить число до 763. Риск: низкий. Проверка: dotnet test.

[minor] [README.md:24] — "на текущей сборке (30 патчей)" устарело → фактически 32 патча (docs/AGENTS.md и финальный смоук "PATCHES applied=32") → обновить до 32. Риск: низкий. Проверка: grep PATCHES.

[minor] [docs/Tech_Economy.md:153] — "Всего 760/760" тестов устарело → сейчас 763/763 (`Stage87Tests` +3) → обновить до 763. Риск: низкий. Проверка: dotnet test.

[minor] [docs/Tech_Stations.md:44] — ссылка на 50ч отчёт `gw_sim_50h_087.json` для финального 8.7; финальный второй раунд зафиксирован как `gw_sim_50h_036.json` (тот же хэш f1d21f89, но отчёт 036) → уточнить имя файла. Риск: низкий. Проверка: ls D:\Temp\gw_sim_50h_036.json.

[quickwin] [docs/Tech_Economy.md:153] — "760/760" и отчёт 087 в одной строке; обновить оба токена разом (763/763 и 036). Риск: низкий. Проверка: grep.

Проверено без находок: mod/strings ru/en ключи и плейсхолдеры (229/229, parity OK), slop-символы (0), settings keys, scripts/build.ps1 smoke gates (зелёные), SimHarness flags (supported), mod/mod.rules version/compat. Ложных расхождений в поведении не найдено; исторические секции docs сохраняют старые числа намеренно.
