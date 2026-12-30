# Регрессия 7.1/7.2 (world/strategy/save/materialize) — iceman-01

Проверено (код): `WorldGenerator.cs` (SunSafeRadiusMeters=41000, PlacePoint/PlaceAsteroidFields minCenter, FitsInside/FreeOfBodiesAndFields, Generate), `StrategyInitializer.cs` (HasStationClearance, TrySampleBasePosition fallback+field iteration, SampleStationPosition, homeConvoy radial +20km, Create seed path), `StrategyRecords.cs` (Crew default -1), `GlobalWarState.cs` (Crew validator `< -1`, ValidateStrategy), `StrategyAdapter.cs` (CreateShip heat+asteroid+clamp loop/final heat push, AvoidAsteroidOverlap, ApplySummaryFallback), `StrategyRuntime.cs` (roundtrip check), `StrategyRuntimeRules.cs` (RoundtripMatches/CrewToRemove), тесты `WorldGeneratorTests/StrategyTests/GlobalWarStateTests.cs`, `audit.md` (отложенное учтено).

Не повторял отложенное из audit: nested DoEffect/f^2, RMW Intensity, хорда/путь railgun, FPS у солнца, PartHealthChanged без mode-gate, filler heavy_grid коридор, live-прогон 7.3/7.6.

## Находки

[minor] [src/GlobalWar.Core/Strategy/StrategyRuntimeRules.cs:45] — `RoundtripMatches` сравнивает crew точным равенством (`actualCrew == expectedCrew`). После фикса дефолт `ShipRecord.Crew` стал `-1` (сентинел "crew неизвестен/blueprint-only"; `ApplySummaryFallback` пропускает `<0`, валидатор разрешает `-1`). Старый сейв, где поле `crew` отсутствовало в JSON, десериализуется с `Crew == -1`; при восстановлении корабля из `StateBytes` (`StrategyRuntime.cs:1355-1392`, `wasRestored==true`) `oldCrew` будет `-1`, а `probe.Crew` — фактический экипаж восстановленного корабля => сравнение всегда false. Сценарий: загрузка/материализация legacy-сейва без поля `crew` у корабля с `StateBytes` даёт ложный лог `STRAT roundtrip error` и инкремент `_roundtripErrorCount` на каждый restore (сам restore не откатывается). Минимальный фикс: `return MathF.Abs(actualHealth - expectedHealth) <= RoundtripHealthTolerance && (expectedCrew < 0 || actualCrew == expectedCrew);` (не сравнивать crew, когда summary crew неизвестен). Риск фикса: низкий, реальное расхождение при `expectedCrew >= 0` всё ещё ловится. Проверка: код + тест `ShipRecord_DefaultCrewIsMinusOne...` подтверждает новый дефолт/валидацию; путь roundtrip подтверждён чтением `StrategyRuntime.cs`.

## Не подтверждено / без новых багов

- Annulus/radius: `PlacePoint` min=max(0.08R,41000), max=0.84R; `PlaceAsteroidFields` min=max(0.08R,41000+fieldRadius), max=0.82R; при R>=100k min<max. HomeSpawn=max(0.2R,41000). Тесты покрывают 100k/150k/300k/425k/600k/2M/4M.
- Sun clearance: станции/points/fields/homeConvoy/homeSpawn вне 30км (центры/edge как в коде), старые сейвы не отвергаются Validate (есть тест hot point). `CreateShip` давит в heat-safe зону и после цикла (финальный push не может вывести за maxR, т.к. heatSafeRadius=30500+shipRadius << min maxR=90000).
- Determinism: RNG-потоки не менялись (fieldRng отдельный; fallback-сканы без rng). `Normalize/CanonicalJson` без изменений.
- Pirate base guarantee: перебор полей + `TrySampleBasePosition` + fail-closed только при `< Min(PirateBases, fieldOrder.Count)`.
- CreateShip loop: нулевая позиция обрабатывается (`len < 0.01f -> (1,0)`), maxR clamp есть при maxR>0, итераций 6 + финальный heat push; NaN/huge ship radius не реален при валидных данных (гипотеза, не воспроизводил).

## Самопроверка

Nested reviewer (`opencode-go/iceman-contributor-free`) запрошен; ручная сверка находки с исходником выполнена (пути/строки выше).