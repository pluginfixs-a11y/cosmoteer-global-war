# Goldfish drift-check 8.3 (итерация 029, база `a117426`)

Вердикт: **0 blocker / 0 major, 5 minor, 1 nit**. Чеклист `breakdown.md:115-123` и DoD `:125` по коду и 50 ч выполнены (с оговоркой O-8 о капитуляции); дрейф только в документации и незаполненных статусах.

## minor

- minor | `docs/Tech_Perf.md:196`, `specs/020-stage8/8.3-convoys/audit.md:160` | `stateJsonChars` максимум указан `2 048 670 (battle50)`; в `D:\Temp\gw83_g2_summary.txt` и `SCENE done` логах `gw77_*.log` максимум `1 883 554` (normal), у battle50 `204 867` (ALLDONE `204 098`) — цифра раздута в 10 раз. Фикс: `1 883 554 (normal; battle50 204 867)`.
- minor | `specs/020-stage8/breakdown.md:127`, `AGENTS.md:17`, `specs/020-stage8/8.3-convoys/reports/INDEX.md:19` | остались незаполненные `_PENDING_STATUS_83_`, `drift-check _DRIFT_STATUS_` и статус `запускается после G2/смоука`; при коммите в `origin/main` уйдут плейсхолдеры. Фикс: записать итог 8.3/результат drift-check по образцу 8.1/8.2.
- minor | `specs/020-stage8/breakdown.md:113` | блок «Что уже есть» не обновлён: «цель 30+ на сторону сейчас только на старте», «`Convoys/` как отдельный namespace отсутствует» противоречат принятым `[x]` и коду `src/GlobalWar.Core/Convoys/`. Фикс: привести в соответствие с 8.3.
- minor | `docs/Tech_Economy.md:100,106` | два раздела `## 10.`; в «Что дальше (8.3+)» пункт `8.3: конвои 30+, типы грузов Q68, пополнение..., Q74/Q81` оставлен как будущий. Фикс: пере нумеровать второй в `## 11.` и пометить 8.3 сделанным/ссылкой на новый раздел.
- minor | `docs/Tech_Perf.md:194` (связано с `audit.md:159`) | «Формальный `fpsMin>=30` не выполнен в 6 из 7 сцен (кроме `normal` без порога min)», хотя далее указано `normal 5.6` — фактически <30 во всех 7; sustained-вердикт владельца это допускает. Фикс: «во всех 7 сценах; по sustained-критерию все PASS».

## nit

- nit | `docs/Tech_Perf.md:194` | формулировка «бои/observer одиночные пики» расходится с `battle50 slowFrames=182-231` в той же строке; уточнить «бои:_redux редкие/кластерные длинного боя (suspends=0), observer одиночные».

## Что проверено

- Прочитаны: `breakdown.md:59,107-129`, `requirements.md`, `plan.md`, `audit.md`, `docs/Tech_Convoys.md`, `Tech_Sim.md` §22, `Tech_Perf.md` §7.4/§7.7, `Tech_Economy.md` §9-10, `README.md`, `AGENTS.md`, `reports/reviewer-final.md`, `reports/INDEX.md`; дифф `git diff a117426` (20 файлов) и все 5 файлов `src/GlobalWar.Core/Convoys/`, `Stage83Tests.cs`.
- Сверено с evidence: `D:\Temp\gw_sim_50h_029.json` — все числа в `audit.md:141`, `Tech_Convoys.md:65`, `Tech_Sim.md:244`, `AGENTS.md:17` совпадают (`d1d01c8e02b95848`, `invariants=0 negative=0 nan=0 outside=0`, `minA=33/minB=32`, `robbed=16`, `cargoLost=4770.85`, `built=64`, `responses=2`, `rerouted=220`, `aborted=265`, 12/12 `cargoTransportedByResource>0`, `capitulationTick=36000`); `D:\Temp\gw78_final_smoke.log` — 30/0, `BOOT ok`, `migrated v5->v6`, `schemaVersion=6 ... money=0`, `adopt tagged=83 stale=0`, `SCENE`/ошибок 0; `D:\Temp\gw83_g2_summary.txt` + `gw77_*.log` — avg/p5/fpsMin/frameMs/slowFrames/suspends сходятся (кроме `stateJsonChars` выше).
- Подтверждено по исходникам: 17 тестовых методов `Stage83Tests`, статический подсчёт `[Fact]`+`[Theory]`/`[InlineData]` = 680 кейсов (совпадает с доками); 26 полей тюнинга 8.3 покрыты в `ValidateTuning`, `NormalizeStage8`, `CloneTuning` и зеркале `SimHarness`; `ValidateStrategy`/`ValidateEconomy` и `CloneForSave`/`CloneEconomy` покрывают новые поля; `MaxPendingPairs=16`, `MaxPendingShips=300`, `RealShipBudget=200` не менялись; `G2Scenario`/`gw-scene`/`DEV77` в `.cs` нет, `gw-scene.json` нет; `build/mod` = `GlobalWar.dll` 435200 Б `6E359D42...` и `A_GlobalWarCore.dll` 366592 Б `709C07C1...`, строк `SCENE`/`DEV77`/`gw-scene`/`G2Scenario` в ASCII/Unicode 0; `AGENTS.md` = 60 строк.
- Не проверено: `dotnet test`/`build.ps1` не запускались (пишут в `bin`/`obj`), прогоны reviewer (`10 ч seed 42`, `--records 1000`) и промежуточный хэш `97ba5a609a1c1e8c` из `audit.md:140` по отдельным отчётам не подтверждены; команды `git commit`/`push` ещё не выполнены (working tree грязный).
