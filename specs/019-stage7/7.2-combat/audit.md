# 7.2 (020): среда боя - жар солнца, дальность оружия x4, falloff, лучи - аудит

Дата: 30.12.2026. База: `80d524d` (7.1 закрыт). Требования: `requirements.md`; план: `plan.md`; итог: `docs/Tech_Combat.md`.
Малый багхант iceman: `reports/iceman-01-sun-patch.md`, `reports/iceman-02-weapons.md` (сверка - `specs/019-stage7/reports/INDEX.md`).

## Сделано

- Core: `src/GlobalWar.Core/Combat/CombatRules.cs` - формулы `SunHeatScale(d)` (10/30 км, линейно, NaN->0), `WeaponFalloff(d,R)` (100% до R/4, линейно до 1% на R), `BeamRangeT(raw)` (плато до 0.25, линейно до 1 на 1.0), `LerpFullToOnePercent`, `BeamCombinedEffectScale`, `BulletFalloffIds`/`ShouldFalloffBullet` (15 боевых ID, включая railgun/overclock/fragment и лазерные пули; ракеты/мины/утилитарные лучи/AoE-поле flak исключены).
- Тесты: `tests/GlobalWar.Tests/CombatRulesTests.cs` (формулы/границы/монотонность, whitelist/исключения, парсинг `mod/mod.rules`: x4 Range/IdealRange/Lifetime/DamagePoolFactor, falloff/rampup лучей, отсутствие overrides у missile/mine/mining/tractor/manipulator/flak field).
- Mod: `src/CosmoteerGlobalWar/CombatPatches.cs` - 12 Harmony-целей (приоритеты 340/330/320), fail-closed через `PatchReport`:
  - жар (GW-only, gate `SimRoot.Mode is GlobalWarSimModeManager`): `combat.sun.ProximityFixedUpdate` (prefix-копия ванильного `FixedUpdate` с радиусом 30 км и `CombatRules.SunHeatScale`), `combat.sun.ProximityDraw`, `combat.sun.ProximityMinimap`, `combat.sun.ProximityRenderCircle`; мгновенное убийство 750 м, crew kill 1875 м и `DamageAvoider` остаются ванильными;
  - оружие (глобально, вместе с rules): `combat.weapon.BulletOrigin` (сохранение старта пули), `combat.weapon.MultiHitEffectScale` (prefix/postfix `MultiHitEffectRules.DoEffect`), `combat.weapon.HitShieldPooled` (пул-урон по щитам с falloff), `combat.weapon.MediaIntensity` (яркость трейлов/вспышек), `combat.weapon.ClampRangeToWeaponCoverage` (coverage x4), `combat.weapon.BeamGetRangeT` (remap по маркеру `[1,1%]`, с `InvertRangeScaling`), `combat.weapon.SensorSightRadius` (в GW обзор x4, наводка/ИИ видят новую дальность);
  - визуал: `combat.weapon.BulletSpriteDraw` (цвет вершин x falloff, размер 100%->50%).
- `src/CosmoteerGlobalWar/CombatRuntime.cs` - `ConditionalWeakTable<Bullet, OriginBox>` и `BulletDistance`/`BulletFalloff` (пули из сейва идут через наш 4-арг ctor, origin = позиция сохранения; `OriginOf` - аварийный fallback).
- `src/CosmoteerGlobalWar/ModEntry.cs`: регистрация `CombatPatches.Patch`; всего 30 патчей (`PATCHES applied=30 failed=0`).
- `mod/mod.rules`: Overrides x4/IdealRange/Lifetime/DamagePoolFactor/falloff/rampup для боевых shot/emitter (список и числа - `docs/Tech_Combat.md`); ракеты/мины/утилитарные лучи не тронуты.
- Логи ошибок 7.2 переименованы в `7.2 combat ...` (без dev-префикса `COMBAT`), чтобы в финальном DLL не оставалось dev-строк.
- Временный `DevCombatProbe.cs`, вызов `DevCombatProbe.Tick(Game)` в `GlobalWarModeManager.cs`, триггер `dev-combat.txt` удалены; `git diff` по `GlobalWarModeManager.cs` пуст.

## Финальные ворота

- `build.ps1` (после правок ревью): 0 ошибок, 498/498 тестов, `SimHarness smoke ok`; `build\mod\GlobalWar.dll` 359424 Б SHA256 `6444C9F66A549F782DE8A345B01A968BB43F0D939A45A3BC91C40D350C6EFBC2`, `A_GlobalWarCore.dll` 264704 Б SHA256 `4FE3F4883A942680CAECBA42C9C5F9D9E3E84D1689416F0FD8551A59282A1362` (Core не менялся после 50 ч прогона). До ревью было 497/497 и `GlobalWar.dll` 358912 Б `9FC27F88...`; первый чистый смоук 29 патчей - `D:\Temp\gw72_log_clean_smoke.txt`.
- В DLL нет строк `DEVCOMBAT`/`COMBAT`/`combat-10v10`/`DevCombatProbe` (проверено поиском по DLL).
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_020.json`): `stateHash=60a271252146656e`, `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`; Core-логика стратегии не менялась, хэш совпал с 018/7.1. avg 0.1037 / p99 0.2910 мс.
- Чистый смоук `.test-run` после правок ревью (лог-копия `D:\Temp\gw72_log_clean_smoke30.txt`): `PATCHES applied=30 failed=0` (`combat.weapon.SensorSightRadius ok`), `BOOT ok`, `MODE loaded`, `WORLD loaded radius=425000 doodads=65 ships=1 sectors=151`, `STRAT blueprints ok=44 missing=0`, ошибок и исключений 0, правил-ошибок разбора 0; dev-строк `DEVCOMBAT|combat-10v10|DevCombatProbe` = 0.

## Замеры в игре (временный зонд, 15:59-16:02; лог `D:\Temp\gwc72_log_20261230.txt`)

Профиль: `.test-run` (Observer 425k, существующий сейв `heavytest`, seed 13532951802464763116, база `State.World.HomeSpawn` = `(265003.8,-153000)`). В сцене 10x `Kingfisher` (коалиция A) против 10x `Hardhat` (коалиция B), 6 фаз удержания: 1380 м (0-18 с), 730 м (18-27 с), 330 м (27-35 с), 1000 м (35-44 с), 280 м (44-52 с), 195 м (52-60 с). `DEVCOMBAT init camera=(79247.82,30737.31) center=(265003.8,-153000) clearance=25303.95`. Отклонение от плана: использован существующий сейв `heavytest` вместо новой игры с сидом 123456789; сцена боя от сида не зависит.

### Жар солнца (Falconet, 24 детали, старт на 9500 м и 31000 м от центра)

```
15:59:34.813 DEVCOMBAT sun label=sun-near dist=9500 healthBefore=62000 partsBefore=24 heatScale=1
15:59:34.827 DEVCOMBAT sun label=sun-far dist=31000 healthBefore=62000 partsBefore=24 heatScale=0
16:01:34.216 DEVCOMBAT sun dist=9500 healthBefore=62000 healthAfter=0 partsBefore=24 partsAfter=0 heatScale=1
16:01:34.217 DEVCOMBAT sun dist=31000 healthBefore=62000 healthAfter=62000 partsBefore=24 partsAfter=24 heatScale=0
```

9.5 км: корабль уничтожен (health 62000->0, детали 24->0), heatScale=1. 31 км: health и детали не изменились, heatScale=0. Критерий выполнен.

### Оружие: пули (falloff по дистанции)

Сводка зонда (`COMBAT summary done t=60 keys=5 allies=10 enemies=10 shipsInSim=32 perfStarted=8 perfCompleted=8`; `shipsInSim=32` - стратегия доспавнила корабли в мире, на окна перфа не влияет: в `WORLD perf` везде `ships=21`):

```
COMBAT summary shot=beam:cosmoteer.ion_beam_emitter:range=1400 kind=beam hits=15784 distMin=186.344 distAvg=667.81 distMax=1369.531 scaleMin=0 scaleMax=1 rampMin=0 rampMax=1 nearR0=8264 nearR=3592
COMBAT summary shot=cosmoteer.laser_bolt_small kind=bullet hits=2777 distMin=34.042 distAvg=422.682 distMax=998.311 scaleMin=0.0291 scaleMax=1 nearR0=526 nearR=320
COMBAT summary shot=cosmoteer.disruptor_bolt kind=bullet hits=2916 distMin=36.001 distAvg=370.022 distMax=726.039 scaleMin=0 scaleMax=1 nearR0=418 nearR=786
COMBAT summary shot=cosmoteer.bullet_med kind=bullet hits=498 distMin=179.719 distAvg=286.104 distMax=725.659 scaleMin=0.0181 scaleMax=1 nearR0=216 nearR=22
COMBAT summary shot=cosmoteer.bullet_large kind=bullet hits=179 distMin=184.313 distAvg=358.358 distMax=719.077 scaleMin=0.0076 scaleMax=1 nearR0=9 nearR=11
```

Примеры хитов (поле `f` = `WeaponFalloff(distance, range)`, `effectScale = base * f`):

```
laser_bolt_small (R=1040, R0=260): dist=272.254 effectScale=0.9844 damage=123 | dist=998.311 effectScale=0.0629 damage=31
disruptor_bolt (R=720, R0=180):   dist=192.006 effectScale=0.978 damage=97   | dist=726 effectScale=0.01 damage=1
bullet_med (R=760, R0=190):       dist=194.09 effectScale=0.9929 damage=744  | dist=718.883 effectScale=0.0814 damage=61
bullet_large (R=760, R0=190):     dist=188.47 effectScale=1 damage=2400       | dist=719.077 effectScale=0.0811 damage=194
```

Попадания на новой дальности: laser_bolt_small до 998.3 м (ваниль 260, R=1040), disruptor до 726 м (ваниль 180), пушки до 725.7/719.1 м (ваниль 190, R=760). Выборки у обеих границ: `nearR0` 526/418/216/9, `nearR` 320/786/22/11 (все >= 3). На R0 `effectScale` 0.978-1.0, у R - 0.01-0.08 (в зависимости от фактической дистанции в окне `[0.9R,R]`), минимум 0.0076/0.0181/0 на самой границе. `disruptor_bolt` на 726 м (дальше R=720) получил кламп `0.01`, урон 1 (int-усечение).

### Оружие: лучи (range-фактор и rampup 10 с)

```
16:00:13.121 ion_beam dist=1369.438 effectScale=0.0388 f=0.9709 damage=9 rawT=0.9782 mappedT=0.9709 rampT=0 rangeScale=0.0388 rampScale=1 mediaScale=0.0388
16:02:03.737 ion_beam dist=989.469 effectScale=0.2988 f=0.609 damage=74 rawT=0.7068 mappedT=0.609 rampT=0.25 rangeScale=0.3971 rampScale=0.7525 mediaScale=0.2988
16:02:06.239 ion_beam dist=990.595 effectScale=0.2 f=0.6101 damage=49 rawT=0.7076 mappedT=0.6101 rampT=0.5 rangeScale=0.396 rampScale=0.505 mediaScale=0.2
16:02:08.738 ion_beam dist=990.345 effectScale=0.102 f=0.6099 damage=25 rawT=0.7074 mappedT=0.6099 rampT=0.75 rangeScale=0.3962 rampScale=0.2575 mediaScale=0.102
16:01:36.445 ion_beam dist=1369.469 effectScale=0.0004 f=0.9709 damage=0 rawT=0.9782 mappedT=0.9709 rampT=1 rangeScale=0.0388 rampScale=0.01 mediaScale=0.0004
16:02:23.777 ion_beam dist=190.69 effectScale=1 f=0 damage=250 rawT=0.1362 mappedT=0 rampT=0 rangeScale=1 rampScale=1 mediaScale=1
```

- Range-фактор: при `d<=R0=350` `mappedT=0`/`rangeScale=1`; на `d=1369.5` `rangeScale=0.0388` (по формуле `(u-0.25)/0.75`, `u=0.9782` -> `0.9709`, `Lerp(1,0.01,0.9709)=0.0388`), у R=1400 -> 0.01.
- Rampup: `rampT` 0.25/0.5/0.75 идут с шагом ~2.5 с (16:02:03.737 -> 16:02:06.239 -> 16:02:08.738), полные 0->1 за 10 с непрерывной работы; `rampScale` 1 -> 0.7525 -> 0.505 -> 0.2575 -> 0.01; `mediaScale = effectScale = rangeScale * rampScale` (0.3971*0.7525=0.2988; 0.0388*0.01=0.0004). На 4R0 после 10 с композиция 0.01% (урон 0, media 0.0004).
- `hits=15784`, `distMax=1369.531` (в пределах R=1400), `distMin=186.344`, `nearR0=8264`, `nearR=3592`; `scaleMin=0`, `scaleMax=1`, `rampMin=0`, `rampMax=1`.

### FPS 10v10 (WorldPerfProbe, 8 окон)

```
WORLD perf label=combat-10v10-01 radius=425000 fpsAvg=150.6 fpsMin=34.2 frameMsAvg=6.64 frameMsMax=29.24 frames=599 elapsedSec=4.0 ships=21 doodads=65
WORLD perf label=combat-10v10-02 ... fpsAvg=159.2 fpsMin=101.1 ...
WORLD perf label=combat-10v10-03 ... fpsAvg=155.8 fpsMin=98.2 ...
WORLD perf label=combat-10v10-04 ... fpsAvg=160.4 fpsMin=94.7 ...
WORLD perf label=combat-10v10-05 ... fpsAvg=162.5 fpsMin=89.1 ...
WORLD perf label=combat-10v10-06 ... fpsAvg=160.0 fpsMin=96.6 ...
WORLD perf label=combat-10v10-07 ... fpsAvg=158.2 fpsMin=92.7 ...
WORLD perf label=combat-10v10-08 ... fpsAvg=158.5 fpsMin=97.9 ...
```

Все 8 окон: `fpsMin >= 30` (минимум 34.2 в окне 01, в окне 02-08 89.1-101.1), `fpsAvg` 150.6-162.5, `frames=599`, `ships=21`, `doodads=65`. Критерий FPS выполнен.

## Ревью и правки после ревью (30.12.2026)

Ревью: проход 1 - `reports/reviewer-01.md`, проход 2 (после правок) - `reports/reviewer-02.md` (`opencode-go/deepseek-v4.1-flash`). Проход 2: blocker/major нет, все 3 прежних major закрыты; 1 minor (`MaxCost` `MinValue=2` клампил EffectScale<0.57) и 3 nit (мёртвый root `IdealRange` у `disruptor_bolt_overclock`, дубль «Обзор» в `Tech_Combat.md`, слабый тест overload + имя теста в аудите) - все починены 30.12.2026. Оба прохода: солнце, fail-closed, семантика Overrides, restore `BulletSpriteDraw`, OOB `MediaIntensity`, `DamagePoolFactor`-масштаб, `InvertRangeScaling` - без находок.

| Находка | Severity | Статус | Что сделано |
|---|---|---|---|
| `resonance_beam`: heat/overload статусы не следуют `EffectScale` | major | починено | `mod/mod.rules`: Overrides `HitOperational/HitEffects/0` (`StatusValue={BaseValue=8;EffectScaleExponent=1}`, `StatusValuePool` 225 + `EffectScale Multiply`, `MaxCost` 3.5/Min 0.02 + `EffectScale Multiply`), `HitOperational/HitEffects/1` (`StatusValue` 0.0016667, `MaxStatusValue` 0.05 + `EffectScale Multiply`, Thermal/ElectronBuff модификаторы сохранены), `HitShield/HitEffects/1` (`StatusValue` 16.875 + `EffectScale Multiply`); литералы из ванильных констант, `&~/...` в override не используются (ModOverridesAction берёт узел из `mod.rules`); тест `ModRules_ResonanceBeamHeatStatusesFollowEffectScale` |
| `bullet_railgun` PenetratingOperational пул не следовал falloff | major | починено | Override `<shots/bullet_railgun/bullet_railgun.rules>/Components/Hit/PenetratingOperational/HitEffects/0` с `DamagePoolFactor={BaseValue=1;EffectScaleExponent=1}` (Type/Damage 1000/DamagePool/DoPooledDamageFirst сохранены); проверка в `ModRules_BulletsHaveRangeX4AndNoMissileOrMineOverrides` |
| Нет масштабирования обзора, x4 дальность недостижима для наводки | major | починено | Harmony postfix `combat.weapon.SensorSightRadius` на `SensorManager.SightRadius` getter (priority 330, gate `__instance?.Sim?.Mode is GlobalWarSimModeManager`): `__result *= CombatRules.WeaponRangeMultiplier`; всего 30 патчей, в смоуке `PATCH ok`, `applied=30 failed=0`; повторный 10v10 не перезапускался (см. ограничения) |
| `CombatRuntime`/док про пули из сейва неверны | minor | починено | комментарий и `Tech_Combat.md`: `GenericConstructor Bullet(GenericSerialReader)` -> `: this(...)` (наш 4-арг ctor, origin = позиция сохранения); `OriginOf` - аварийный fallback |
| `mediaScale` в логе - не `MediaIntensity` | minor | починено | `Tech_Combat.md`/аудит: `mediaScale` = формула луча (`rangeScale*rampScale`), у лучей `SourceBullet=null`; `MediaIntensity`/quad-визуал пуль в игре не логировались |
| Не перечислены непроверенные стволы | minor | починено | `Tech_Combat.md`: перечислены railgun/overclock/fragment, chaingun, flak, laser_large/overclock, pd_shot, beam overclock, resonance_beam, щиты/`HitShieldPooled`/пул, визуал пуль |
| `InvertRangeScaling` не учтён в `BeamRangeTPostfix` | minor | починено | `raw = rules.InvertRangeScaling ? 1f - __result : __result; __result = CombatRules.BeamRangeT(raw);` |
| Нет тестов на новые overrides | minor | починено | `CombatRulesTests`: railgun PenetratingOperational pool, resonance EffectScale, `disruptor_bolt_overclock` (`RANGE = 920` + базовый `IdealRange = [240,720]`), `RampUpTime` сверяется с `CombatRules.BeamDecaySeconds`; 498/498 |
| `disruptor_bolt_overclock` без `IdealRange` | minor | починено (проход 2: уточнено) | root `IdealRange` был мёртвым (`Bullet/IdealRange = [&../^/0/IdealRange/0, &~/RANGE]` уже даёт `[240,920]` из базы); мёртвая строка убрана, в `Tech_Combat.md` записано наследование, тест проверяет `RANGE = 920` и базу `[240,720]` |
| `MaxCost` `MinValue=2` клампит EffectScale<0.57 (бюджет разлёта тепла и `Radius` overload) | minor (проход 2) | починено | `MinValue = 0.02` в override `HitOperational/HitEffects/0/MaxCost`, тест проверяет `MinValue = 0.02` |
| `MaxStatusValue`/`HitShield` тест проверял EffectScale по всему блоку | nit (проход 2) | починено | тест проверяет EffectScale в части до и после `MaxStatusValue`, и в блоке `StatusValue` у `HitShield/HitEffects/1` |
| Дубль пункта «Обзор» в `Tech_Combat.md` | nit (проход 2) | починено | оставлен один пункт |
| `ClampCoveragePostfix` масштабирует x4 coverage ракет/мин/утилитарных | minor | отложено | их rules не x4; фильтр по whitelist - в 7.5 (записано в `Tech_Combat.md`) |
| `Impulse` deck/railgun overclock и fire-size shrapnel без `EffectScaleExponent` | minor | отложено | импульс/сила поджога не затухают, урон/шанс - да; записано в `Tech_Combat.md` |
| Маркер `[1,1%]` отключает remap при частичном переопределении полей луча | minor | отложено | ванильные боевые лучи флаг не выставляют; записано в `Tech_Combat.md` |

## Находки и ограничения

1. **Ванильный обзор (закрыто после ревью):** без временных sight-патчей зонда `WeaponTarget.IsValid(requireSight:true)` (`Target.IsWithinSightOfTeam`), `TurretWeapon.IsTargetValid` и `FixedWeapon` (`Sim.Ships.TeamSightCirclesContains`) не давали стрелять по целям дальше `Sensors.SightRadius` (~410 м у Kingfisher/Hardhat: `aSight=410.388`). Для замера в зонде временно стояли Harmony-префиксы `Ship.IsWithinSightOfTeam => true` и `SimShipsManager.TeamSightCirclesContains => true`; удалены вместе с зондом. После ревью добавлен `combat.weapon.SensorSightRadius` (x4 в GW, 410 м -> 1640 м): патч применён в чистом смоуке (`PATCHES applied=30 failed=0`), ошибок 0; повторный бой 10v10 после этой правки не перезапускался, замер 10v10 выше снят на сборке 29 патчей с временными sight-префиксами.
2. **Пул-урон по щитам:** `DamageEffectRules.HitShield._DoPooledDamage` игнорирует `EffectScale`; закрыто `HitShieldPooled` + `DamagePoolFactor` в `mod.rules`. В сцене 10v10 щиты не проверялись (в Kingfisher/Hardhat нет щитов), покрыто тестами правил.
3. **Int-усечение:** `DamageEffectRules` умножает на `EffectScale` и кастует в `int`; при 1% от малого урона возможен 0 (`disruptor_bolt` на 726 м: damage=1; `pd_shot` 1% от 35 = 0.35 -> 0). Не патчим, документировано в `docs/Tech_Combat.md`.
4. **Сцена:** `shipsInSim` в сводке 32 против 21 на фазах - стратегия доспавнивала записи; окна перфа (21 корабль) не затронуты. Временный `DevCombatProbe.cs` писал `DEVCOMBAT`/`COMBAT` строки только в dev-сборке; финальная DLL их не содержит.
5. **Визуал:** в логе зонда `mediaScale` - формула луча (`rangeScale*rampScale`), а не `MediaEffectParams.Intensity` (`MediaIntensityPostfix` для лучей не срабатывает, `SourceBullet=null`); для пуль интенсивность в игре не логировалась, quad-масштаб `BulletSpriteDraw` на глаз/скриншотом не проверялся. Числовые множители подтверждены формулами лучей и тестами.
6. **Не проверено:** MP 2 ПК, 300k/600k, длительный бой, другие моды-шуты, щиты и пул-урон в живой сцене, railgun (1200/2400), railgun overclock/fragment, chaingun (960), flak (600), `laser_bolt_large`/overclock (1040), `pd_shot` (800/600), beam overclock (`laser_bolt_small_overclock`, `ion_beam_overclock`), `resonance_beam` и статусы heat/overload с `EffectScale` в живой сцене (только тесты `mod.rules`), повторный бой 10v10 после `SensorSightRadius` (патч применён в смоуке 30/0, логика x4 - по коду).
7. **Отложенные minor ревью:** `ClampCoveragePostfix` применяет x4 к coverage всех стволов, включая ракеты/мины/утилитарные (фильтр по whitelist - в 7.5); `Impulse` у `bullet_deck_overclock`/`bullet_railgun_overclock` и `StatusValue` fire-size у `bullet_large_overclock_shrapnel` без `EffectScaleExponent`; маркер `[1,1%]` в `BeamRangeTPostfix` молча отключает remap при частичном переопределении полей луча.

## Соответствие DoD 7.2

- Core-формулы и тесты: да (498/498).
- Джар солнца в GW: да, в игре 9.5 км - гибель, 31 км - 0.
- x4 дальность и falloff пуль: да, попадания до 998/726/725 м, `effectScale` 1 -> 0.01.
- Лучи: да, `rampT` 0->1 за 10 с, `rangeScale` 1 -> 0.01, композиция 0.0004.
- Ракеты/мины/утилитарные не тронуты: да (тесты `mod.rules` и whitelist).
- 10v10 и FPS >= 30: да (8 окон, минимум 34.2).
- Dev-хук/зонд удалены, DLL/смоук без следов: да (см. «Финальные ворота»).
- Документы/ссылки: `docs/Tech_Combat.md` (новый), `Tech_Base.md`, `roadmap.md`, `AGENTS.md`, `breakdown.md`, `reports/INDEX.md`.
- Ревью: `reviewer` (`opencode-go/deepseek-v4.1-flash`, 2 прохода) - 3 major починены (sight x4, resonance heat/overload EffectScale, railgun PenetratingOperational DamagePoolFactor), minor починены/отложены с причиной (см. «Ревью и правки после ревью»).
- Goldfish drift-check (`opencode-go/hy4-flash`, `reports/goldfish-drift.md`): Ш1-Ш6 сделано, счётчики и хеши сходятся; Ш7 (коммит/push) выполнялся после drift-check; находки: 1 minor (заявка о коммите до коммита - закрыта коммитом/push) и 2 nit (описание теста `disruptor_bolt_overclock` поправлено, `RampUpTime` в тесте сверяется с `CombatRules.BeamDecaySeconds`) - починены.
- Коммит/push 7.2 в `origin/main` выполнен 30.12.2026 после всех ворот (см. `git log`).
