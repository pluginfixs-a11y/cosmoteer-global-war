# Ревью багфикса 7.1/7.2 (reviewer-01, 30.12.2026)

Диф: `db11c0c`..рабочее дерево. Во время ревью дерево дописывалось (StrategyRuntimeRules.RoundtripMatches -1, path-guards install/prepare, тесты Crew) - эти ханки перечитаны по финальному состоянию. Сборка/тесты/игра не запускались (задание: не требуется); проверка статическая + декомпил `D:\Temp\decomp` и `Data\` игры.

## Находки

- minor | `src/CosmoteerGlobalWar/CombatRuntime.cs:54` | `MaxRange` снимается в postfix конструктора `Bullet`, а у пули из сейва (`Cosmoteer.Bullets/Bullet.cs:254-267`: `: this(..., null, isNew:false)`, затем `Buffs.Add`) buffs восстанавливаются ПОСЛЕ конструктора; у `bullet_railgun`/`bullet_railgun_overclock` (`mod/mod.rules:101,113`) `Range = {BaseValue=1200; BuffType=RailgunShot*; Multiply; MaxValue=2400}`, поэтому у загруженной пули в полёте навсегда замораживается 1200 вместо 2400 - falloff падает вдвое быстрее (и это не описано в `Tech_Combat.md:97`). Фикс: принять `bool isNew` в `BulletCtorPostfix` и при `!isNew` оставлять `MaxRange=0` (сработает живой fallback `Range.GetValue` в `BulletFalloff:108`) либо переснимать диапазон после восстановления `Buffs`.
- minor | `tests/GlobalWar.SimHarness/Program.cs:927` | инвариант `ship.Crew < 0` противоречит новому валидному значению `ShipRecord.Crew = -1` (`StrategyRecords.cs:87`, `GlobalWarState.cs:404` допускает `-1`); любая blueprint-only запись в харнессе даст ложный `invariants=true`. Фикс: `if (ship.Crew < -1) invariants = true;`.
- nit | `src/CosmoteerGlobalWar/CombatPatches.cs:396-420` | catch в `SunRenderCirclePostfix` ловит только ошибки самого постфикса: если ванильный `GetRenderCircle` (`PlanetDoodad.cs:789`) бросит на `EffectsRadiusFactor == null`, постфикс не выполнится и круг 30 км не выставится (`GetRenderBounds`/`DrawOnMinimap`); для наших правил солнца (`EffectsRadiusFactor=2.5`) недостижимо. Фикс: prefix/finalizer, а не postfix-catch (или оставить как известное ограничение).
- nit | `src/CosmoteerGlobalWar/CombatRuntime.cs:71` | `BulletDistance` после рефакторинга не имеет вызовов (`BulletFalloff` считает дистанцию инлайном) - мёртвый код; удалить или использовать в `BulletFalloff`.

## Чего нет в тестах

- `GlobalWarStateRules.CreateNew(..., 100_000f, ...)` на нескольких сидах с проверкой `ValidateState` (план §2/§12: тест есть только на `StrategyInitializer.Create` 24 сида, без валидации состояния); солнце-зона проверяется одним сидом на радиус (`WorldGeneratorTests.cs:417`, `StrategyTests.cs:92`) - геометрия гарантирует, но sweep 3-5 сидов сильнее; legacy-тест `Validate_AcceptsLegacyWorldWithHotPoint` покрывает только горячую точку мира, не горячие флоты/конвои стратегии; модные `CreateShip`/`EnsureOutsideSunHeat`/sun-патчи юнитами не покрываются (как и раньше, только смоук).

## Проверено, дефектов не найдено

- `WorldGenerator`/`StrategyInitializer`: `min/maxCenter` при 100k..4M (`min < max` для R>=100k), `HomeSpawn >= 41 км`, `HasStationClearance >= 41 км`, `SampleStationPosition` кольца 0.15/0.41R..0.84R, `TrySampleBasePosition` 9 колец ×144 + перебор 34 полей, homeConvoy наружу +20 км, `Validate` не ужесточён; fleet/convoy/pirate смещения дают >=32-38 км на 100k.
- `StrategyAdapter.CreateShip`: цикл до 6 итераций heat-push -> asteroid -> 0.9R clamp, финальный heat-push; `heatSafeRadius` < 0.9R для R>=100k; при безопасной позиции результат побитово как раньше.
- `CombatPatches`: обход `_shipEffects` (CWT) без мутации таблицы, `keep` согласован с `Inflate(buffer)` и 30 км raycast; при `Intensity=0` у `sun_damage.rules` `ScaleEmissionWithIntensity=true` -> эмиссии нет, `Points.Clear` безопасен (`UseCustomShapeForOffScreenCheck` использует `Ship.WorldBoundingCircle`, не `Points`); fail-closed prefix/catch в GW/не-GW; `SensorSightRadius` x4 без гейта.
- `CombatRuntime`: `Lazy<HashSet<ID<BulletRules>>>` потокобезопасен, `ID<T>` равенство по интернированному индексу, whitelist 15 ID и early-out `BulletCtorPostfix`; `RoundtripMatches(-1)`/валидатор Crew.
- Скрипты: порядок validate-before-clean, preserve-list install (`globalwar.json`/`global-war.log`), фильтр dev-мусора, копирование новых top-level папок, portable defaults + path-equality guards; синтаксис PowerShell корректен; `AGENTS.md` = 60 строк.

## Прочитано

Диф и файлы: `WorldGenerator.cs`, `StrategyInitializer.cs`, `StrategyRecords.cs`, `StrategyRuntimeRules.cs`, `CombatRules.cs`, `GlobalWarState.cs`, `GlobalWarModeManager.cs`, `Limits.cs`, `CombatPatches.cs`, `CombatRuntime.cs`, `StrategyAdapter.cs`, `StrategyRuntime.cs`, `scripts/{build,install-mod,prepare-test-profile}.ps1`, `scripts/build_heavy_grid_ship.py`, `tests/GlobalWar.Tests/{CombatRules,GlobalWarState,HeavyGridBlueprint,Strategy,WorldGenerator}Tests.cs`, `tests/GlobalWar.SimHarness/Program.cs` (фрагмент), `mod/mod.rules` (regex-проверка OverrideIn/MaxBorders), docs (`Tech_*`, `roadmap.md`, `breakdown.md`, `7.1-grid/audit.md`), `specs/019-stage7/bughunt-7.1-7.2/{plan,requirements,audit}.md`, `reports/INDEX.md`. Декомпил: `PlanetDoodad.cs`, `Bullet.cs`, `ModifiableValue.cs`, `MultiMediaEffectNode.cs`, `ParticleEffect.cs`, `ID.cs`; правила игры `doodad_planet_sun.rules`, `sun_damage.rules`.
