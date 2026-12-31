# Багхант 7.6-prewave: индекс находок (15 агентов, база `b696ce8`)

Агенты: `opencode-go/iceman-contributor-free` (у каждого свой `reviewer` на той же модели). Отчёты: `reports/iceman-01..15-*.md`. Всего 67 находок: 0 blocker, **15 major**, 43 minor, 8 quickwin, 1 nit (+1 исключена как false его же reviewer). Главная сессия сверила все major с исходником; статусы: **fixed** (в этом коммите), **fixed-7.6** (закрыто правками 7.6 до триажа), **false** (опровергнуто кодом), **deferred** (в `audit.md` с причиной). Итог: 45 fixed, 21 deferred, 1 false; все 15 major закрыты.

| ID | Severity | Место | Суть | Статус |
|---|---|---|---|---|
| 01-1 | major | `StrategyRuntime.CommitMaterializeJob` | мёртвый spawned ship: `NotifyShipLost` + не бросать запись-призрак | fixed |
| 01-2 | major | `StrategyRuntime.FlushJobs` | демат без try/catch на сохранении | fixed-7.6 |
| 01-3 | minor | `StrategyRuntime` decode-fail | `_liveRevision++` при очистке битых StateBytes | fixed |
| 01-4 | minor | `CommitDematerializeJob` | throw в коммите оставлял `_dematJob` | fixed-7.6 |
| 01-5 | minor | `CollectAnchors` | stale `_observerAnchorDeband` вне Observer | fixed |
| 02-1 | major | `StrategyRuntime.CommandPinnedShips` | конвой в pending без цели не получал команду | fixed |
| 02-2 | minor | preflight dead-mapping | не сбрасывался `_commandTargets` | fixed |
| 02-3 | minor | `ApplyRealBattleResolutions` | `state.World!` NRE -> guard с логом | fixed |
| 03-1 | minor | `StationLod.FinishStation` | dispose старого `ShipAI` | fixed |
| 03-2 | minor | `StationLod.DematerializeStation` | нет binding: `OnRecordMutated` + чистка failure-карт | fixed |
| 03-3 | minor | `StationLod.AdvanceDematJob` | removed-but-threw без `OnRecordMutated` | fixed |
| 03-4 | minor | `StationLod.StartMaterialize` | stale `IsMaterialized` без binding -> «record missing» | deferred |
| 03-5 | minor | `StationLod.AdvanceDematJob` | `now` до try | deferred |
| 04-1 | major | `GlobalWarState.MigrateV3ToV4` | `RemoveNullProperties` по всему дереву -> default-поля | fixed |
| 04-2 | minor | `ValidateStrategy` | `LastEventId < 0` (в т.ч. пустые Events) | fixed |
| 04-3 | minor | `StrategyProtocol.ValidateDelta` | whitespace JSON -> `IsNullOrWhiteSpace` | fixed |
| 04-4 | quickwin | тесты | кейсы LastEventId/whitespace | fixed |
| 05-1 | major | `AsteroidFieldLod` | `WorldCenter` без try/catch (демат/эвикция) | fixed |
| 05-2 | major | `AsteroidFieldLod` | `Sim.Ships.Remove` без try/catch | fixed (retry, не теряя слот) |
| 05-3 | minor | `SpawnRock` | reject не удаляет объект, `Rules==null` | deferred |
| 05-4 | minor | `_destroyedRocks` | не в сейве (респавн после load) | deferred (схема) |
| 05-5 | minor | `giantPending` | резерв 8 слотов после сбоя спавна | deferred |
| 05-6 | quickwin | `OnGameStarting` | `_rules.Clear()` | deferred |
| 06-1 | major | `CombatPatches` sun-heat | destroyed ship в 30-км ray-loop | fixed |
| 06-2 | major | `CombatPatches` sun-heat | NaN/Inf геометрия в ray-loop | fixed |
| 06-3 | minor | `CombatRules` | `±Inf` в `BeamRangeT`/`LerpFullToOnePercent` | fixed |
| 06-4 | minor | `CombatRules.SunHeatScale` | `-Inf` = 100% жар | fixed |
| 06-5 | minor | `ClampCoveragePostfix` | x4 coverage для всех оружий | deferred (задокументировано, решение) |
| 06-6 | minor | `CombatPatches` crew-kill | нет per-crew guard | fixed |
| 06-7 | quickwin | `CombatRuntime` | fallback origin documented | deferred |
| 07-1 | major | `BoostManager.Tick` | Active/Charging залипает при `!IsEligible` | fixed |
| 07-2 | minor | `BoostManager` rewind | ForceIdle без restore shields/AiStarted | fixed |
| 07-3 | minor | `TryStartAiBoost` | «не BindDrag» — опровергнуто (`BindDrag` уже на 702) | false |
| 07-4 | minor | `BoostMath`/`MassOf` | NaN mass | deferred |
| 07-5 | minor | `BoostManager` flight assist | NaN position/target | deferred |
| 08-1 | major | `RadarRuntime` no-observer | нет `ResetStepState` (stale LastStepTime/Sweep) | fixed |
| 08-2 | minor | `RadarRuntime` no-observer | `_lockStates/_lockSeen`, ложный `released reason=lost` | fixed |
| 08-3 | minor | `RadarShipScanner` | signature по `Parts.Count` | deferred |
| 08-4 | minor | `ApplyConfigIfChanged` | не чистились `_lockStates/_lockSeen/_contactLog/_rwrLog`/картинка | fixed |
| 08-5 | minor | `RadarRuntime` MP-disable | не чистились `_lockStates/_lockSeen` | fixed |
| 09-1 | minor | `RadarGui` панель | клик внутри панели съедает hit-test контактов | deferred |
| 09-2 | minor | `RadarGui.ViewUiRect` | fallback 1920x1080 | deferred |
| 09-3 | quickwin | `RadarGui` кнопка режима | клик по выключенной кнопке потребляется | deferred |
| 10-1 | minor | `mod/strings` | дубль `FactionNeutral` (RU разный текст) | deferred |
| 10-2 | minor | `mod/strings` | дубль `UnitKm` | deferred |
| 10-3 | minor | `WarMapGui.AddInspectorEvents` | пустая строка при `""` | fixed |
| 10-4 | minor | `WarMapGui.OnBeforeFrameInput` | `GetWorld()==null` блокировал Esc/ToggleMap | fixed |
| 10-5 | quickwin | `WarMapGui.FormatDescription` | ловил только `FormatException` | fixed |
| 11-1 | major | `StrategySim.TickContacts` | флот в F:S pending уходил в абстрактный бой | fixed |
| 11-2 | major | `StrategySim` keep-block | F:S пара держалась при кулдауне флота (breaking — исключение) | fixed |
| 11-3 | minor | `StrategySim` station loop | обход станций не по Id | fixed |
| 11-4 | quickwin | `StrategySim` keep-block | foreach HashSet без side effects | оставлено как есть |
| 12-1 | minor | `StrategyInitializer` | нет зазора пиратских флотов при init | deferred (раскладка/хэш) |
| 12-2 | minor | `StrategyRecords.CloneForSave` | null `Factions.Reputation` | fixed |
| 12-3 | quickwin | `BlueprintCatalog.PickForRole` | не используется, игнорирует класс | deferred |
| 12-4 | nit | `StrategyEventText.KindSuffix` | нет явного case `RealBattleResolved` | deferred |
| 13-1 | major | `WorldGenerator.Validate` | short-circuit `tunnelEnds.Add` hid reuse BId | fixed |
| 13-2 | minor | `MapDescriptions.ForSector` | neutral `-1` = «Controlled by Neutral» | fixed |
| 13-3 | quickwin | `WorldGenerator.Validate` | тот же фикс | fixed |
| 14-1 | major | `WarState.ConvertToPirates` | ретаргет конвоев всех фракций на пиратские станции | fixed |
| 14-2 | minor | `WarState` home флота | отсутствующая запись home не ретаргетилась | fixed |
| 14-3 | minor | `StrategicAI` + `WarState` | сброс приказов охотников/проигравших в pending-паре | fixed |
| 14-4 | minor | `TerritoryState.Initialize` | NaN control | deferred |
| 14-5 | minor | `WarState` pinned loser convoys | их станции не в `pinnedHomes` | fixed |
| 15-1 | major | `SimHarness.Validate.PendingUnitExists` | S-ключи pending-пар | fixed-7.6 |
| 15-2 | minor | `SimHarness` | `--report` не пишется при mismatch детерминизма | deferred |
| 15-3 | minor | `scripts/build.ps1` | payload не требовал `ships\super_engine`/`heavy_grid` | fixed-7.6 |
| 15-4 | minor | `scripts/prepare-test-profile.ps1` | `$yaml` не в `TrustedMods` | fixed |
