# Повторное ревью `reviewer-perf-fix.md` (8.7 perf-fix, r2)

Итог: покадровый бюджет 1024 и защита обычной игры implemented, оба прежних minor закрыты; но новое гейтирование вносит **major-регрессию** (недосбор нуггетов после волны), перезамер шторма после правки не делался.

[major] `src/CosmoteerGlobalWar/Strategy/WreckRuntime.cs:296` - `TrimNuggets` включается только при `_junk.Count >= 6`, а junk вырезается с бюджетом 16/кадр: волна из ~40k нуггетов требует ~40 кадров по 1024 удалений, но `_junk.Count` падает ниже 6 за 2-3 кадра, поэтому trimming обрывается, оставляя десятки тысяч лишних нуггетов (исходный корень 6 fps) до следующей волны и молча (хвост `_pendingNuggetTrim` не логируется). Фикс: латч «режим массовой гибели» (включать при `_junk.Count >= 6` или `nuggets.Count > emergency`, выключать только когда `nuggets.Count <= MaxPhysicalNuggets`, сбрасывать в `Reset`/rewind), либо гейт по `nuggets.Count` с continue-до-опустошения.

[minor] `src/CosmoteerGlobalWar/Strategy/WreckRuntime.cs:111-127,296` - `_junk` обновляется только в троттлённом `Scan` (до 0.05 с), поэтому волна сразу после чистого скана откладывает trimming на 1-3 кадра; при исключении в `Scan` `_junk` может быть частично заполнен. Фикс: в гейт добавлять `nuggets.Count > emergency` независимо от свежести `_junk`.

Закрыто: бюджет/кап в обычной игре (`WreckRuntime.cs:38,296`, `docs/Tech_Stations.md:57`), кэш тегов убран и `LinkedWreckId` берёт max id (`WreckRuntime.cs:173-182,340-357`), `reports/goldfish-drift-perf-fix.md` существует и содержит вердикт 0 blocker/major.

Прочитано: целиком `WreckRuntime.cs`, `docs/Tech_Stations.md:53-60`, `reports/goldfish-drift-perf-fix.md`, `git status/diff --stat`, прежний `reviewer-perf-fix.md` и логи `D:\Temp\gw87_perf{1,2,3}.log` (`trimmed=40372` за волну). Сборку/тесты/перезамер шторма не запускал (нет dev-хука, сборка пишет в дерево).
