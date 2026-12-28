# Score slice C (этап 6), раунд 1

Модель: `opencode-go/deepseek-v4.1-flash`, свежий контекст, read-only. Код `1821874`, доки `5ea3d43` + правки рабочего дерева.

## Оценки

| срез | полнота 30% | работает 25% | швы 20% | тесты/улики 15% | доки 10% | итог |
|---|---:|---:|---:|---:|---:|---:|
| этап 6 | 87 | 85 | 87 | 90 | 60 (кап за unfixed major) | **84** |

## Вердикт

- 6a-6d закрыты в заявленном объёме (стратегические записи/события): фракции и матрица вражды (`FactionModel.cs:102-110,199-210`, `Tech_Factions.md:7-49`); ИИ (`StrategicAI.cs:28-36,83-135,158-182,277-315`, T49/T50 на месте); территории (`TerritoryState.cs:146-157,284-346`); война (`WarState.cs:119-167,228-381`, О-7 порог <40% 7200 тиков и `MinCapitulationTick=36000`, mother-ship -15%, песочница О-8 `ConvertToPirates`, pinned-записи и сброс приказов); тюнинг/валидация (`GlobalWarState.cs:490-511,539-584,185-380`).
- DoD 6e подтверждён записанным артефактом: `D:\Temp\gw_sim_50h_016.json` существует и совпадает с доками (`stateHash=2741607726d7038b`, `invariants=false`, `stationBuilt=60 stationDestroyed=60 stationCaptured=404 sectorCaptures=137 resettles=30 capitulations=1 capitulationTick=54907 winner=0 maxFullControlTicks=7200 fronts=14`); SHA256 `build\mod\*.dll` совпадают с `audit.md`.
- Швы этапов 1-6 состыкованы: карта (`MapDescription.cs:43-58`, `MapSelectionInfo.cs:193-235`, `WarMapGui.cs:1458-1503`), сим (`GlobalWarSimModeManager.cs:28-49`), адаптер (`StrategyAdapter.cs:252-268,344-359`), радар (`RadarRuntime.cs:188-190,919-920`), сейв v4 (`GlobalWarState.cs:668-703,726-792,962-977`).
- Не сделано и честно отложено (этап 7+): физические станции и станции игрока в `PlayerAssets`, реальная охота, mother-ship с вызовом `NotifyMotherShipLost` (в `src` нет вызовов), UI новостей/репутации в ценах, кооп-синхронизация; в рантайме из О-9 подключён только `AttackedFaction` (`StrategyRuntime.cs:2280-2293`); всё помечено в `Tech_Factions.md:51-53`, `Tech_War.md:124`, `audit.md:15`.
- Отдельной приёмки владельцем у этапа 6 нет: `roadmap.md:369`, `Owner_Feedback_2026-12-26.md:159-165` - только ответы 16:06, строки «принят» нет; T49/T50/T51 в игре - ручные; G1 только на 14 патчах.
- Главный пробел - незакрытый гейт 10: `scorecard.md` отсутствовал (закрывается этим раундом).

## Найдено blocker/major: 1 (доки/честность, процесс)

- major `audit.md:55` (+`AGENTS.md:17`, `specs/012-stage6/audit.md:56`): `scorecard.md` упомянут как готовый артефакт гейта 10, файла нет (фикс: записать `scorecard.md`).

## Minor/nit

- minor `docs/Tech_War.md:20`: «флот получает `EnRoute` к станции» - код ведёт защитника на позицию атакующего (исправлено в рабочем дереве).
- minor `tests/GlobalWar.SimHarness/Program.cs:846-848`: инвариант принимал владельцем сектора любую известную фракцию 2..5 (исправлено в `deaae86`: только `{-1,0,1}` = `ComputeOwner`).
- minor `StrategyRuntime.cs:2280-2293` / 50ч JSON (`playerThreat:0, playerActions:0`): О-9/О-10 ни разу не прогнаны end-to-end в 50 ч (только юнит-тесты; `SimHarness` не подаёт `PlayerAssets`) - отложено, вне объёма 016.
- nit: 351 атрибут `[Fact]/[Theory]` (336 `[Fact]` + 15 `[Theory]`) + 80 `[InlineData]` = 416 на момент оценки.

## Не проверено

`build.ps1`/`dotnet test`; живой запуск игры и `.test-run` лог (по `game-evidence.md`); T49/T50/T51 в игре; миграция v3->v4 в игре после 016; `records_016`/`stage7_016` JSON не открывались; `RadarTests`/`Iteration015Tests` построчно не читались.
