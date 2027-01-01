# Goldfish drift-check 8.5 (post-code)

Вердикт: **no blocker/major**. Шаги 1-10 плана, чеклист `breakdown.md:163-168` и DoD (`breakdown.md:170`) реализованы; расхождений в коде и поведении не найдено. Сборку и тесты не запускал (по заданию); проверка статическая и по артефактам на диске.

## Находки (документационный дрейф)
- minor `specs/020-stage8/8.5-super-engine-market/reports/INDEX.md:8-9` (и `audit.md:8`): ссылки на `goldfish-plan-correctness.md` / `goldfish-plan-integration.md`, но этих файлов нет в `reports/` (уже отмечено `reports/goldfish-plan-r2.md:15`). Фикс: убрать строки или приложить отчёты.
- minor `specs/020-stage8/8.5-super-engine-market/requirements.md:82`: «`TripStartTick` не копируется (runtime-only)» противоречит `plan.md:17,41`, `StrategyRecords.cs:358`, `Stage85Tests.cs:654-655`, `audit.md:95` (поле сериализуется `WhenWritingDefault` и копируется в `CloneForSave`, иначе расходится `StrategyHash` после roundtrip). Фикс: привести `:82` к раунду 2.
- minor `specs/020-stage8/8.5-super-engine-market/requirements.md:57,76`: `TryBuySuperEngine(state, world?, ..., tick?, tuning, out cost, out error)` (6 арг) расходится с `StationMarket.cs:255` и `plan.md:76,108` (5 арг, фаза из `state.Tick`). Фикс: поправить сигнатуру в требованиях.
- nit `specs/020-stage8/8.5-super-engine-market/requirements.md:87`: `docs/Tech_Convoys.md` §10; в `audit.md:72` / `plan.md:12` / `Tech_Convoys.md:81` раздел 8.5 = §11. Фикс: §11.
- nit `README.md:17`: заголовок «итерации 027-030», хотя пункт уже включает 8.5 (031). Фикс: 027-031.

## Что проверено (факты с диска)
- Код/дифф: `StationMarket.cs` (фазы, маски, гейты, атомарность), `StrategyTuning.cs`, `StrategyRecords.cs`, `EconomyTypes.cs`, `Company*` (ops, `SuperEngine`, pre-fix M-01..M-06), `Convoy*`, `StrategySim.cs` (4 сайта скорости, `ConsumeTripSupplies`, `TripStartTick`, pinned-tolerance), `WarState.cs:448-451`, `GlobalWarState.cs` (валидация/нормализация), `StrategyRuntime.cs:343-347`, `SimHarness/Program.cs`. Все 18 `[Fact]` в `Stage85Tests.cs` совпадают с шагом 9; статический счёт 569 `[Fact]` + 136 `[InlineData]` + 18 = 723 совпадает с заявленным 723/723.
- Доки: `Tech_Economy.md` §13/§10, `Tech_Convoys.md` §11, `Tech_Base.md`, `Tech_Factions.md`, `Tech_Sim.md` §24, `README.md`, `breakdown.md:154-174`, `AGENTS.md` (60 строк), `audit.md` (2 отклонения задокументированы), `game-evidence.md`; `slop`-запреты (`·`/`—`) в новых строках не встречаются.
- Артефакты: `D:\Temp\gw_sim_50h_031.json` (`stateHash=c09df292ffa35231`, `invariants=0 negative=0 nan=0 outside=0`, `per1000=0.4711/1.0909`, числа `MARKET`; 8.3/8.4-метрики тождественны `gw_sim_50h_030.json`), `D:\Temp\longrun\gw85_sim50h.log` (`DETERMINISM ok`), `gw85_market.log` (22 шага, Early/Middle, rep-гейт, 25000/12500, `superEngine=true`), `gw85_final_smoke.log` (30/0, v5->v6, adopt 83/0, `MARKET`/`COMPANY`/`SCENE`=0), DLL 446976/401408 Б SHA256 `FB80A744...`/`DED4CE37...`, dev-строк в `src/` и обеих DLL = 0.
- Не проверено: сборка и тесты не запускались (запрет задания); G2-перемер не требовался (кадровый путь не менялся, обосновано `audit.md:12`).
