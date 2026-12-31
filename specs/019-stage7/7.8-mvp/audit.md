# 7.8 MVP-чекпоинт 10v10 и закрытие этапа 7 (итерация 026): аудит

Дата: 31.12.2026. База: `79cdc0b` (7.7 закрыт, G2 принят владельцем 31.12.2026 по sustained-критерию). План: `plan.md` (2 раунда Goldfish, `reports/goldfish-plan-*.md`). Требования: `specs/019-stage7/breakdown.md` §7.8, `roadmap.md:183/185`, `roadmap.md` §5 (`О-6`, `О-14`).

## Что сделано

- **Логи буста (`BoostManager.cs`, только логи):** `BOOST ai start ship=... -> Charging plannedM=...` в `TryStartAiBoost`; `ForceCancelToIdle` логирует и AI-стартовавшие бусты (`bool aiStarted`, строки `BOOST ai cancel ... reason=combat/cancel/damaged`, `BOOST snapshot cancel` для AI), human-логика прежняя; `OnPartDamaged` пишет `BOOST charge cancelled by damage ship=... phase=Charging` для human в Charging. Поведение/политики не менялись.
- **Тестовый чертёж `globalwar.boost_probe`:** `scripts/build_boost_probe_ship.py` (переиспользует OBNode/COSMOSHIP-кодировщик `build_heavy_grid_ship.py`; геометрия `globalwar.super_engine` задана явно и сверяется с `mod/ships/super_engine/super_engine.rules`: Size `[2,3]`, PhysicalRect `[0,0,2,2]`, SaveRect `&PhysicalRect`, ProhibitBelow 18; валидатор normal/physical overlap, ProhibitedZones, AllowedContiguity, связность; structure-подложка 8 клеток); `mod/ships/boost_probe/boost_probe.ship.png` (5739 Б, SHA256 `5d2ff94006c07bdbf2f94e99f8033cdd453d770d14a2c07b1d80edf973be2b5d`) + `.meta.json`: шаблон `Model-L`, 54 детали (40 hull + 5 super_engine + 1 shield_gen_small + 8 structure), 26 дверей, 26x14 тайлов. Регистрация в `mod/mod.rules` (`AddMany <builtin_ships/builtins.rules>/Ships`), whitelist `scripts/build.ps1` (`ships\boost_probe`); `prepare-test-profile.ps1`/`install-mod.ps1` копируют `ships` целиком (проверено). `BlueprintCatalog` не менялся (`STRAT blueprints ok=44 missing=0`).
- **Тесты:** `BoostMathTests` (+3 границы `ComputeMultiplier`: 5 движков при 3000 т = 10, 0 при 3000 = 5, 5 при 3001 < 10); `BoostProbeBlueprintTests` (регистрация в `mod.rules`, meta/hash/границы, whitelist `build.ps1`). `build.ps1`: **635/635** тестов, 3 гейта SimHarness (`--quick`, `--stage7-loop 0.1ч`, `--observer-zones 0.1ч`) зелёные.
- **Сценарии 7.8 (временный хук `G2Scenario.cs`, удалён после приёмки):** `mvp10v10` (EvalMvp: урон по живым кораблям `CaptureStationHealth`, потери, dup/nan/extra, победитель из `RealBattleResolved` Summary), `mvpboost` (пробы: boost_probe x2 + Model-S, тег `globalwar.probe`, `PlayerIndex=game.LocalPlayerIndex`, позиции `-1800,±500` и `+1200,0`; `HandleToggle` как K, `MoveCommand` с точкой к B после Active, проверки `SystemsEnabled`/`ValidateShieldHit`/`HasPermissionToFire`, срыв Charging с проверкой падения hp), `mvpai` (A `State=Patrol + TargetPosition` -> `mode=move`, 34 км, порог 30 км), `mvpzone` (камера +45 км после первой потери, автобой). Таймеры сцен - по sim-времени (активное время, пауза не считается). После приёмки хук удалён: `G2Scenario.cs`, проводка `_scenario` в `GlobalWarModeManager.cs`, `ResetForScenario` в `StrategyRuntime.cs`.
- **Багхант 7.8 (бесплатный `iceman-contributor-free`):** `reports/iceman-01-boost-blueprint.md` (0 blocker/major, 2 minor - исправлены: комментарий про `ProhibitedBy` у structure, расширена сверка полей `super_engine`), `reports/iceman-02-scenes.md` (2 major, 3 minor - исправлены: `CRIT zone` = `resolvedOnce` без обязательного `autobattle`, `damageCancel` требует падения hp с начала Charging, `aiBoostOutOfCombat` проверяет `plannedM=5`, таймауты по активному времени, отмена battle-зонда при таймауте wait-battle).

## Прогоны `.test-run` (канонический Observer-сейв, `AutoSave=false`, ClockScale x1)

Скрипты вне репо: `D:\Temp\gw78_measure.ps1`, `D:\Temp\gw78_qsl.ps1`, сводка `D:\Temp\gw78_summary.ps1`. Логи: `D:\Temp\gw78_<scene>.log`; скриншоты: `D:\Temp\gw78_<scene>.png`.

### MVP 10v10 (`D:\Temp\gw78_mvp10v10.log`, `repeats=2`, сид 123456789)

Состав: A (0) `Kingfisher` x10, B (1) `Flamelicker` x10, Medium, `HomeSpawn ± 2000 м`, 20 `ShipRecord`, `State=Patrol`, `SCENE validate errors=0`.

| повтор | RealBattleResolved | winner | dmgA | dmgB | lostA | lostB | dup | nan | extra | ticks | CRIT |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | real=1 | 0 | 1.000 | 0.445 | 4 | 10 | 0 | 0 | 0 | 211 | все ok=1 |
| 2 | real=1 | 0 | 1.000 | 0.397 | 3 | 10 | 0 | 0 | 0 | 216 | все ok=1 |

`CRIT resolved/winner/damageA/damageB/lostA/lostB/factions/dup/limit` ok=1 в обоих повторах; `factions=0/1`; бой без ручных команд; `STRAT adopt tagged=83 stale=0`; `PATCHES applied=30 failed=0`, `BOOT ok`. FPS (battle-зонд 7.7, таблица в `docs/Tech_Perf.md` §7.6): r1 `fpsAvg=161.9 fpsMin=15.1 fpsP5=121.8 frameMsP95=8.21 frameMsMax=66.03`, r2 `162.6/22.7/121.5/8.23/44.04`, `end=resolved`, `suspends=0`. Худший повтор: `fpsAvg 161.9 >= 60`, `fpsP5 121.5 >= 30` (sustained-критерий владельца 31.12.2026), `fpsMin 15.1` - одиночный кадр 66 мс (фоновый всплеск, `slowFrames=4` (`slowAt=42.6,80.4,90.0,181.1`)). Примечание: `mvp10v10` снят до мелких правок хука (багхант 02), не затрагивающих логику оценки/симуляции; остальные сцены - на финальном хуке. `SCENE done probesClosed=0` - зонд завершается по `resolved` в следующем кадре после тика сцены (лог `WORLD perf label=battle ... end=resolved` на месте).

### Разгон в бою (`D:\Temp\gw78_mvpboost.log`)

- Пробы: `boost_probe` `mass=106.7 super=5 human=1 shields=6000 distB=3833`, `Model-S` `mass=65.7 super=0 human=1 shields=6000`, `damage` `boost_probe` `distB=800`; `localIndex=0 humans=[0]`.
- x10: `BOOST toggle ... plannedM=10 super=5 mass=106,7`, `BOOST ship=... Idle->Charging m=10 super=5`, `Charging->Active m=10`; x5: `plannedM=5 super=0`, `Idle->Charging m=5`, `Charging->Active m=5`.
- В Charging/Active/Recovery: `systems=0 shieldHit=0 weaponFire=0`; в Idle до старта `systems=1 shieldRes=5900 weaponFire=3/2` (на спавне `shields=6000`). В Active под огнём B: `SCENE boost hit tag=boost/plain phase=Active systems=0` (hp 1.000->0.999/0.998); после отмены `Active->Recovery` (`systems=0`) и `Recovery->Idle` (`systems=1`, `weaponFire=3/2`).
- Срыв уроном: `BOOST charge cancelled by damage ship=9177CBC4 name="boost_probe" phase=Charging`, `Charging->Recovery`, `SCENE boost damage-cancel tag=damage hp=0.998 chargeHp=1.000`, `Recovery->Idle`.
- ИИ в бою: `aiboost active=0`; `CRIT x10/x5/systemsOff/weaponsOff/shieldsOff/damageCancel/idleRestored/aiboost` все ok=1; `probesClosed=1`; battle-зонд `fpsAvg=156.7 fpsP5=119.1 end=cancelled`.

### ИИ вне боя и отмена (`D:\Temp\gw78_mvpai.log`)

- `SCENE ships scene=mvpai perSide=10 a=Kingfisher b=Flamelicker posA=... posB=... gapM=34000`.
- 10 `BOOST ai start (порциями 3+7) ship=... name="Kingfisher" -> Charging plannedM=5 super=0 mass=238,6`; `SCENE ai start activeA=3 activeB=0 plannedM=5 pending=0 gapM=34000`.
- 10x `BOOST ai cancel ship=... name="Kingfisher" phase=Active reason=combat` на 30 км -> `SCENE ai cancel activeA=0 activeB=0 pending=0 gapM=30000`; через 10 с `SCENE ai result start=1 cancel=1 activeA=0 activeB=0 pending=0 gapM=29175 violation=0`.
- `CRIT aiBoostOutOfCombat ok=1 (plannedM=5)`, `aiCancelOnContact ok=1`, `aiNoBoostInCombat ok=1`.

### Уход за 35 км (`D:\Temp\gw78_mvpzone.log`)

- `SCENE zone camera-out live=19 pairs=1 dup=0 firstLoss=1 elapsedSec=43.8`; `STRAT dematerialize` F90001/F90002; `SCENE zone result real=0 battle=1 pending=0 live=0 dup=0 nan=0 extra=0 elapsedSec=129.2`; `CRIT zone ok=1 dup=0 pending=0 dematBoth=1 resolvedOnce=1 autobattle=1`; battle-зонд `fpsAvg=161.7 fpsP5=121.6 end=closed`.

### QuickSave/Load в середине боя (`D:\Temp\gw78_qsl.log`)

- Сцена `mvpboost`; на Active Ctrl+S: `BOOST snapshot cancel ship=E257A0E7 name="boost_probe" phase=Active reason=snapshot`, `BOOST snapshot cancel ship=40194390 name="Model-S" phase=Active reason=snapshot` (буст не сериализуется); Ctrl+L: новый `MODE loaded`, `STRAT adopt tagged=20 stale=0`, `MODE START loaded=True mode=Observer`, `SCENE remove probes n=3`, `SCENE start scene=mvpboost` заново, `SCENE probe ... shields=6000 systems=1` до старта, все `CRIT ok=1`, `SCENE done probesClosed=1`, `SCENE ALLDONE`; ошибок/дублей нет.

## Ворота

- `build.ps1`: 635/635 тестов, 3 гейта SimHarness зелёные; 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_78.json`): `stateHash=39921e73e217bc60`, `invariants=0`, `negative=0 nan=0 outside=0`, avg 0.1129 / p99 0.2506 мс (Core не менялся, хэш 7.7 сошёлся).
- Финальный смоук без хука (`D:\Temp\gw78_final_smoke.log`): `SCENE` 0 строк, `PATCHES applied=30 failed=0`, `BOOT ok`, `MODE loaded ... playMode=Observer`, `STRAT blueprints ok=44 missing=0`, `STRAT adopt tagged=83 stale=0`, `RADAR reset`; в DLL `GlobalWar.dll`/`A_GlobalWarCore.dll`: `DEV77`/`Dev77`/`SCENE`/`gw-scene` = 0.
- Финальная сборка: `GlobalWar.dll` 409088 Б SHA256 `3DBD05960CEA1792D47FD6A16B8213763F6D6A674D0762C209C0832F5E9E24BF`; `A_GlobalWarCore.dll` 294400 Б SHA256 `8008C8E6FA47513E4676C67326B8FB58ADD51DA065F804A9E32B453A51F03947`.
- `reviewer` (`hy4-flash#high`, `reports/reviewer-final.md`): продакшн-код - находок нет; 2 документационных (minor `AGENTS.md:27` устаревший «Не проверено (016)» про G2 и срыв зарядки, nit `README.md:18` «18 патчей» -> 30) - исправлены; 0 blocker/major.
- Goldfish drift-check (`hy4-flash#high`, `reports/goldfish-drift.md`): 2 major (ложный `[x]` шага «Закрыть этап 7» до коммита/установки, ссылка на ещё не созданный `reviewer-final.md`) и 6 minor + 1 nit (устаревшие упоминания хука в `Tech_Mode.md`/`Tech_Sim.md`/`Tech_Perf.md`, числа `mvpboost` fpsAvg/P5 и `slowFrames`, `shieldRes`/`activeA`, отсутствие `INDEX.md`, даты `AGENTS.md`) - все исправлены; шаги 1-8 подтверждены по исходникам/логам/DLL.
- Установка в профиль владельца 31.12.2026 19:49:59 (`scripts/install-mod.ps1`, игра закрыта, бэкап `settings.rules.bak-globalwar-20261231-194959`): `GlobalWar.dll` `3DBD0596...`, `A_GlobalWarCore.dll` `8008C8E6...`, `ships/boost_probe/boost_probe.ship.png` на месте. Коммит/push `origin/main` - см. `git log`.

## Итог этапа 7 (7.1-7.8)

7.1 лимиты/heavy_grid -> 7.2 жар/оружие/falloff/лучи -> 7.3 giant-астероиды -> 7.4 физические станции -> 7.5 ИИ флотов/реальный бой (+ багфикс 7.5.1) -> 7.6 Observer/переходы зон (+ багфикс 7.6-prewave) -> 7.7 G2 (sustained-критерий владельца) -> 7.8 MVP 10v10 (этот аудит). DoD этапа (`roadmap.md:185`): таблица FPS 15/25/50 в `docs/Tech_Perf.md` §7.4 (числа, sustained-компромисс с решением владельца 31.12.2026), бой идёт сам, материализация без дублей (`dup=0`, `adopt stale=0`), MVP 10v10 пройден и записан. **Этап 7 закрыт 31.12.2026.**
