# Goldfish drift-check: 8.6a tunnels spike (01.01.2027)

Проверено по исходникам, логам, DLL и конфигу `.test-run`; изменений в дерево не вносил.
Запускал (read-only): `dotnet test --list-tests` (736 discovery), `SimHarness --quick --determinism` (EXIT=0, hash=30fa6d19bba36f0c), поиск dev-строк в `src/` и байтах обеих DLL (0/0), сверку SHA256 DLL, `Select-String` по `gw86_frozen1.log`/`gw86_run5.log`/`gw86_final_smoke.log`/`gw50h_032.log`/`gw_sim_50h_032.json`. `build.ps1` не запускал (пишет в `build/mod`), реальный проход 736/736 и 3 гейта SimHarness из `audit.md` §6 напрямую не перепроверял.

## Mismatches

### major

- **M1 (false checkbox / missing requirement)** `specs/020-stage8/breakdown.md:185` `[x]` «Изучить ... последние сливы обновы (гифки разработчика, если доступны)» при требовании `plan.md:21` и `requirements.md:66` записать «не проверено/недоступно» в `requirements.md`/`audit.md`. В обоих файлах и в `docs/Tech_Tunnels.md` нет ни слова о сливах/гифках/попытке поиска (только `Select-String` по «гифк|слив|недоступн» даёт лишь дословную цитату требования). На практике: невыполненный пункт отмечен выполненным, читатель считает актуальные сливы изученными. Минимальный фикс: добавить в `requirements.md` и `audit.md` строку «последние сливы/гифки разработчика: не проверено/недоступно».

- **M2 (missing requirement)** `plan.md:95` и `requirements.md:74` требуют «`AGENTS.md` <=60 строк (добавить итог 8.6a)». `AGENTS.md` = 60 строк, но упоминаний 8.6a / туннелей / итерации 032 нет, раздел «Текущее состояние (31.12.2026)» не обновлён. На практике: итог спайка и вердикт GO с условиями не зафиксированы в источнике истины проекта. Минимальный фикс: добавить 1 строку с итогом 8.6a и ссылкой на `audit.md`, убрав/сократив строку под лимит 60.

### minor

- **m1 (stale API name)** `docs/Tech_Base.md:59` называет `TunnelManager.DragLossFactor`; такого метода нет: эффективный фактор считает `BoostManager.DragLossFactor(ship)` (`src/CosmoteerGlobalWar/BoostManager.cs:239`), а `TunnelManager` отдаёт `TryGetTunnelDrag` (`src/CosmoteerGlobalWar/TunnelManager.cs:77`). Минимальный фикс: заменить на `BoostManager.DragLossFactor(ship)` / `TunnelManager.TryGetTunnelDrag`.

- **m2 (unbacked number)** `docs/Tech_Tunnels.md:78` «на x20 шаг 52-62 м»: в ссылаемых логах `gw86_run5.log:838` x20 `maxStep=62`, `gw86_frozen1.log:1662` x20 `maxStep=20.4`, значения 52 нет. Минимальный фикс: «на x20 maxStep до 62 м/тик».

- **m3 (stale placeholder)** `specs/020-stage8/8.6a-tunnels/audit.md:86-90` §6 отсылает к §7 за результатами пост-кодовых ворот, но §7 всё ещё «(заполняется)»; в `breakdown.md:194` статус 8.6a также не приводит(results reviewer/drift-check) при DoD `breakdown.md:192`. Минимальный фикс: дописать итоги ворот в §7 (или убрать отсылку) и добавить строку о них в статус 8.6a.

- **m4 (verdict vs plan criterion)** `plan.md:102` задаёт «иначе no-go» при невыполнении критерия (1) «x10 не хуже boost x10»; критерий не выполнен (tunnel x10 252.9 с > boost x10 125.833 с, `audit.md:63`), но `audit.md:92-96`, `docs/Tech_Tunnels.md:73`, `breakdown.md:194` дают «GO с условиями». Три документа согласованы между собой и честно фиксируют отклонение + вопрос владельцу + запрет 8.6b без решения, поэтому это прозрачное отступление от правила плана, а не ложная отметка; для точности формулировки стоит явно пометить «GO с условиями = частичный no-go по критерию (1)».

## Verified (без расхождений)

- Код/инварианты: `TunnelRules.cs` (капсула, `EffectiveDragLoss`, `IsTunnelActive`, `SuppressAutoCancel`), `TunnelManager.cs` (гейты Enabled/MP/режим/O(1)-кэш/rewind/Reset/телеметрия), `BoostManager.cs:239-327,375,429,757`, `BoostPatches.cs:61-89,231-253` (TunnelManager.Tick до BoostManager.Tick, без новых целей, 30 патчей), `ModEntry.cs:123,154`, `GlobalWarModeManager.cs:297,528`, `StrategyRuntime.cs:3433`, `BoostConfig.cs` (v3, миграция `<2`, валидация), `Stage86Tests.cs` (12 `[Fact]`).
- Числа: `normal 1757.0` (`gw86_frozen1.log:3438`), `boost x10 125.833` (audit помечен «лог перезаписан»), `x5 584.9` (`gw86_frozen1.log:1012`), `x10 252.9` (`gw86_run5.log:521`), `x20 182.467` (`gw86_run5.log:838`), 736 discovery-тестов, хэш 50 ч `c09df292ffa35231` и метрики в `gw50h_032.log:2-7`/`gw_sim_50h_032.json`, смоук `PATCHES applied=30 failed=0`, `TUNNEL config: enabled=False`, adopt 83/0, ConfigVersion=3, `TUNNEL dev`/`enter`=0 (`gw86_final_smoke.log`).
- Dev-хук: `gw-tunnel`, `TUNNEL dev`, `TunnelScenario`, `ConfigureDev`, `FreezeStrategy` = 0 в `src/` и в байтах `GlobalWar.dll` (456192 Б, `142E2262...`) и `A_GlobalWarCore.dll` (403968 Б, `4E755FF8...`), совпадают с `breakdown.md:194`/`audit.md:83`.
- MP и CCD/столкновения честно помечены «не проверено» в `audit.md:65,68`, `docs/Tech_Tunnels.md:50,69,78`; вердикт и вопрос владельцу согласованы между `audit.md` §8, `Tech_Tunnels.md` §6, `breakdown.md:194`.

## Повторная проверка (01.01.2027 07:42)

- M1 (сливы/гифки): **verified** — `requirements.md:53` «не проверялось/недоступно», `audit.md:31-33` отдельный подраздел с той же пометкой.
- m4 / вердикт: **verified** — `audit.md:98-115`, `docs/Tech_Tunnels.md:73`, `breakdown.md:194` единообразно дают NO-GO по критерию (1) `plan.md:102`, компромисс A/B/C и вопрос владельцу, 8.6b не начинался.
- m3 (§7): **verified** — `audit.md:92-96` заполнен (reviewer, iceman-03, итог первого drift-check); отчёты `reports/reviewer-8.6a.md`, `reports/iceman-03-tunnel-code.md` существуют.
- m1/m2 (доки): **verified** — `docs/Tech_Base.md:59` `BoostManager.DragLossFactor` + `TunnelManager.TryGetTunnelDrag`; `TunnelManager.DragLossFactor` в обеих доках = 0; `docs/Tech_Tunnels.md:78` «37.1 (x10) и 62.0 (x20, ~52.5 номинально)» совпадает с `gw86_run5.log:521,838` (1573.9/30 = 52.46).
- M2 (`AGENTS.md`): **verified** — 60 строк, строка 17 содержит итог 8.6a, 736/736 тестов и `GlobalWar.dll` 456704 Б `C49E443A...`, `A_GlobalWarCore.dll` 403968 Б `4E755FF8...`; совпадает с `build\mod` (SHA256 `C49E443ADDF...` / `4E755FF8F32...`), dev-строки в DLL = 0.
- Код из `audit.md` §7: **verified** — `TunnelManager.cs:335-353` `ClearShip` вызывается из skip-веток `:193-208`; `_mpBlocked` ставится в MP-ветке `:140-146` и проверяется в `TryGetTunnelDrag:85`/`SuppressAutoCancel:107`; `scale <= 1.0001` отключает коридор `:180-184`; `Configure` live-disable с `logExit: false` `:57-62`; `LogExit` сбрасывает состояние до лога `:308-331`; `BoostPatches.cs:247-254` Career/Creative snapshot fail-closed (`__result = Task.FromResult(false); return false`).
- **Осталось: 1 mismatch minor** — `audit.md:89` ссылается на `D:\Temp\gw86_final_smoke2.log` как на игровой лог после пост-кодовых фиксов; файла `D:\Temp\gw86_final_smoke2.log` нет, актуальный игровой лог перезаписан в `D:\Temp\gw86_final_smoke.log` (07:42:23, все указанные строки подтверждены), а `gw86_final_smoke2.log` существует только как обёртка `D:\Temp\longrun\gw86_final_smoke2.log`. Фикс: заменить путь на `gw86_final_smoke.log` (или уточнить `longrun\`).

