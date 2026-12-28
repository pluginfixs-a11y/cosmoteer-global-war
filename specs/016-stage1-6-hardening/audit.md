# Аудит итерации 016: закрыть и состыковать этапы 1-6

Дата: 28.12.2026. Ветка `main`. База: `075a85c` (`origin/main` на старте). Итог: `1821874`.

## 1. Базовая сверка

- git: `main` = `origin/main` = `075a85c`, дерево чистое. Git уже был - новый не заводился.
- build.ps1: зелёный; 383/383 тестов; `GlobalWar.dll` 323584 Б, `A_GlobalWarCore.dll` 251904 Б; PATCHES 18 (смоук 015 21:52).
- SimHarness baseline: 50 ч `D:\Temp\gw_sim_50h_016_base.json`: `stateHash=c98e0011f33f85b1`, avg 0.0466 / p99 0.1545 мс, `stationBuilt=60 stationDestroyed=60 stationCaptured=340 sectorCaptures=137 resettles=29 capitulations=1 capitulationTick=54907 winner=0 maxFullControlTicks=7200 fronts=11`; `--stage7-loop --hours 1 --determinism`: `realBattles=1 invariants=0`, `c5fe5b5417b35c1d`, DETERMINISM ok.

## 2. Волна 1 (17 read-only отчётов) и triage

- Модели: половина багхантеров/quickwins - `opencode-go/iceman-contributor-free`, половина - `opencode-go/hy4-flash`; `beam-contributor` не использовался.
- 17 отчётов в `reports/`: 9 на `hy4-flash` (`hy4-02-stage2-coop.md`, `hy4-04-stage4-world-map.md`, `hy4-06-stage5-runtime.md`, `hy4-08-radar-gui.md`, `hy4-10-stage6-ai-war.md`, `hy4-12-seams-123.md`, `hy4-13-seams-456.md`, `hy4-15-quickwins-gui.md`, `hy4-17-docs-vs-code.md`), 8 на `iceman-contributor-free` (`iceman-01-stage1-base.md`, `iceman-03-stage3-mode.md`, `iceman-05-stage5-core.md`, `iceman-07-radar-core.md`, `iceman-09-stage6-factions.md`, `iceman-11-save-v4-real-battle.md`, `iceman-14-quickwins-core.md`, `iceman-16-tests-perf-harness.md`); сведены в `reports/INDEX.md`: 82 находки T01-T82.
- T01/T48 признаны не дефектами. Отложены (не автоматические дефекты, вне объёма или без влияния на принятое поведение/стык 1-6): T02, T04, T26, T35, T36, T55, T56, T66, T70, T75, T81. Этап 7 (7.0/G2, физические станции, живой мост боя/PlayerAssets-станции, mother-ship, перф-архитектура, UI фракций, полный кооп) не начинался.
- В план вошли blocker 1 (T05) и major 15 (T06, T07, T11, T17, T29, T41, T45, T49, T50, T51, T60, T65, T77, T78, T79, части T31/T53), quickwins/minor - безопасные и нужные для стыковки.

## 3. Goldfish плана (до реализации)

- 3 свежих `reviewer` на `opencode-go/hy4-flash`: `reports/goldfish-plan-1.md`, `goldfish-plan-2.md`, `goldfish-plan-3.md` - 3 major (A3 ломал `Iteration015Tests.cs:527,544`; `EnsureSaveJson` throw ломал прямой `SaveTo` без префикса; `Task.FromResult` без using + `Reacted` стирался `GameGui.cs:813`), все внесены в план.
- Повторный проход: `reports/goldfish-plan-repass-1.md` - blocker/major нет (3 minor); `reports/goldfish-plan-repass-2.md` - 1 blocker (`((GuiRoot)game.Gui)` не компилируется: `GameGui : GuiRoot<LayoutBox>`; исправлено на `((GuiRoot<LayoutBox>)game.Gui).Reacted`, сверено с `GuiRoot.cs:100,210`, `GameGui.cs:48`), 4 minor (имя `WarState.Tick`, `SetCurrentGame` до ранних return, `bound`, `using Halfling.Network`, `Program.cs:504-523` = `RunStage7Once`) - внесены.

## 4. Реализация (батчи)

- `cc4efbf` - батч A+B, код (66 файлов). Core: `StrategicAI` T49/T50 (вражда к игроку через `WarSystem.IsHostile`; после O-8 победитель атакует пиратские станции), `WarState` T47 (0 контрольных точек не капитулирует), `TerritoryState` T52 (`share <= 0` без фейковых `SectorResettled`), `MapDescription`/`MapSelectionInfo` T17/T69, `HexSectors` T22, `StrategySim` T24/T25/T28/T46/T54, `StrategyInitializer` T28, `StrategyMaterializationPlanner` T27, `StrategyProtocol` T71, `StrategyRuntimeRules` T29, `RadarSystem`/`RadarView`/`RadarTypes` T37/T39/T42/T43. Мод: `GlobalWarState` T12/T45/T58, `BoostConfig` T13, `GlobalWarModeManager` T11/T12/T16/T31, `BoostPatches` T05/T08/T31/T51/T64, `DamageAttribution.cs`, `BoostNetwork`/`BoostNetRules` T06/T09/T10, `ModEntry` T06/T60, `BoostGui` T06/T73, `GlobalWarSettingsGui` T06/T14, `BoostManager` T03, `BoostState`/`Limits` T64, `MPStrategyInputV1` T08, `StrategyRuntime` T29/T30/T31/T32/T33/T34/T51/T57/T65/T67, `RadarGui`/`RadarRuntime` T37-T44/T68/T72/T74, `WarMapGui` T20/T21/T23/T74, `AsteroidFieldLod` T18/T19, `scripts/build.ps1` T77, `SimHarness` T59/T79/T80, строки ru/en +3 (213/213).
- `8551305` - батч C: тесты `Iteration016Tests.cs`, `BoostNetRulesTests.cs`, `StringsParityTests.cs`, дополнения `StrategicAITests.cs`, `Iteration015Tests.cs` (410/410).
- Доки (`623affa`): `AGENTS.md` (60 строк), `README.md`, `mod/mod.rules`, `docs/Tech_Coop.md`, `Tech_War.md` (§17), `Tech_Factions.md`, `Tech_Radar.md`, `Tech_Mode.md`, `Tech_World.md`, `Tech_Base.md`, `Tech_Sim.md` (§16), `Tech_Perf.md`, `docs/plans/roadmap.md` («Статус на 28.12.2026»), пометки в `docs/Cosmoteer_Global_War_Vision_v1.md`, `specs/015-fix-all-bughunts/plan.md:19`, `specs/012-stage6/audit.md`.
- Временных хуков и новых Harmony-целей нет: `PATCHES applied=18 failed=0`.

## 5. Ревью deepseek (модель `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only)

- Раунд 1 (батч A - `reports/deepseek-review-1.md`, батч B - `deepseek-review-2.md`): A - 0 blocker/major, 4 minor + пробелы тестов; B - 1 major (T05 не работал в Creative по умолчанию: `CreativeGameModeManager.GetInitHumanPlayerIndex` = -4, а `AllowInputPostfix`/`RequestToggle`/`Execute`/`BoostGui` отбивали отрицательный индекс) + 5 minor.
- Раунд 1 фиксы (`623affa`): Creative sentinel -4 (SP вход как есть, MP - sentinel только для `CreativeGameModeManager`), `RadarSystem.Step` `prevSweep` при NaN `LastStepTime`, `DamageAttribution` сброс при source < 0, `BoostConfig.LoadOrCreate` try/catch записи миграции, `GlobalWarState.Deserialize` нормализует v4 DevShow money (Observer v4 остаётся строгим), `ModEntry.ClearCurrentGame` в `GlobalWarModeManager.Dispose`, `RadarRuntime.ApplyConfigIfChanged` сброс `_initLogged/_lastBestKey`, `StrategyRuntime.RunPass` rollback+`_matJob=null` в catch, finite-guard `RecordPlayerAction` в `SyncRegistry`; тесты T22/T46/T54/T50(ConvertToPirates)/DevShow v4 (415/415).
- Раунд 2 (`reports/deepseek-review-3.md`): 1 major - в Creative корабли несут `Metadata.PlayerIndex = 0` (`PlaceShipState.GetShipPlayerIndex`/`NewShipState`), поэтому равенство `ship.Metadata.PlayerIndex == playerIndex` не проходит при `-4`; фикс `BoostNetRules.IsShipAuthorizedForBoost` (в Creative только `commandableBySender`), `BoostGui.IsOwnedByLocal`, наблюдатель Creative MP не получает GUI (`TryGetHumanPlayerIndex(NetManager.LocalPlayerID)`), `_forceStep = true` в `ApplyConfigIfChanged`, `prevSweep` при NaN через `SweepDegreesFor(..., ctx.Time - dt, t)`, лог `STRAT job error` в `RunPass`, тест T50 проверяет `FleetId/Ships` пиратов (416/416).
- Раунд 3 (`reports/deepseek-review-4.md`): 0 blocker, 0 major, 1 minor (в Creative `HandleToggle` создавал состояние/вешал drag до `IsEligible`), 3 nit. Починено (`1821874`): `BoostManager.HandleToggle` проверяет `IsEligible` первым и пишет `LogOnce`; `IsShipAuthorizedForBoost` получил явный `creativeMode`; `ApplyConfigIfChanged` перенесён после MP-выхода в `RadarRuntime.Update`; тест на `-4` вне Creative. Nit про сброс sweep-настроек на лету не трогался (GUI таких полей не меняет, недостижимо).

## 6. Финальные гейты (сборка `1821874`)

- `pwsh -File scripts\build.ps1`: зелёный; **416/416** тестов; SimHarness smoke ok (`--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`); `PATCHES` остаётся 18.
- 50 ч (`D:\Temp\gw_sim_50h_016.json`, `--hours 50 --seed 123456789 --radius 425000 --determinism`): `stateHash=2741607726d7038b`, `DETERMINISM ok`, `invariants=0 negative=0 nan=0 outside=0`, `stationBuilt=60 stationDestroyed=60 stationCaptured=404 sectorCaptures=137 resettles=30 capitulations=1 capitulationTick=54907 winner=0 maxFullControlTicks=7200 fronts=14 shareA=0.932 shareB=0.068 capitulatedA=0 capitulatedB=1`, `tickAvgMs=0.1251 tickP99Ms=0.4209 tickMaxMs=25.9814 per1000AvgMs=0.3417 per1000P99Ms=1.1500`. DoD этапа 6: 137>=10, 60/60>=1/1, капитуляция 54907>=36000, maxFullControlTicks=7200<=7200, инварианты 0. Хвост партии изменился из-за T50 (`stationCaptured` 404 против 340, `fronts=14`), pre-capitulation не менялся (тик 54907 тот же).
- `--records 1000 --hours 1 --determinism` (`D:\Temp\gw_sim_records_016.json`): `tickAvgMs=0.3590 tickP99Ms=1.2072 per1000AvgMs=0.4038 per1000P99Ms=1.3579`, `stateHash=bd6f248d064281ea`, `DETERMINISM ok`; бюджет DoD <=1 / <=5 мс выполнен.
- `--stage7-loop --hours 1 --determinism` (`D:\Temp\gw_stage7_016.json`): `realBattles=1 invariants=0 syntheticContract=1 stateHash=c5fe5b5417b35c1d`, `DETERMINISM ok`.
- Смоук `.test-run` (2 сессии: 15:14-15:17 и финальная 15:30:58-15:32:15): `PATCHES applied=18 failed=0`, `BOOT ok`, `MODE loaded schemaVersion=4`, `GUI installed`, `RADAR gui/reset/init`, `STRAT adopt tagged=106 stale=0`, `STRAT cmd`, `BOOST ai start`, ошибок 0 - подробно `game-evidence.md`.
- `install-mod.ps1` при закрытой игре: бэкап `settings.rules.bak-globalwar-20261228-153304`; `GlobalWar.dll` 330240 Б SHA256 `392F9A4C2349C59FF32E1A0AAE4E48224A5695C98B1D49B3BCA9D0132A0BE70B`; `A_GlobalWarCore.dll` 253952 Б SHA256 `27E327605FC067E4BED194A78DD57DFA528B9F7E878FAFB31BD7BF7F396BCC0A`; совпадают с `build\mod`.
- Строки ru/en: 213/213, `StringsParityTests` (паритет ключей/плейсхолдеров, запрет `·`, `—`, эмодзи в строках игрока).
- `AGENTS.md`: 60 строк; `Tech_*` обновлены; `spec-kit` не ставился (существующий проект, спеки итераций в `specs/`, `.specify/` нет).

## 7. Отложено / не проверено

- `audit.md` §2 отложенные T02, T04, T26, T35, T36, T55, T56, T66, T70, T75, T81 (не блокируют принятое поведение и стык 1-6; подробности - `reports/INDEX.md`).
- Ручная проверка владельцем (не автоматизируется): MP 2 ПК на 18 патчах (буст в Career/Creative SP/MP, `tuning-mismatch`, блок настроек в MP), буст в Creative по умолчанию, клик по панели радара и fade панели/СПО при карте войны, повреждённый сейв без `StateJson` (на копии профиля), T49/T50/T51 в живой игре (ИИ после капитуляции, пиратские цели, репутация за урон рядом с игроком), новая игра с этапом 6.
- G1 (`docs/Tech_Coop.md`) подтверждён владельцем 25.12.2026 на сборке с 14 патчами; на 18 патчах не перепроверялся.
- `map selections`: ветка `remaining < 0` в `MapSelectionInfo.BuildControlShares` недостижима при <= 6 фракциях (защитная, тестом не покрыть).
- Оценка этапов 1-6 - `scorecard.md` (4 независимых reviewer deepseek).
