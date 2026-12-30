# Багхант 7.1-7.3 (30.12.2026): план правок

Источник: 12 отчётов `reports/` (`INDEX.md`). Цель: убрать реальные лаги карты/игры и швы 7.1/7.2/7.3; тяжёлые перф-рефакторы с игровым визуалом - в 7.7 (перф-гейт) с записью в `audit.md`.

## 1. Оптимизация (чиним сейчас)

1. **WarMap GUI** (`src/CosmoteerGlobalWar/Gui/WarMapGui.cs`, `src/GlobalWar.Core/World/MapHitTest.cs`):
   - hover-хит не каждый кадр: пересчитывать только при движении мыши, смене камеры/видимости/слоёв или раз в 0.1 с (кэш последнего ключа).
   - `MapHitTest.Hit`: один `Dictionary<long, HexSectorState>` по координатам на вызов вместо линейного `HexSectors.FindSector` на каждый кандидат (порядок/приоритеты те же; тесты `MapHitTest*` зелёные).
   - `FindPlayerShip` в `DrawDynamicLayer` кэшировать на кадр (не сканировать `Sim.Ships` дважды).
   - Отложено в 7.7: декупpling static/dynamic кэша от camera center (render-transform или world-space), `IsSectorVisible`/outline линейные поиски - требует визуальной проверки карты в игре.
2. **Радар** (`src/CosmoteerGlobalWar/Radar/RadarRuntime.cs`, `RadarShipScanner.cs`, `src/GlobalWar.Core/Radar/RadarScanBudget.cs`):
   - `PriorityTtlSeconds` 0.5 -> 2.0 (урон/ремонт инвалидируют кэш через `InvalidateScan`); поправить ожидания `RadarTests` (TTL-тесты).
   - `RadarShipScanner.Scan`: кэш `IsControlRoom` по объекту `PartRules` (reference-equality), без `part.Rules.ID.ToString()` под локом на каждый сенсор.
   - `InvalidateScan` из патча урона (может прийти из воркера) -> `ConcurrentQueue<Ship>`; дренаж на главном потоке в начале `RadarRuntime.Update` (до сканов): удаление `_scanCache[key]`; в `ScanAndCache` пишется только главный поток - нет гонки и потерянной инвалидации (Goldfish 01 major 2).
   - Отложено в 7.7: кэш `InNebula`, инкрементальный индекс `RadarSystem`, батчинг GUI (силуэт/панель/карточка), метрика GUI.
3. **Стратегия runtime** (`src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs`, `src/GlobalWar.Core/Strategy/RealBattleTracker.cs`):
   - `LiveRecordBinding.UnitKey` (строка `F<id>`/`C<id>`) предвычисляется при bind (Adopt/Commit/Normalize) и переиспользуется в `SyncRegistry` каждый кадр; список `materializedKeys` - переиспользуемое поле (clear); `RealBattleTracker.Sync` переиспользует внутренние HashSet (clear) вместо `new` каждый вызов.
   - pending-ключи в `CommandPinnedShips` и `CollectBytesRecords`/`PruneStateBytes`: один `HashSet<long>` из `PendingPairs` (`MaterializationPlanner.Key`), без `IsUnitInPending` (Substring на каждую пару). `IsUnitInPending` удалить, если не осталось вызовов.
   - `LogTick`: ранний выход `if (_lastLoggedEventId >= strategy.LastEventId) return;` перед циклом.
   - Отложено в 7.7: scratch-коллекции `TickContacts`/`RunPass`, async `RebuildCache`, индекс `AdoptExisting`.
4. **Логи/буст/патчи** (`ModEntry.cs`, `BoostManager.cs`, `BoostPatches.cs`, `CombatPatches.cs`, `CombatRuntime.cs`):
   - `ModEntry.Log`: `lock` на запись + `lock (LoggedOnce)` (устранить sharing violation и гонку HashSet).
   - `BoostManager.Telemetry`: per-ship `TELEMETRY` и `BOOST`-строки только для `ship.IsHumanPlayerShip` (или если включён отладочный флаг конфига `Boost.DebugLog`? нет - проще human-only; AI-телиметрия убрана).
   - `BoostManager.IsEligible`: статический кэш `ReactorCategoryId`.
   - `CombatPatches`:
     - `IgnoreShipTypes` + `ship.Rules.IsAsteroid` (giant `globalwar.giant_asteroid` не крутит солнечные raycast'ы).
     - `DoSunRaycast`: `[ThreadStatic]` контекст (`_rayShip/_rayLocalStart/_rayLocalEnd`) + статический метод-фильтр (без замыкания на каждый raycast); сохранить `endForValidation` до мутации `localEnd` и порядок категорий.
     - `ApplyGwSunHeat`: вместо `ship.Sim.Rand.Direction(arc)` детерминированный `SunHeatRays.AngleRadians(fixedUpdater.FixedUpdateCount, (uint)ship.UniqueID.GetHashCode(), i, near, width)` (Core `Combat/SunHeatRays.cs`, splitmix64 от тика/корабля/номера луча, не зависит от `Sim.Rand`, LOD-спавнов, камеры, FPS); тест `SunHeatRaysTests` (один результат независимо от трат `Sim.Rand`/порядка вызовов).
     - `CombatRuntime.Origins.Add` -> `AddOrUpdate`.
   - `CombatRuntime`: `Origins.Add` -> `AddOrUpdate` (устранить гонку/дубль).
   - Отложено: удаление мёртвого `Thruster.Force` патча (меняет `PATCHES applied=30` и все доки/смоуки - в 7.7/рефакторинг), `ClampCoverage` prefix (нужен профиль/риск).
5. **Мир/стратегия** (`src/GlobalWar.Core/Strategy/StrategyInitializer.cs`):
   - коалиционные флоты: позиция `home + offset(2000..9000)` (те же 2 draw rng); если не открыта - детерминированное кольцо вокруг дома (радиусы 2000..9000 шаг 1000 x 72 угла, без новых трат rng): `>= SunSafeRadiusMeters`, вне всех полей `>= field.RadiusMeters + 1500` (giant внутри поля), вне тел `>= body.RadiusMeters + 1500`, `<= maxR`; не нашлось - исключение (fail-closed).
   - пиратские флоты: намеренно внутри полей; `dist` от центра поля `>= GiantMaxOffset(field) + GiantSpawnRadiusMeters + 1600` (запас на формацию/блокировку) и `<= max(4000, minDist+500)`, `>= SunSafeRadiusMeters`, `<= maxR`; при промахе - детерминированное кольцо углов (72) на допустимых радиусах.
   - Home-конвой: радиальный +20 км; если не открыт - то же детерминированное кольцо вокруг HomeSpawn (вне полей +1500, тел +1500, `>= SunSafeRadiusMeters`, `<= maxR`).
   - Тесты `StrategySeamTests`: на 100k/300k/425k/600k × 3 сида: коалиционные флоты и home-конвой вне полей/тел и `>= SunSafeRadiusMeters`, все флоты `<= maxR`, пиратские флоты с зазором от giant-слота (`>= GiantMaxOffset + GiantSpawnRadiusMeters + 1600`) и внутри поля; проверка после fallback; тест детерминизма `AsteroidFieldLayout.Generate` на всех 34 полях x 2 сида. `StrategyHash`/50 ч хэш изменится осознанно (зафиксировать в `docs/Tech_Sim.md`/`audit.md`).
6. **Скрипты/доки/правила**:
   - `scripts/build.ps1`, `install-mod.ps1`, `prepare-test-profile.ps1`: в обязательные проверки добавить `doodads` (и `ships/giant_asteroid` в build), чтобы отсутствие 7.3-ассетов ловилось до смоука; `build.ps1` чистит `*.pdb`/`*.deps.json` в `build\mod`.
   - `mod/doodads/giants/*.rules`: `HideInCreativeMode = true` (поле `DoodadRules.HideInCreativeMode` подтверждено декомпилом); ассерт в `GiantAsteroidRulesTests` по всем 8 рудам; `HideInCreativeMode` на всех 8 doodads.
   - `WorldSpawner` MP-fallback: после `SpawnAt` сверять `rockShip.Rules.ID == AsteroidFieldLayout.ShipRulesIdFor(spec)` (иначе исключение -> `RollbackSpawned`).
   - `docs/Tech_Grid.md:47` пометить снимком 7.1 (или актуальные числа 7.3+); `specs/019-stage7/breakdown.md:80` пометить «InstantKillRadius=10 км» ложным (750/1875 м); `docs/Tech_Combat.md` - детерминизм лучей жара и `IsAsteroid`; `docs/plans/roadmap.md` - статус 7.4 (уже).
   - `GlobalWarModeManager.cs:184`: `stages 4-6, 7.1-7.3`.

## 2. Отложено (с причиной, в `audit.md`)

- WarMap static/dynamic кэш от камеры (pan/zoom rebuild) - 7.7: нужен render-transform/world-space рефактор и визуальная проверка карты в игре; сейчас - hover/хит-тест/игрок.
- Радар: `InNebula` кэш, инкрементальный индекс/сетка `RadarSystem`, батчинг GUI (силуэт/панель/карточка), метрика `RADAR gui ms` - 7.7 (перф-гейт G2; нужны игровые замеры/визуал).
- LOD-скан-проходы, lazy `BuildBlockers`, кэш `WorldRadarSources` - 7.7 (4 Гц, профиль не снят).
- Уничтоженные камни/giant в сейве (`_destroyedRocks`) - 7.5/8: требует схему v5 (`MigrateV4ToV5`), добыча/экономика - этап 8; 7.4 заморозил v4.
- `TickContacts` scratch, async `RebuildCache`, `AdoptExisting` индекс, SettingsGui JSON-кэш, BoostGui params, `RunPass` scratch - 7.7 (GC/профиль).
- Мёртвый `Thruster.Force` патч (30->29), `ClampCoverage` prefix, `FlushJobs(game==null)`, preflight stale cleanup - 7.7/низкий риск.
- MP-fallback старых unversioned камней (pre-7.3 MP save) - этап 13 (MP LOD).
- Префлайт giant-правил (`AsteroidFieldLod.cs:191-199`): при отказе тегированные камни не адоптируются и не чистятся - отложено (fail-closed LOD выключен целиком; чистка мирных кораблей при сломанном пакете правил - 7.7/13).
- `RealBattleTracker.CloseForWipedUnits` scratch и кэш делегатов `strengthOf`/`factionOf` - отложено (только кадры гибели, профиль не снят).

## 3. Ворота

`build.ps1` (xUnit + SimHarness smoke), 50 ч `SimHarness` (новый хэш из-за позиций флотов - зафиксировать), смоук `.test-run` (без ошибок, `PATCHES applied=30 failed=0`), `reviewer` (`deepseek-v4.1-flash`), Goldfish drift-check (`hy4-flash`), обновить `audit.md` + `reports/INDEX.md`.
