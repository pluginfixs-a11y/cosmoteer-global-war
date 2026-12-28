# hy4-10: этап 6 (ИИ, территории, война, осады, капитуляция, новости/статистика, DoD 50 ч)

Дата: 28.12.2026. Режим: read-only, по исходникам HEAD `075a85c`; сборка, тесты и игра не запускались.
Самопроверка: запускалась (1 read-only `reviewer`, абсолютные пути + список находок): 6 подтверждено, 1 опровергнуто (NaN в `TerritoryState.Initialize` не достижим на пути миграции: `WorldGenerator.DeserializeJson` не даёт NaN-литералов, а `MigrateV3ToV4` -> `NormalizeStage6` пересчитывает контроль с NaN-защитой до финального JSON/валидации).

## Major

1. **major** | `src/GlobalWar.Core/AI/StrategicAI.cs:144-150` (O-10 после капитуляции)
   Сценарий: A капитулировала (`WarSystem.IsHostile(state,1,0)=false`, `GlobalWarSimModeManager.AreEnemies=false`), но `hostileToPlayer` для B = `!(world.PlayerFactionId==factionId) = true`; при непустом `ctx.PlayerAssets` (в игре его заполняет `FillPlayerAssets`) B каждые 1800 тиков выдаёт `PlayerThreat` + `HuntPlayer` на позицию игрока (фракция A).
   Риск: «война завершена» (О-8) нарушена: победитель продолжает strategic-охоту и новости при отсутствии вражды; `StrategySim.cs:296-311` не перепроверяет вражду для `HuntPlayer`, а реальные корабли A/B уже не враги.
   Фикс: `bool hostileToPlayer = WarSystem.IsHostile(state, factionId, ctx.World.PlayerFactionId) || (ctx.World.PlayerFactionId == factionId && GetReputation(...) <= HostileThreshold);`
   Риск фикса: низкий; тест `AI_PlayerThreat_OwnCoalitionWithHostileReputation_HuntsPlayer` (репутация -50) и `AI_PlayerThreat_ThresholdCooldownAndHuntOrder` сохраняются; нужны тесты «после капитуляции A охота B не выдаётся».
   Проверено: `WarState.cs:95-113`, `StrategySim.cs:296-311`, `GlobalWarSimModeManager.cs:28-49`, `StrategicAITests.cs:131-208`.

2. **major** | `src/GlobalWar.Core/AI/StrategicAI.cs:45-64,262-300` (O-8: пиратские остатки)
   Сценарий: `DecideCoalition` формирует `enemyStations` только из станций противоположной коалиции и очищает их при капитуляции; `DecidePirates` бьёт только станции коалиций; `ConvertToPirates` переводит ВСЕ станции проигравшего во фракцию 2.
   Риск: после капитуляции победитель никогда не атакует пиратские базы (включая бывшие станции проигравшего), а пираты непрерывно рейдят станции победителя, которые восстанавливаются каждые 3 ч; односторонняя вечная война в «песочнице» О-8, расходится с `Tech_War.md:38` («победитель и проигравшие-пираты - враги») и `WarTests.cs:123`.
   Фикс: включать живые станции `FactionModel.Pirates` в `enemyStations` активной коалиции (когда `WarSystem.IsHostile(state, factionId, Pirates)`), с тем же детерминированным `NearestStation`.
   Риск фикса: средний, меняет 50 ч динамику/хэш после капитуляции (до неё не меняет) и может снизить число пиратских рейдов; требуется переснять 50 ч и сверить DoD. `TickStationSieges` уже разрешает захват пиратской станции коалицией.
   Проверено: `WarState.cs:294-302`, `StrategySim.cs:864-946`, `StrategicAI.cs:90-121`, `WarTests.cs:115-123`.

3. **major** | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2548-2558,2645-2665` (O-9: ложная атрибуция)
   Сценарий: в `SyncRegistry` при гибели любой записи-known-фракции в радиусе 30 км от локального корабля игрока без доказательства авторства вызывается `RecordPlayerAction(AttackedFaction)`.
   Риск: смерть в чужом ИИ-бою рядом с игроком (или от союзного ИИ) даёт игроку -25 репутации к погибшей фракции, +5 её врагам и -10 контроля сектора; прямое нарушение О-9 «влияние только реальными действиями» и ложные `PlayerAction`/новости.
   Фикс: требовать атрибуцию убийства локальному кораблю игрока (damage-source/last-attacker из сима) либо ограничиться pending-парой, где противоположная сторона содержит локальный корабль игрока; иначе не вызывать `RecordPlayerAction`.
   Риск фикса: средний, нужен надёжный API атрибуции урона в 0.30.5a; при его отсутствии безопаснее убрать вызов до этапа 7 и покрыть Core-тестами.
   Проверено: `FactionModel.cs:325-328`, `TerritoryState.cs:265-267`, `StrategySim.cs:1068-1080`; атрибуции в `SyncRegistry` нет.

## Minor / nit / quickwin

4. **minor** | `src/GlobalWar.Core/Territory/TerritoryState.cs:310-330` + `src/CosmoteerGlobalWar/GlobalWarState.cs:487,498`
   Сценарий: при валидных `ResettlementMinorShare=0` и/или `OwnerControlThreshold=75` `share=0` -> контроль не меняется, но `FullControlTicks=0` и `SectorResettled`/`Stats.SectorResettles++` повторяются каждые N тиков; сектор остаётся 100% навсегда (Q177/DoD).
   Риск: customization через `StrategyTuning` ломает запрет мёртвых зон и заспамит новости. Фикс: в `Tick` при `share <= 0` не эмитить `SectorResettled` (или запретить `ResettlementMinorShare <= 0` в `ValidateTuning`, но это ужесточит диапазон из плана `012/plan.md:119`). Риск фикса: низкий; тест `TerritoryTests.cs:424-437` покрывает только share=25.
   Проверено: `GlobalWarState.cs:480-501`, `TerritoryTests.cs:378-453`.

5. **nit** | `docs/Tech_War.md:11` — утверждает, что радар/СПО не менялись и используют статическую матрицу `RadarGeometry.IsHostile`; противоречит `docs/Tech_War.md:110` (013: динамическая вражда после капитуляции) и `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:187-189,842-843`. Фикс: переписать `:11` про `WarSystem.IsHostile`. Проверено: обе строки + `RadarGeometry.cs:163-168`.

6. **nit** | `docs/Tech_War.md:22`, `docs/Tech_Factions.md:47` (O-10) — обещают силу игрока как «флоты и станции» и заполнение `PlayerAssets` адаптером этапа 7; в коде 015 `StrategyRuntime.cs:551-609` уже заполняет его, но только локальными живыми кораблями (физических станций нет до 7.1/8). Фикс: привести доки к факту. Проверено: `StrategyRuntime.cs:547-609`.

7. **quickwin** | `src/GlobalWar.Core/Strategy/StrategySim.cs:956-957,1038-1039` — `CaptureStation`/`DestroyStation` пишут события/новости через `AddEvent`/`AddNews` (`state.Tick`), а не `AddEventAt`/`AddNewsAt` с явным `tick`, в отличие от остальных путей этапа 6 (решение 012 review round 1). Внутри тика значения совпадают; фикс — передать `tick`, риск нулевой. Проверено: `StrategySim.cs:948-965,1032-1047`.

8. **nit** | `src/GlobalWar.Core/Territory/TerritoryState.cs:170-172`, `mod/strings/{ru,en}.rules:138` — при потере владения сектором (0 -> -1) эмитится `SectorCaptured` с `FactionA=-1`, что локализуется как «Сектор захвачен: Нейтралитет против Коалиция A» (не захват, а переход в спорные). Фикс: отдельный шаблон/формудировка для `-1` (риск: паритет ключей ru/en и тесты). Проверено: `WarTests.cs:196,319`, `StrategyEventText.cs:52-62`.

## Что проверено в исходнике
`StrategicAI.cs`, `TerritoryState.cs`, `WarState.cs`, `StrategySim.cs`, `StrategyRecords.cs`, `StrategyInitializer.cs`, `StrategyTuning.cs`, `StrategyEventText.cs`, `AutoBattle.cs`, `RealBattleTracker.cs`, `StrategyRuntime.cs`, `GlobalWarState.cs`, `GlobalWarSimModeManager.cs`, `RadarRuntime.cs`, `MapSelectionInfo.cs`, `WarMapGui.cs`, `mod/strings/{ru,en}.rules`, `docs/Tech_War.md`, `Tech_Factions.md`, `Tech_Sim.md`, `Owner_Feedback_2026-12-26.md`, `roadmap.md`, `specs/012-stage6/{plan,audit,requirements}.md`, `specs/015-fix-all-bughunts/plan.md`, `tests/GlobalWar.Tests/{StrategicAITests,TerritoryTests,WarTests,StrategyTests}.cs`, `tests/GlobalWar.SimHarness/Program.cs`. Дефекты объёма этапов 7-8/12/13 не учитывались, кроме ломающих принятое поведение 1-6 (нах. 1-3).
