# Багхант 7.6: тесты + стыковка 7.6 с 7.5/7.2-7.4 (12 агентов, база `5fa9a8f`)

Агенты: `opencode-go/iceman-contributor-free` (у каждого вложенный `reviewer` на той же модели). Отчёты: `reports/iceman-01..12-*.md` (01-06 тесты, 07-11 код/стыки 7.6, 12 сводные пробелы). Всего 62 находки: 0 blocker, **15 major**, 33 minor, 10 quickwin, 4 nit (+2 отозваны/ложные вложенными reviewer: 07-false, 11-retracted, 12-8). Статусы: **fixed** (в этом коммите), **deferred** (в `audit.md` с причиной), **false** (опровергнуто кодом/reviewer). Итог: 47 fixed, 12 deferred, 3 false; из 15 major 14 fixed, 1 deferred (12-3).

| ID | Severity | Место | Суть | Статус |
|---|---|---|---|---|
| 01-1 | major | `StrategyTests` roundtrip | имя обещало materialize/demat roundtrip, тест — JSON+planner | fixed (rename; adapter roundtrip — смоук) |
| 01-2 | major | `StrategyTests.ResolveRealBattle` | нет проверки территории | fixed |
| 01-3 | minor | `StrategyTests.Tick_NearPlayer` | тавтологичный assert автобоя на 2-м тике | fixed |
| 01-4 | minor | `StrategyTests.Contacts_*` | бесполезный `Assert.NotNull(a)` | fixed |
| 01-5 | minor | `StrategyTests.Protocol_*` | дубль `CanApply` | fixed |
| 01-6 | nit | `StrategyTests.StrategyEventText` | имя "SixKinds", не покрыты stage-6 виды | fixed |
| 01-7 | quickwin | `StrategyTests` planner | дубль "pinned inside не материализуется" | fixed |
| 02-1 | major | `Stage76Tests:568` | `PendingGrace` не проверялся roundtrip | fixed |
| 02-2 | minor | `Bugfix76PrewaveTests:268` | нет assert, что `F1:F2` не стала pending | fixed |
| 02-3 | minor | `Bugfix76PrewaveTests:268` | anchor далеко, grace/break пусты не проверялись | fixed |
| 02-4 | minor | `Stage76Tests:444` | silentClose без control-case | fixed |
| 02-5 | minor | `Stage76Tests:147` | no-op pinned setup/asserts | fixed |
| 02-6 | quickwin | `Stage76Tests:568` | объединить с 02-1 | fixed |
| 03-1 | minor | `GlobalWarStateTests:351` | stale имя миграционного теста | fixed |
| 03-2 | minor | `Iteration015Tests:336` | нет изоляции `PendingGrace/PendingBreaks` | fixed |
| 03-3 | minor | `GlobalWarStateTests:608` | `originalTick + 123` вместо литерала | fixed |
| 03-4 | nit | `GlobalWarStateTests:204` | ручной camelCase токена playMode | deferred |
| 03-5 | quickwin | `GlobalWarStateTests:435` | нет теста `LastEventId < 0` | fixed |
| 04-1 | major | `RadarTests:159` | "cap at either" проверял только target | fixed |
| 04-2 | minor | `MapSelectionInfoTests:184` | дубль `Point_HasNoLegacyRadarSentence` | fixed |
| 04-3 | nit | `RadarTests:125` | слабые ассерты SignalStrength | deferred |
| 04-4 | nit | `RadarTests:882` | BeamCrossed wrap смешивает ответственности | deferred |
| 04-5 | nit | `RadarTests:593` | ZeroDt лишний assert | deferred |
| 05-1 | major | `WorldGeneratorTests:506` | fieldless не проверял `Validate` | fixed |
| 05-2 | major | `StationLodTests:88` | не проверялись ID материализованных/вытесненных | fixed |
| 05-3 | minor | `WorldGeneratorTests:149` | StaticHash "RadarActivity" не мутируется | fixed (rename) |
| 05-4 | minor | `AsteroidFieldLayoutTests:200` | имя `NotSpawnedIn005` без assert | fixed |
| 05-5 | minor | `AsteroidFieldLayoutTests:16` | не сравнивались SpawnRadius/OreName/IsGiant | fixed |
| 05-6 | quickwin | `AsteroidFieldLayoutTests:93` | тавтология `rNorm >= 0` | fixed |
| 05-7 | quickwin | `GiantAsteroidRulesTests:61` | тавтология длины + повторное чтение | fixed |
| 05-8 | nit | `AsteroidFieldLayoutTests:59` | дубль assert count >= 250 | fixed |
| 06-1 | minor | `BoostMathTests:88` | `Assert.False(x == false)` | fixed |
| 06-2 | quickwin | `TerritoryTests:263` | бесполезные NotNull | fixed |
| 06-3 | minor | `WarTests:428` | tie-break под именем LowerEffectiveShare | fixed (split) |
| 06-4 | quickwin | `BoostMathTests:268` | дубли CanStart | fixed |
| 06-5 | minor | `StringsParityTests:56` | порядок ключей ru/en | deferred (конвенция) |
| 06-6 | nit | `StringsParityTests:82` | слабый required-keys тест | deferred |
| 07-1 | major | `StrategySim.cs:662` | prune station-pair не считал живую нематериализованную станцию | fixed |
| 07-false | - | `StrategySim.cs:2188` | v5 mid-break save/load — гипотеза не подтверждена | false |
| 08-1 | major | `StrategyRuntime.cs:1818` | fail-closed демата не достигался после backoff | fixed |
| 08-2 | major | `StrategyRuntime.cs:804` | throw в commit демата оставлял `_dematJob` | fixed |
| 08-3 | minor | `StrategyRuntime.cs:274` | rewind не чистил jobs/command targets | fixed |
| 08-4 | minor | `StrategyRuntime.cs:1668` | mat job не отменялся по breaking | fixed |
| 09-1 | minor | `StrategySim.cs` pending break | breaking-пара может выпасть из PendingPairs при капитуляции | deferred (safety-net) |
| 09-2 | minor | `StrategySim.TickStationSieges` | non-hostile станция сбрасывает заказ без чистки пары | deferred (safety-net) |
| 10-1 | major | `StationLod.cs:469` | нет fail-closed демата станции в breaking | fixed |
| 10-2 | minor | `StrategySim.TickStationSieges` | захват материализованной станции в grace вне зоны | fixed |
| 10-3 | minor | anchors | пустые anchors трактуются по-разному | deferred (контракт) |
| 11-1 | major | `Tech_Sim.md:1-8` | stale schema v3 | fixed |
| 11-2 | major | `Tech_Mode.md:171-214` | stale schema/patch count 18 | fixed |
| 11-3 | minor | `build.ps1` | `-SkipTests` без предупреждения | fixed |
| 11-4 | minor | `SimHarness --observer-zones` | нет `pendingBreaksEnd` | fixed |
| 11-5 | minor | `GlobalWarState.cs:1073` | DevShow money нормализуется всегда | deferred (совместимость) |
| 11-retracted | - | `StrategyRecords.CloneForSave` | null PendingGrace — не баг | false |
| 12-1 | major | `BoostManager`/runtime | guards AI-буста без тестов | fixed |
| 12-2 | major | `StrategyRuntime` fail-closed | логика демата без тестов | fixed |
| 12-3 | major | `CombatPatches.cs` | Harmony-патчи без xUnit-стенда | deferred |
| 12-4 | minor | `StationLod.LiveRevision` | нет теста bump ревизии | deferred |
| 12-5 | minor | `GlobalWarStateTests:351` | stale имя + шаги без проверки | fixed |
| 12-6 | minor | MapHitTest/MapSelectionInfo | дубль имени Tunnel_RequiresBothEndpointsVisible | fixed |
| 12-7 | quickwin | `GlobalWarState.MigrateV4ToV5` | нет кейса "ключи уже есть и сохраняются" | fixed |
| 12-8 | nit | `Stage76Tests:612` | уже проверяет grace roundtrip | false |
