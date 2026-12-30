# План багфикса 7.1/7.2 (после багханта 12 агентами)

База: `db11c0c`. Отчёты: `reports/iceman-01..06`, `reports/hy4-01..06`; сводка/триаж: `reports/INDEX.md`.
Цель: починить подтверждённые баги 7.1, 7.2 и швов с этапами 1-6, не менять принятое поведение сверх нужного; после ворот - 7.3.

## 1. Мир, солнце и стратегия (Core)

1. **Солнце и начальная раскладка (major: hy4-02 #2, hy4-05 #2).**
   - `WorldGenerator`: `SunSafeRadiusMeters = CombatRules.SunHeatMaxRangeMeters + 11_000f` (41 км; 30 км жара + 9 км макс. разлёт флотов от станции + 2 км запас).
   - `HomeSpawn`: радиус `max(HomeSpawnFraction * R, SunSafeRadiusMeters)` (на 100k и до ~205k это 41 км, на 205k+ по-прежнему 0.20R).
   - `PlacePoint` и `PlaceAsteroidFields`: НЕ прибавлять нижнюю границу к старому размаху; равномерно в новом диапазоне `dist = min + NextFloat(0, max(0, maxDist - min))`: точки `min = max(0.08R, SunSafeRadiusMeters)`, `maxDist = 0.84R`; поля `min = max(0.08R, SunSafeRadiusMeters + fieldRadius)`, `maxDist = 0.82R` (проверить `min < maxDist` на 100k..4M); детерминизм от сида сохранить.
   - `StrategyInitializer.HasStationClearance`: `pos.Length >= SunSafeRadiusMeters` (станции и пиратские базы).
   - `homeConvoy`: ставить радиально наружу от `HomeSpawn` (`homeRadial * 20000`), а не под углом 2.1 (на 100k иначе может уйти к солнцу); дистанция от HomeSpawn <= 25 км сохраняется.
   - `Validate`: не ужесточать для старых сейвов; новые миры проверяются тестами на отсутствие точек/полей/станций/флотов/конвоев в круге 30 км на 100k/300k/425k/600k.
   - Доки: `docs/Tech_World.md` (HomeSpawn/размещение и солнце), `docs/Tech_Combat.md` (жар и раскладка).

2. **Пиратские базы на 100k (major: hy4-05 #1).**
   - `StrategyInitializer`: вместо падения при неудаче вокруг одного поля - `TrySampleBasePosition` с расширенным fallback (кольца 1500..3500 м шагом 250, 144 шага) и перебором следующих полей `fieldOrder` до набора 8 баз; если 8 не набраны - fail-closed исключение.
   - Тест: `StrategyInitializer.Create` на 100k для >=20 сидов не бросает; `GlobalWarStateRules.CreateNew` на 100k для нескольких сидов валиден.

3. **Материализация у солнца и у края диска (major hy4-02 #2 + minor iceman-05 #3).**
   - `StrategyAdapter.CreateShip`: цикл до 6 итераций: heat-push (если `len < SunHeatMaxRangeMeters + ship.WorldBoundingRadius + 500f`, радиально наружу, при нуле - (1,0)) -> `AvoidAsteroidOverlap` -> clamp к `maxR`; повторять, пока позиция не стабилизируется; в конце финальная проверка: heat-push + clamp к `maxR`; если после clamp позиция всё ещё в жаре (невозможно при R >= 100 км) - лог `STRAT create unsafe spawn zone` и приоритет вне жара.
   - Старые сейвы с точками у солнца грузятся; материализованный корабль вместо гибели в жаре появляется за 30 км.

4. **Мелочи Core (minor: iceman-01 #5, iceman-02 #2, iceman-05 #4).**
   - `ShipRecord.Crew` дефолт `-1` (blueprint-запись без истории не режет экипаж до 0; явные 0 из сейвов работают как раньше; `StrategyInitializer.NewShip` задаёт число явно); в `GlobalWarState.cs:404` ослабить fail-closed проверку до `ship.Crew < -1` и зафиксировать `-1` как «не резать экипаж» (`ApplySummaryFallback`/`RoundtripMatches`); тест: `new ShipRecord().Crew == -1` и `ValidateState` принимает `-1`.
   - `CombatRules.BeamRangeT(NaN)` -> `1f` (как `LerpFullToOnePercent(NaN)` -> минимум, безопасная сторона); обновить тест.
   - `CombatRuntime/StrategyRuntime`: комментарий/док, что `StateBytesBudgetBytes` сравнивает длину base64-строки (символы), для heavy_grid 43k безопасно; `Tech_Sim.md`/`Tech_Perf.md` уточнить.
   - `Limits.cs:51`: метка лога `defaultWorldRadius=` -> `currentWorldRadius=` (quickwin iceman-01 #4).
   - `GlobalWarModeManager.cs:184`: устаревший лог «DEV SHOW (skeleton): world/fleets in stages 4-7/12c» -> фактический статус (quickwin hy4-05 #3).

## 2. Бой 7.2 (мод)

5. **Обзор x4 глобально (major: iceman-02/03/06 #1).**
   - `CombatPatches.SensorSightRadiusPostfix`: убрать GW-гейт, умножать `SightRadius` на x4 всегда (как x4 Range/falloff в rules - правила глобальны).
   - `docs/Tech_Combat.md`: обзор x4 глобально; перечислить побочные эффекты (sight circles/fog-of-war, миникарта x4, `CommsRadius` x4, `GetIntegrityHash` у модовых пиров совпадает) и что в не-GW режимах наводка/ИИ теперь видят x4 дальность.

6. **Жар: утечка эффекта и fail-closed (major hy4-02 #1, quickwin hy4-02 #4).**
   - `ApplyGwSunHeat`: после обхода `shipList` обойти `effects._shipEffects`; для кораблей вне круга 30 км (или не в симе) обнулить `Intensity` и `Points.Clear()` (НЕ вызывать `EndContinuous`/`PlayContinuous`: повторный `PlayContinuous` дублирует `_playingEffects`/утекает `SimParticleSystem`; при `Intensity=0` и `MinIntensity=0` эмиссия 0, повторный вход переиспользует узел и снова накапливает интенсивность).
   - `SunFixedUpdatePrefix`: сначала безопасно получить `doodad`; если null/не GW - `return true`; только после подтверждения GW ставить `isGw=true`; при исключении в GW `return false` (не запускать ванильный FixedUpdate 1875 м), вне GW/до проверки - `return true`. `SunDrawPrefix`/`SunMinimapPrefix`: в GW при ошибке/отсутствии правил `return false` (не рисовать ванильный круг); `SunRenderCirclePostfix` в catch при GW выставлять `Circle(originLoc, 30000)`, чтобы `GetRenderBounds`/миникарта не обрезали круг. Update `Tech_Combat.md` (fail-closed на уровне патча, не тихий откат на 1875 м).

7. **Производительность/точность пуль (minor/quickwin: hy4-03 #1, iceman-02 #3/#4).**
   - `CombatRuntime`: `static readonly Lazy<HashSet<ID<BulletRules>>>` (потокобезопасно; `LazyThreadSafetyMode.ExecutionAndPublication`) из `CombatRules.BulletFalloffIds`; проверка whitelist по `ID` без `ToString()` под локом на каждый хит/кадр.
   - `RememberBulletOrigin` вызывать только для whitelisted пуль (ранний выход в `BulletCtorPostfix`); в `OriginBox` сохранять `MaxRange = Rules.Range.GetValue(bullet, bullet.EffectScale)` на спавне и использовать его в `BulletFalloff` (fallback - текущее значение).
   - Отложенные minor задокументировать в `Tech_Combat.md`: вложенный `DoEffect`/RMW `Intensity` для модовых деревьев (`f^2`), хорда vs путь у homing railgun (<1%) и сброс falloff после загрузки сейва, маркер `[1,1%]` (уже в аудите 7.2), `ClampCoveragePostfix` (уже в аудите 7.2).

## 3. Скрипты и упаковка (major iceman-04 #1/#2, minor #3/#4/#5, quickwin #6)

8. `scripts/install-mod.ps1`: СНАЧАЛА проверить обязательные элементы источника (`mod.rules`, `GlobalWar.dll`, `A_GlobalWarCore.dll`, `ships`, `strings`) до любой очистки target; затем чистить payload в `Mods\globalwar`, сохраняя только `globalwar.json` и `global-war.log`; копировать все top-level элементы `build\mod` кроме dev-мусора (`*.pdb`, `*.deps.json`, `global-war.log`, `globalwar.json`, `GlobalWar.Core.dll`); будущие папки (7.3 `doodads` и т.п.) попадут автоматически. Portable default `SaveRoot`: при пустом параметре автоопределить профиль в `%USERPROFILE%\Saved Games\Cosmoteer\*` только среди каталогов с существующим `settings.rules` (исключить `Logs` и т.п.); если профиль не ровно один (0 или >1) - throw (не угадывать), залогировать выбранный путь.
9. `scripts/prepare-test-profile.ps1`: та же проверка источника ДО очистки; параметризовать сохраняемые файлы (install: `globalwar.json`/`global-war.log`, test profile: пусто - чистая копия без dev-следов); portable defaults от `$PSScriptRoot` (`.test-run`, `build\mod`); `OwnerSettings` при пустом параметре - автоопределение единственного профиля с `settings.rules` (иначе throw).
10. `scripts/build.ps1`: копировать `mod/*` и проверять `mod.rules`, `strings`, `ships` до SimHarness smoke, чтобы при падении smoke `build/mod` был цельным; при успехе - как раньше.
11. `.gitignore`: `__pycache__/`, `*.pyc`. `scripts/build_heavy_grid_ship.py`: `--game` из env `COSMOTEER_GAME` с прежним дефолтом (мелочь; поведение артефактов не менять).

## 4. Тесты и документация

12. Тесты:
    - `CombatRulesTests`: `BeamRangeT(NaN)==1`; `BulletFalloffIds.Count==15` + `laser_bolt_small_overclock`/beam overclock не в whitelist; дублей `OverrideIn` нет; числовые проверки `mod.rules` - якорные regex по блокам (не подстрока), не зависят от установленной игры.
    - `HeavyGridBlueprintTests`: тест `MaxBorders ±500` в `mod/mod.rules` (Left/Right/Top/Bottom).
    - `WorldGeneratorTests`/`StrategyTests`/`GlobalWarStateTests`: солнце-безопасная раскладка на 100k/300k/425k/600k (HomeSpawn, точки, поля, станции, флоты, конвои вне 30 км), 100k seed sweep без исключения `SampleBasePosition`, `ShipRecord` default crew -1, `Validate` принимает старый v4-мир с точками/флотами внутри 30 км (legacy-hot).
13. Доки:
    - `docs/Tech_Combat.md`: глобальный обзор x4 и побочные эффекты; fail-closed жар; утечка эффекта; ограничения (FPS у солнца не мерился - 10v10 было на 85 км от солнца); отложенные minor; актуальные счётчики/тесты.
    - `docs/Tech_Grid.md`: `structure`-сетка непроходима для экипажа, ремонт/экипаж локализованы внутри core; убрать «и др.» (все 12 клеток - `thruster_small_2way`); `MaxBorders` override действует на правила, наследующие `base_ship.rules`; `heavy_grid` вне `BlueprintCatalog`/`VerifyBlueprints` (44) намеренно.
    - `docs/Tech_Base.md`: приоритеты «оружие 7»; «остаток под ИИ 7.5»; пометка глобальности лимитов вне GW (стена 2M, скорость Infinity) и запрета конфликта транспиляров; `StateBytes` - символы base64.
    - `specs/019-stage7/7.1-grid/audit.md` 494/494 -> 461/461; `breakdown.md`: 7.1 шаги `[x]` + статус, 7.2 шаги 82/83 - prefix-копия вместо transpiler, статус багфикса; `roadmap.md`/`AGENTS.md` - обновить запись 7.2/багфикса правкой внутри существующего абзаца (AGENTS ровно 60 строк, проверить <=60).
    - `reports/INDEX.md` (триаж), `audit.md` (таблица правок/решений/ложных/отложенных), этот план - отметки.

## Статус выполнения

- [x] §1 Core: солнце-безопасная раскладка/HomeSpawn/поля/точки/станции/конвои, fallback баз 100k, `CreateShip` heat-push+overlap+clamp, Crew default -1 + валидатор, `BeamRangeT(NaN)=1`, логи Limits/DevShow.
- [x] §2 Бой: sight x4 глобально, очистка эффекта жара вне 30 км, fail-closed жар, `Lazy<ID>`-кэш/снимок `MaxRange`/origin только whitelist.
- [x] §3 Скрипты: install/prepare/build/gitignore/`COSMOTEER_GAME`.
- [x] §4 Тесты (514/514: + `CreateNew(100k)`/`ValidateState`, legacy-hot флот/конвой по drift-check) и доки (Tech_Combat/Grid/World/Sim/Perf/Base, 7.1 audit, breakdown, roadmap, AGENTS 60 строк).
- [x] §5 Ворота (частично): `build.ps1` (514/514, smoke ok), 50 ч `stateHash=f25168f0ecb7b5a2` (`gw_sim_50h_023.json`), смоук 30/0 + 44/0 (`.test-run`, 110 кораблей, `gw72_bugfix_smoke3.txt`), install в профиль владельца (хэши совпали, бэкап 182528), `reviewer`, повторный багхант, Goldfish drift-check 01/02; НЕ выполнены и отложены с записью в `audit.md`/`Tech_Combat.md`: не-GW живой прогон и вход/выход корабля за 30 км в игре (проверены кодом/декомпилом).

## 5. Ворота

14. `pwsh -File scripts\build.ps1`; 50 ч `SimHarness` (`--report D:\Temp\gw_sim_50h_023.json`) - записать новый `stateHash`, `DETERMINISM ok`, `invariants=0`; чистый смоук `.test-run` (`PATCHES applied=30 failed=0`, ошибок 0, dev-следов нет); НЕ выполнены и отложены (см. `audit.md` п.7, `Tech_Combat.md` «Не проверено»): не-GW живой смоук (Career/Creative - по коду/декомпилу) и точечный `.test-run` вход/выход корабля за 30 км от солнца (по коду/декомпилу); `install-mod.ps1` в профиль владельца (игра закрыта) со сверкой SHA256.
15. `reviewer` (deepseek-v4.1-flash, 1-2 раунда), Goldfish drift-check (hy4-flash), точечный повторный багхант 3-4 агентами изменённых областей; обновить audit/INDEX; commit + push.
16. Только после зелёных ворот - 7.3: отдельный spike/requirements/plan (`specs/019-stage7/7.3-giants/`), Goldfish, код/тесты, смоук, доки, ревью, drift-check, commit/push.
