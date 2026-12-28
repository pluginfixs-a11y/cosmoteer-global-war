# Score slice D (швы 1-6, тесты, перф, доки, честность), раунд 1

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only. HEAD `5ea3d43` + uncommitted доки-фиксы, код `1821874`.

| срез | completeness | works | seams | tests | docs |
|---|---:|---:|---:|---:|---:|
| D | 86 (30%) | 88 (25%) | 86 (20%) | 84 (15%) | 82 (10%) |

Взвешенный итог среза D: **86**.

## Evidence

- Полнота: `reports/INDEX.md` - 82 находки T01-T82 (9 hy4 + 8 iceman), 1 blocker T05 и 15 major в плане; 11 отложенных с причиной (`audit.md` §2). Проверено в коде, что major починены: T17 `MapDescription.cs:56`+`MapSelectionInfo.cs:329`; T49/T50 `StrategicAI.cs:60,158,288+`; T45/T12 `GlobalWarState.cs:167,344,790,972-976`; T29/T67 `StrategyRuntime.cs:2507-2600`; T77 `build.ps1:31-44`; T79 `gw_stage7_016.json` `syntheticContract:true`; T78 частично.
- Открытый артефакт: `scorecard.md` отсутствовал; drift-отчёты и правки доков были незакоммичены (закрывается этим раундом).
- Работает: 4 раунда deepseek (`deepseek-review-1..4.md`): финально 0/0, 1 minor и 3 nit закрыты в `1821874`; открыт только nit про `RadarSystem.ApplyConfigIfChanged` (недостижим через GUI).
- Швы: динамическая вражда протянута в 5 швах (`StrategicAI.cs:60,158`, `StrategySim.cs:288,698,894`, `RadarRuntime.cs:188-191,919-920`, `MapDescription.cs:56`, `GlobalWarSimModeManager.cs:45`); Boost/T05 (`BoostPatches.cs:245-275`, `BoostNetwork.cs:28-96`, `BoostNetRulesTests.cs`); сейв v4 (non-Main money=0, v4 Observer строго, DevShow и legacy нормализуются; owner `{-1,0,1}` = `ComputeOwner`); smoke-лог `.test-run` подтверждает загрузку v4-сейва.
- Тесты/улики: 416 сверено с исходником (336 `[Fact]` + 80 `[InlineData]`); JSON совпадают с доками (base `c98e0011f33f85b1` 0.0466/0.1545; 50ч `2741607726d7038b` 0.1251/0.4209; records `bd6f248d064281ea` 0.3590/1.2072; stage7 `c5fe5b5417b35c1d`); SHA256/размеры `build\mod` совпадают с `game-evidence.md`.
- Пробелы (задокументированы): runtime/GUI/network без юнит-тестов; смоук только грузит v4-сейв; G1 на 18 патчах не перепроверялся.
- Доки/честность: AGENTS.md 60 строк; приёмка не выдумана (этап 6 без отдельной приёмки, G1 только на 14 патчах, этап 7 не начат); `Tech_Mode/War/Sim` поправлены про v4 DevShow; `README:13` исправлен.
- minor `docs/Tech_Mode.md:124`: «BoostPatches.AllowMPInput … только для GlobalWarGameModeManager» противоречил T05 (исправлено в рабочем дереве).

## Найдено blocker/major

0 в коде/доках. Процессный major: отсутствие `scorecard.md` при ссылках на него (закрывается этим раундом).

## Не проверено

`build.ps1`, `dotnet test`, `SimHarness` не запускались (416 подсчитано по атрибутам); SHA `build\mod` сверен с game-evidence без пересборки; живая игра/MP 2 ПК/Creative -4/клики радара и карты/T49-T51 в игре - только по `game-evidence.md` и `.test-run` логу.
