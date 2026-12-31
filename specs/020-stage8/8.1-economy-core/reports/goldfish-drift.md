# Goldfish drift-check 8.1 (31.12.2026, база 6b2d6d8)

## Находки
- major | `specs/020-stage8/breakdown.md:72-80` — все 6 чекбоксов 8.1 остались `[ ]`, нет статуса/фактов после блока; то же уже указывалось в `reports/bughunt-post-drift.md:7`, но не исправлено, шаг 10 плана и статус DoD не закрыты → поставить `[x]` и дописать факты с пометкой «ворота/install/commit в процессе».
- minor | `audit.md:19`, `docs/Tech_Sim.md:222`, `docs/Tech_Economy.md:78`, `AGENTS.md:18` — «EconomyTests (14 методов)», а в `tests/GlobalWar.Tests/EconomyTests.cs` 15 `[Fact]` (строки 51,69,101,115,141,170,190,237,292,315,362,394,421,480,526); 635+15=650 подтверждает 15 → заменить 14 на 15 в 4 местах.
- minor | `audit.md:26` — «Memory: session:2026-12-31-stage8-8.1 (после закрытия)» в разделе «Числа и доказательства»: сущности нет в `D:\work\.opencode\memory\index.jsonl` и `memory_search(mode=exact)`, 8.1 не закрыт → убрать утверждение или перенести в раздел ожидаемых шагов.
- minor | `reports/INDEX.md:15`, `audit.md:37` — `reviewer-final.md` заявлен в индексе, файла нет; финальный `reviewer` ещё не запускался → пометить строку как ожидающую до прохода.
- minor | `reports/INDEX.md:8,10`, `audit.md:31` — счётчики багхантов расходятся с отчётами: `bughunt-schema-v6.md` содержит 1 blocker / 9 major / 2 minor / 1 quickwin (не 8 major), `bughunt-station-lod-economy.md` — 1 blocker / 4 major / 2 minor (не «major/minor») → поправить сводки.

## Сверка с исходником
- Шаги 1-9 плана: `Economy/*` (12 id, 16 полей Tuning, Rules/PriceTable/DepositRules), `StrategySim`/`StrategyRecords`/`StrategyInitializer`, схема v6 (`CurrentSchemaVersion=6`, `MigrateV5ToV6`/`NormalizeStage8Json`/`NormalizeStage8`, `ValidateEconomy`/`ValidateTuning`, `economy=`), `SimHarness` (Validate/4 ключа отчёта), 12 обновлённых хардкодов v5 в 6 файлах + `Iteration015Tests` — совпадают.
- Числа `audit.md:23-25` и `docs/Tech_Sim.md` §20 сверены и совпадают: `gw_sim_50h_027.json` (`199755aad5b5c19a`, `invariants=false`, `resources`, `economyDepositOre=680000`), `gw78_final_smoke.log` (`STATE migrated v5->v6 ... economy=init`, `MODE loaded schemaVersion=6`, `PATCHES applied=30 failed=0`, adopt 83/0), `build\mod` DLL 417792 Б `0C894DC2...` / 320512 Б `E0D70CA9...`, строк `SCENE`/`DEV77`/`gw-scene` в DLL 0.
- Честность: ложных утверждений о `install-mod.ps1` или коммите/push нет (`audit.md:38` честно помечает их после ворот, `git log` HEAD = `6b2d6d8`, `README.md:17` «Этап 8 (в работе)»).

## Итог
- Сделано: шаги 1-9 плана, `docs/Tech_Economy.md`, `docs/Tech_Sim.md` §20, `README.md`, `AGENTS.md` (ровно 60 строк).
- Частично: шаг 10 (чекбоксы/статус `breakdown.md`, сводки отчётов, счётчик тестов).
- Не сделано: финальный `reviewer`, `install-mod.ps1`, коммит/push, `memory_store` 8.1, отметки `[x]` в `breakdown.md`.
- Не проверено по заданию: сборка/xUnit/50 ч не запускались; факты взяты из исходников, JSON, логов и DLL.
