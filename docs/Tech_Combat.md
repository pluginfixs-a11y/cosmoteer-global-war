# Tech_Combat: среда боя - жар солнца, дальность оружия x4, falloff, лучи (7.2)

Обновлено: 30.12.2026. Итерация 020 (7.2) + багфикс после 12 багхантеров (`specs/019-stage7/bughunt-7.1-7.2/{plan,audit}.md`). Спека: `specs/019-stage7/7.2-combat/{requirements,plan,audit}.md`. Разбивка этапа 7: `specs/019-stage7/breakdown.md`. Код: `src/GlobalWar.Core/Combat/CombatRules.cs`, `src/CosmoteerGlobalWar/CombatPatches.cs`, `src/CosmoteerGlobalWar/CombatRuntime.cs`, `mod/mod.rules`.

## Что изменено (кратко)

- Жар солнца: радиус 30 км, 100% на <=10 км, 0 на >=30 км, линейно между; урон/heat ванильные; **только в режиме Global War** (Harmony gate `SimRoot.Mode is GlobalWarSimModeManager`).
- Дальность оружия: **x4 от ванильной** для пуль/снарядов/лучей (rules `Overrides` в `mod/mod.rules`), **глобально во всех режимах** (как `MaxBorders`, rules-only невозможно сузить без Harmony-подмены всех чтений `Range`).
- Обзор: радиус `SensorManager.SightRadius` умножается x4 **глобально во всех режимах** (Harmony postfix `combat.weapon.SensorSightRadius`, без mode-gate) - вместе с глобальными rules x4, иначе ванильная наводка (`WeaponTarget.IsValid`, `TeamSightCirclesContains`) резала бы стрельбу кругом ~410 м. Побочные эффекты: sight circles/fog-of-war, радиус миникарты и `CommsRadius` тоже x4; `GetIntegrityHash` сенсоров совпадает у модовых пиров (у ванильных клиентов мод не загрузится).
- Урон пуль/снарядов: 100% до ванильной дальности `R0=R/4`, линейно до 1% на `R=4R0`, 1% на/после `R` (Harmony falloff по пройденной дистанции).
- Лучи: та же кривая по дистанции (remap `BeamEmitter.GetRangeT`) + затухание со временем непрерывной работы 10 с до 1% (`RampUpTime=10`, `[1,1%]`); на 4R0 после 10 с композиция 0.01%.
- Лазерные пули: теряют урон/яркость по дистанции (== времени полёта, скорость постоянна, `d=v*t`); отдельного time-множителя нет.
- Визуал: яркость/плотность пуль и лазерных пуль (quad-вершины, трейлы/вспышки `MediaEffectParams.Intensity`), лучей (`MediaEffectsScaleOverRange` + rampup) - множители от 100% до 1%; «режут насыщенность» по решению владельца 30.12.2026 = визуальная яркость/плотность.
- Ракеты/торпеды/мины, утилитарные лучи (mining/tractor/manipulator), AoE-поле `flak_large_overclock_field` - **не тронуты** (ваниль).

## Формулы (Core, game-free)

Константы: `SunHeatFullRangeMeters=10_000`, `SunHeatMaxRangeMeters=30_000`, `WeaponRangeMultiplier=4`, `MinRangeDamageFraction=0.01`, `BeamDecaySeconds=10`.

- Жар: `f(d) = 1` при `d <= 10 км`; `0` при `d >= 30 км`; иначе `(30000-d)/20000`. `f(NaN)=0`, `f(+Inf)=0`, `f(-Inf)=1`. `d` - от центра солнца (`_originLoc`), радиус тела 1500 м не вычитается.
- Пули: для `R=4*R0` (rules Range уже x4), `R0=R/4`: `g(d)=1` при `d <= R0`; `g(d)=0.01` при `d >= R`; иначе `1 + (0.01-1)*(d-R0)/(R-R0)`. При `R<=0`/`NaN`/`Inf` -> 1.
  - Пример R=760 (R0=190): d=190 -> 1.0; d=380 -> 0.67; d=475 -> 0.505; d=570 -> 0.34; d=760 -> 0.01.
  - Пример R=1040 (R0=260): d=260 -> 1.0; d=650 -> 0.505; d=1040 -> 0.01.
  - Пример railgun R=1200 (R0=300, бафф до 2400), deck overclock R=1520 (R0=380).
- Лучи: `rawT = GetRangeT()` (ваниль `_length / (StretchRange ?? Range)`), `T_range = clamp((rawT - 0.25)/0.75, 0, 1)`, `LerpFullToOnePercent(t)=1+(0.01-1)*clamp(t,0,1)`; итоговый `effectScale = LerpFullToOnePercent(T_range) * LerpFullToOnePercent(rampT)`, где `rampT = GetRampUpT()` растёт от 0 до 1 за `RampUpTime=10` с непрерывной эмиссии (без `RequireHitForRampUp`, сброс при выключении луча).
- `SunHeatScale` и `WeaponFalloff` - единый источник для Harmony-патчей и тестов (`CombatRulesTests.cs`).
- 7.2 bugfix (30.12.2026, багхант 7.1-7.3): лучи жара берут направление из детерминированного `SunHeatRays.AngleRadians(fixedUpdateCount, ship.UniqueID, i, near, width)` (splitmix64, Core `Combat/SunHeatRays.cs`), а не из общего `Sim.Rand` - лучи не зависят от LOD-спавнов, камеры, FPS и порядка трат RNG; `ApplyGwSunHeat` пропускает все `ship.Rules.IsAsteroid` (включая `globalwar.giant_asteroid`); фильтр raycast-валидатора статический (thread-static контекст, без замыкания на каждый луч). Тест - `StrategySeamTests.SunHeatRays_DeterministicAndIndependentOfOtherRandomCalls`.

## Ваниль vs мод

Ванильные факты (декомпил `D:\Temp\decomp`, `Data/shots`, `Data/doodads`):
- `PlanetDoodad.ProximityEffects.FixedUpdate`: мгновенное убийство `InstantKillRadiusFactor*originScale/2` = 750 м у нашей звезды (`originScale=1500`), запрос кораблей и raycast в круге `EffectsRadiusFactor*originScale/2` = 1875 м, формула `Lerp([100%,2.5%], pow(InverseLerp(750, 1875, d), 0.5))`, crew kill в том же круге 1875 м, `DamageAvoider` 1875 м. `doodad_planet_sun.rules`: `StatusApplication heat 800` (oper/struct), щит `heat 80 + Damage 120`.
- `Weapon.ClampRangeToWeaponCoverage` режет `Range` пользовательским coverage; `BulletRules.Range/IdealRange`; `BulletDeathByLifetime`/`BulletDeathByDistanceTraveled`.
- `Bullet.EffectScale` - константа спавна; урон/импульс/статусы читают `HitEffectParams.EffectScale` (при `EffectScaleExponent`), `MediaEffectParams.Intensity` - яркость трейлов/вспышек.
- `DamageEffectRules.HitShield._DoPooledDamage` берёт `BulletDamagePool.DamageRemaining` без `EffectScale`; `HitPart._DoPooledDamage` умножает на `DamagePoolFactor`.
- `BeamEmitter.GetRangeT` управляет `*ScaleOverRange` (value/media/hit/resource), `GetRampUpT` - `*ScaleOverRampUp`; длина/факт попадания луча от `GetRangeT` не зависят.
- `StasisLiveRange=2500` м (`Data/cosmoteer.rules:80-82`) - сцена боя должна стартовать ближе 2500 м (в замере 1380 м).

## Таблица Overrides (`mod/mod.rules`)

| Оружие / файл правил | Ваниль | Мод | Что ещё |
|---|---|---|---|
| `bullet_deck` | Range 190 | Range 760, IdealRange [300,760] | falloff Harmony |
| `bullet_deck_overclock` | Range 380 | Range 1520, IdealRange [300,1520] | `DamagePoolFactor={BaseValue=1;EffectScaleExponent=1}` в `Hit/HitOperational/HitEffects/0` и `Hit/PenetratingOperational/HitEffects/0` |
| `bullet_large` | Range 190 | Range 760, IdealRange [300,760] | |
| `bullet_large_overclock` | Range 190 | Range 760, IdealRange [300,760] | |
| `bullet_large_overclock_shrapnel` | Lifetime [0.5,0.65] | `/Components/Death` Lifetime [2,2.6] | Range пересчитывается `Lifetime*Speed` |
| `bullet_med` | Range 190 | Range 760, IdealRange [300,760] | |
| `bullet_railgun` | Range 300, Buff RailgunShot Max 600 | Range `{BaseValue=1200;BuffType=RailgunShot;BuffMode=Multiply;MaxValue=2400}`, IdealRange `[{600..1200},{1200..2400}]` | `HitOperational/HitEffects/0` уже имеет `DamagePoolFactor` в ванили; `PenetratingOperational/HitEffects/0` override добавляет `DamagePoolFactor={BaseValue=1;EffectScaleExponent=1}` (пул 10000 следует falloff); falloff Harmony |
| `bullet_railgun_overclock` | Range x4 через Buff RailgunShotOverclock | Range `{BaseValue=1200;BuffType=RailgunShotOverclock;BuffMode=Multiply;MaxValue=2400}`, IdealRange `[{600..1200},{1200..2400}]` | `HitOperational/HitEffects/0`: `Damage=0, DamagePool=DamagePool, DamagePoolFactor={BaseValue=1;EffectScaleExponent=1}` (наследует `HitShield`) |
| `bullet_railgun_overclock_fragment` | наследует дальность | наследует x4 Range | ID `cosomoteer.bullet_railgun_overclock_fragment` (опечатка ванили) в whitelist |
| `laser_bolt_small` | Range 260 | Range 1040, IdealRange [360,1040] | falloff Harmony |
| `laser_bolt_large` | Range 260 | Range 1040, IdealRange [360,1040] | |
| `laser_bolt_large_overclock` | Range 260 | Range 1040, IdealRange [360,1040] | |
| `disruptor_bolt` | Range 180 | Range 720, IdealRange [240,720] | |
| `disruptor_bolt_overclock` | Range 230 (`(&BASE/Range)+50`) | `RANGE=920` (IdealRange `[240,&RANGE]` наследуется из базы -> `[240,920]`) | |
| `pd_shot` | Range 200, Overclock 150 | Range `{BaseValue=800; BuffRemap Overclock Replace RemapFrom=[0,1] RemapTo=[800,600]}`, IdealRange 260; `/OVERCLOCK` `RANGE=600` | |
| `ion_beam` | Range 350, Ideal 300 | Range 1400, IdealRange 1200, `Hit/MediaEffectsScaleOverRange=[1,1%]`, `RampUpTime=10`, `Hit/MediaEffectsScaleOverRampUp=[1,1%]`, `ResourceUsageScaleOverRampUp=[1,1]`, `ValueOverRampUp=[1,1]` | remap `GetRangeT` по маркеру `[1,1%]` |
| `ion_beam_overclock` (`/Beam`) | наследует | те же поля явно | |
| `laser_bolt_small_overclock` (BeamEmitter-фрагмент) | Range 260 | Range 1040, IdealRange [360,1040], те же falloff/rampup | |
| `flak_large` | Range 150 | Range 600, IdealRange 560, `Hit/MediaEffectsScaleOverRange=[1,1%]` | без RampUpTime (залп) |
| `flak_large_overclock` (`/Beam`) | Range 150 | Range 600, IdealRange 560, те же falloff | без RampUpTime |
| `chaingun_shot` | Range 240 | Range 960, `Hit/MediaEffectsScaleOverRange=[1,1%]` | без RampUpTime |
| `chaingun_shot_overclock` (`/Beam`) | Range 240 | Range 960, те же falloff | без RampUpTime |
| `resonance_beam` | Range 315 (Buff Overclock 155), Ideal 300/145 | Range `{BaseValue=1260; BuffType=Overclock; ReverseLerp; MinValue=620; MaxValue=1260}`, IdealRange `{BaseValue=1200; ... MinValue=580; MaxValue=1200}`, falloff/rampup как у ion_beam | heat/overload следуют `EffectScale`: `HitOperational/HitEffects/0` `StatusValue={BaseValue=8;EffectScaleExponent=1}`, `StatusValuePool` (225), `MaxCost` (3.5, Min 0.02) - `{Type=EffectScale;ModificationMode=Multiply}`; `HitOperational/HitEffects/1` `StatusValue`/`MaxStatusValue` (0.0016667/0.05 + ThermalIntensity/ThermalRadius Add, ElectronBuff Multiply) + EffectScale; `HitShield/HitEffects/1` `StatusValue` (16.875, ThermalIntensity Multiply 0.67, ElectronBuff) + EffectScale |

Не тронуты (ваниль): `missile_emp/he/thermal/nuke*` (включая stage1/stage2), `mine*`, `mining_beam_small*`, `tractor_beam*`, `manipulator_beam*`, `flak_large_overclock_field` (AoE-поле, `VolumeHit`; `Intensity *=` в `BulletVolumeHit` не попадает под falloff). Whitelist ID пуль с falloff (`CombatRules.BulletFalloffIds`): `bullet_deck`, `bullet_deck_overclock`, `bullet_large`, `bullet_large_overclock`, `bullet_large_overclock_shrapnel`, `bullet_med`, `bullet_railgun`, `cosomoteer.bullet_railgun_overclock`, `cosomoteer.bullet_railgun_overclock_fragment`, `laser_bolt_small`, `laser_bolt_large`, `laser_bolt_large_overclock`, `disruptor_bolt`, `disruptor_bolt_overclock`, `pd_shot`.

## Harmony-патчи 7.2 (12 целей, всего 30; fail-closed)

| Имя | Цель | Priority | Что делает |
|---|---|---|---|
| `combat.sun.ProximityFixedUpdate` | `PlanetDoodad.ProximityEffects.FixedUpdate` | 340 | prefix в GW-режиме: копия ванильной логики с кругом жара 30 км и `SunHeatScale(d)`; instant kill 750 м, crew kill 1875 м, `DamageAvoider` не патчится; эффекты кораблей вне 30 км обнуляются (`Intensity=0`, `Points.Clear`, без End/PlayContinuous); runtime-ошибка в GW -> `return false` (без отката на ванильные 1875 м) |
| `combat.sun.ProximityDraw` | `ProximityEffects.Draw` | 340 | в GW рисует warning circle радиусом 30 км |
| `combat.sun.ProximityMinimap` | `ProximityEffects.DrawOnMinimap` | 340 | в GW круг на миникарте 30 км |
| `combat.sun.ProximityRenderCircle` | `ProximityEffects.GetRenderCircle` | 340 | в GW `Circle(originLoc, 30000)` |
| `combat.weapon.BulletOrigin` | `Bullet(BulletRules, BulletParams, IReadOnlyDictionary<BuffType,float>, bool)` | 330 | только для whitelisted пуль: запоминает старт и `MaxRange` (`Range.GetValue` на спавне) в `ConditionalWeakTable` (`CombatRuntime`) |
| `combat.weapon.MultiHitEffectScale` | `MultiHitEffectRules.DoEffect(HitEffectParams)` | 330 | prefix/postfix: `EffectScale *= f(d,R)` на время вызова для whitelisted `SourceBullet` |
| `combat.weapon.HitShieldPooled` | `DamageEffectRules.HitShield(ArcShield, HitEffectParams)` | 330 | пул-урон по щиту с falloff и `DamagePoolFactor`-эквивалентом (`consumed=ceil(scaled/f)`) |
| `combat.weapon.MediaIntensity` | `MediaEffectParams.Intensity` getter | 330 | postfix: `__result *= f` для whitelisted `SourceBullet` (трейлы/вспышки) |
| `combat.weapon.ClampRangeToWeaponCoverage` | `Weapon.ClampRangeToWeaponCoverage` | 330 | покрытие x4: `min(rawRange, coverageRange*4)` |
| `combat.weapon.BeamGetRangeT` | `BeamEmitter.GetRangeT` | 330 | для боевых лучей с маркером `[1,1%]`: `raw = InvertRangeScaling ? 1-raw : raw`, затем `BeamRangeT(raw)` (плато до R0, 1% на 4R0) |
| `combat.weapon.SensorSightRadius` | `SensorManager.SightRadius` getter | 330 | глобально (все режимы): `__result *= 4`, чтобы наводка/ИИ видели цели на новой дальности (sight/Comms/миникарта/хеш тоже x4) |
| `combat.weapon.BulletSpriteDraw` | `BulletSpriteRenderer.Draw` | 320 | prefix/postfix: цвет вершин `quad` x `f`, размер вокруг центра `0.5+0.5*f` (100%->50%) |

Итого `PATCHES applied=30 failed=0`. Приоритеты 340/330/320 лежат в резерве <400 (таблица в `docs/Tech_Base.md`). Ошибки патчей логируются префиксом `7.2 combat ...` через `LogOnce`.

## Визуал и насыщенность

- Пули/лазерные пули: `BulletSpriteRenderer.Draw` затемняет все 4 вершины `BulletQuad` в `f` раз (альфа и RGB, 100%->1%) и стягивает координаты к центру квада (`sizeScale=0.5+0.5*f`, 100%->50%); исходные `Color`/`Location` восстанавливаются в postfix. Трейлы/вспышки `MediaEffectParams.Intensity` дополнительно умножаются на `f` (getter-postfix только для whitelisted `Bullet.SourceBullet`, без anchored-узлов).
- Лучи: `BeamEmitter` умножает media/hit эффекты на `MediaEffectsScaleOverRange`/`HitEffectsScaleOverRange` (мы задали `[1,1%]`) и на `*OverRampUp` (`[1,1%]` за 10 с), плюс remap `GetRangeT` даёт range-фактор; в логе зонда `mediaScale` считался по формуле луча (`rangeScale*rampScale`), это **не** лог `MediaEffectParams.Intensity` (`combat.weapon.MediaIntensity` для лучей не срабатывает: `SourceBullet=null`; для пуль интенсивность в игре не логировалась).
- Оценка «на глаз» не проводилась (числовые множители в логе/коде; скриншоты не обязательны по плану).

## Ограничения и подводные камни

- **Обзор (багфикс 30.12.2026):** ванильная наводка режет цель по зрению команды: `WeaponTarget.IsValid(requireSight:true)` -> `Target.IsWithinSightOfTeam`, `TurretWeapon.IsTargetValid` и `FixedWeapon` -> `Sim.Ships.TeamSightCirclesContains`; у тестовых Kingfisher/Hardhat `Sensors.SightRadius ≈ 410 м` (`aSight=410.388`). Постфикс `combat.weapon.SensorSightRadius` умножает `SensorManager.SightRadius` на `CombatRules.WeaponRangeMultiplier` (x4 -> ~1640 м) **во всех режимах**, как и глобальные rules x4/falloff: в Career/Creative/Skirmish с модом наводка/ИИ/`AttackCommand` тоже видят x4 дальность. Побочные эффекты: sight circles/fog-of-war, радиус миникарты и `CommsRadius` x4 (в Career `AIDialogueModule` использует `CommsRadius`), `GetIntegrityHash` сенсоров хеширует x4 значение (одинаково у модовых пиров). Временный зонд 10v10 ставил Harmony-префиксы `Ship.IsWithinSightOfTeam => true`/`TeamSightCirclesContains => true` (удалены); повторный бой 10v10 после отвязки sight от GW-гейта не перезапускался (см. «Не проверено»).
- **Целочисленное усечение:** `DamageEffectRules` умножает `Damage.GetValue(effectParams)` на `damageFactor` и кастует в `int`; при 1% от малого урона (`pd_shot` 35 -> 0.35) урон 0. В замере `disruptor_bolt` на 726 м (дальше R=720) дал `effectScale=0.01`, `damage=1` (база ~100 * 0.01). Не патчим, документируем.
- **Пул-урон:** `HitShieldPooled` заменяет ванильный `HitShield` только в узком условии (whitelisted пул + `f<1`), ветка прямого урона скопирована; пул по деталям - через rules `DamagePoolFactor` (deck_overclock, railgun_overclock, `bullet_railgun` PenetratingOperational).
- **Пули из старых сейвов:** `[GenericConstructor] Bullet(GenericSerialReader)` вызывает `: this(...)` - наш пропатченный 4-арг конструктор, поэтому у пули из сейва origin = позиция сохранения (falloff после загрузки сбрасывается в 1). При `isNew=false` postfix не снимает `MaxRange` (у загруженной пули `Buffs` восстанавливаются после конструктора, например `bullet_railgun` 1200->2400), и `BulletFalloff` берёт живой `Range.GetValue`; у новых пуль `MaxRange` снимается на спавне. Fallback в `CombatRuntime.BulletFalloff` (пуля без нашего конструктора) ставит origin в первую увиденную позицию и тоже идёт по живому `Range.GetValue`.
- **Производительность falloff:** whitelist проверяется через `Lazy<HashSet<ID<BulletRules>>>` (без `ID.ToString()` под глобальным локом на каждый хит/кадр); origin запоминается только для whitelisted пуль.
- **MP:** rules и Harmony-патчи falloff глобальны и должны быть одинаковыми у всех игроков (мод установлен у обоих). Синхронизация/проверка на 2 ПК в 7.2 не выполнялась.
- **AI и дальность:** `Weapon.ClampRangeToWeaponCoverage` масштабирует пользовательский coverage x4; `IdealRange` в rules сдвинуты x4; `AttackCommand`/`AIDefaultAttackRadiusAndRotationModule` ограничены `Sensors.SightRadius` (см. «Обзор», теперь x4 глобально); `StasisLiveRange=2500` м остаётся.
- **Отложенные minor ревью:** `ClampCoveragePostfix` применяет x4 к coverage всех стволов, включая ракеты/мины/утилитарные (их rules/дальность не менялись); фильтр по whitelist отложен. `Impulse` у `bullet_deck_overclock`/`bullet_railgun_overclock` и `StatusValue` (fire size) у `bullet_large_overclock_shrapnel` без `EffectScaleExponent` - импульс/сила поджога не затухают (урон и шанс поджога - да). Маркер `[1,1%]` в `BeamRangeTPostfix` молча отключает remap при частичном переопределении полей луча.
- **Отложенные minor багфикса (30.12.2026):** вложенный `DoEffect` с тем же `SourceBullet` (`Feedback`/`Repeating`/`ChainLightning` в модовых деревьях) даёт `f^2`; read-modify-write `MediaEffectParams.Intensity` (`BulletVolumeHit`, anchored-эффекты) для модовых пуль может дать `f^N`; у homing `bullet_railgun` falloff считается по хорде (разница <~1%), falloff после загрузки сейва сбрасывается в 1 (задокументировано). В ванильных whitelisted пулях эти ветки не срабатывают.
- **Жар:** Harmony prefix копирует приватную логику `ProximityEffects.FixedUpdate`; при обновлении игры сборка/патч fail-closed (мод не загрузится) - обновлять при апдейте. Runtime-ошибка в GW не откатывается на ванильные 1875 м (`return false` в FixedUpdate/Draw/Minimap; `SunRenderCirclePostfix` в catch выставляет круг 30 км), логируется одной строкой `7.2 combat sun ... error`. `DamageAvoider` не расширялся (иначе ИИ/команды обходили бы 30 км); crew kill остался в ванильном круге 1875 м. Корабли вне круга 30 км: `Intensity=0`/`Points.Clear()` (без `EndContinuous`/`PlayContinuous` - повторный `PlayContinuous` дублирует `_playingEffects`/утекает `SimParticleSystem`).

## Проверено в игре (30.12.2026, временный DevCombatProbe, удалён; сборка 29 патчей)

Сцена: Observer `.test-run` (сейв `heavytest`, 425k, seed 13532951802464763116, база `(265003.8,-153000)`), 10 Kingfisher против 10 Hardhat, 6 фаз удержания (1380/730/330/1000/280/195 м, 60 с); лог-копия `D:\Temp\gwc72_log_20261230.txt`:

- Жар: Falconet на 9500 м - `health 62000->0`, `parts 24->0`, `heatScale=1`; на 31000 м - `health 62000->62000`, `parts 24->24`, `heatScale=0`.
- Пули: `laser_bolt_small` 2777 хитов до 998.311 м (R=1040, `scaleMin=0.0291`, nearR0=526, nearR=320), `disruptor_bolt` 2916 до 726.039 м (R=720, nearR0=418, nearR=786), `bullet_med` 498 до 725.659 м (R=760, nearR0=216, nearR=22), `bullet_large` 179 до 719.077 м (R=760, nearR0=9, nearR=11); `effectScale` на R0 0.978-1.0, у R 0.01-0.08; 5 ключей в сводке.
- Луч `ion_beam_emitter` (R=1400): 15784 хита, `distMax=1369.531`, `nearR0=8264`, `nearR=3592`, `rampT` 0.25/0.5/0.75 с шагом ~2.5 с (полные 10 с), `rangeScale` 0.0388 на 1369 м и 1 на <350 м, `mediaScale=rangeScale*rampScale` 0.0004 на 4R0 после ramp=1.
- FPS: 8 окон `WORLD perf label=combat-10v10-*`: `fpsAvg=150.6..162.5`, `fpsMin=34.2` (окно 01, стартовый гич) и 89.1..101.1 в окнах 02-08, `frames=599`, `ships=21`, `doodads=65`.
- Временный зонд/хук удалён: `DevCombatProbe.cs`, вызов в `GlobalWarModeManager.cs`, `dev-combat.txt` удалены; в финальном `build\mod\GlobalWar.dll` нет строк `DEVCOMBAT`/`COMBAT`/`combat-10v10`/`DevCombatProbe`.
- Покрытие сцены: хиты в логе только у `ion_beam`, `laser_bolt_small`, `disruptor_bolt`, `bullet_med`, `bullet_large`; railgun (1200/2400), railgun overclock/fragment, chaingun (960), flak (600), `laser_bolt_large`/overclock (1040), `pd_shot` (800/600), beam overclock и `resonance_beam` в живой сцене не проверялись (только тесты `mod.rules`/формулы); щиты/`HitShieldPooled`/пул-урон и `MediaIntensity`/quad-визуал пуль в игре не логировались и на глаз не смотрелись.
- После правок ревью (`SensorSightRadius`, overrides `resonance_beam`/`bullet_railgun`, `disruptor_bolt_overclock` IdealRange, `InvertRangeScaling`): чистый смоук 30 патчей `D:\Temp\gw72_log_clean_smoke30.txt` - `PATCHES applied=30 failed=0`, `BOOT ok`, `MODE loaded`, `WORLD loaded`, `STRAT blueprints ok=44 missing=0`, ошибок 0; правила с новыми Overrides загружены игрой без ошибок разбора.

- **Солнце-безопасная раскладка (багфикс 30.12.2026):** `WorldGenerator.SunSafeRadiusMeters = 30 км + 11 км = 41 км`; `HomeSpawn = max(0.2R, 41 км)`, точки/поля/станции/флоты/конвои вне зоны жара (подробности и старые сейвы - `docs/Tech_World.md`). `StrategyAdapter.CreateShip` пушит корабль наружу heat-push + `AvoidAsteroidOverlap` + clamp к `maxR` до 6 итераций и финально проверяет зону жара/maxR.
- Багфикс 30.12.2026 (после 12 багхантеров и drift-check): чистый смоук `.test-run` (`D:\Temp\gw72_bugfix_smoke3.txt`, гейм-лог `D:\Temp\gw72_bugfix_smoke3_game.txt`): `PATCHES applied=30 failed=0`, `BOOT ok`, `MODE loaded seed=13532951802464763116 worldRadius=425000 Observer`, `WORLD loaded radius=425000 doodads=65 ships=110 sectors=151`, `STRAT blueprints ok=44 missing=0`, `STRAT cache bytes=1737444 ms=17.61`, `MODE START loaded=True`, `perf startup fpsAvg=164.2 fpsMin=68.6`, ошибок/исключений 0; `514/514` тестов, 50 ч `stateHash=f25168f0ecb7b5a2` `DETERMINISM ok` `invariants=0` (`D:\Temp\gw_sim_50h_023.json`; тот же хэш, что `021`/`022`). Ранняя проверка на старой сохранёнке `heavytest` (`D:\Temp\gw72_bugfix_smoke_legacy.txt`): `WORLD loaded radius=425000 doodads=65 ships=1 sectors=151`, `STRAT materialize fallback record=F134 ships=8 spawned=8`, ошибок 0.

## Не проверено / риски

- MP 2 ПК, 300k/600k, длительный бой, другие моды-шуты (другие ID/правила).
- Щиты и пул-урон в живой сцене (в сцене 10v10 нет щитов; покрыто тестами правил и кодом).
- Штатная наводка/ИИ на 700-1400 м после `SensorSightRadius` в живом бою не перепроверялась (патч применён, 10v10 не перезапускался).
- FPS у солнца: старые 8 окон 10v10 сняты на базе в 85 км от солнца (вне круга 30 км); нагрузка 30 км raycast'ов и частиц на флоте у солнца не мерилась (гипотеза о просадке; отдельная сцена - перф-гейт 7.7).
- Не-GW режимы (Career/Creative/Skirmish) с включённым модом: живой прогон не делался; по коду sight/Comms x4 глобальны, жар остаётся ванильным вне GW (`return true` в sun-патчах), патчи 30/0 применяются при загрузке мода в любом режиме.
- Визуал на глаз (скриншоты/видео), 1280x720/EN, ручной бой игрока; вход/выход корабля за 30 км и исчезновение визуального эффекта жара в живой сцене проверены по коду/декомпилу, не скриншотом.
- Живой бой прочих стволов и статусов `resonance_beam` (heat/overload с `EffectScale`) - только тесты `mod.rules`.

## Воспроизведение

- Тесты/сборка: `pwsh -File scripts\build.ps1` (514/514, `SimHarness smoke ok`, лог `D:\Temp\gw72_bugfix_build3.log`; `build2` - те же 512 + правки ревью до двух тестов дрейфа). 50 ч: `dotnet run -c Release --project tests\GlobalWar.SimHarness -- --hours 50 --seed 123456789 --radius 425000 --determinism --report D:\Temp\gw_sim_50h_023.json` -> `stateHash=f25168f0ecb7b5a2`, `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`.
- Смоук (багфикс 30.12.2026, финальная сборка, `D:\Temp\gw72_bugfix_smoke3.txt`): `scripts\prepare-test-profile.ps1`, запуск `D:\steam\steam.exe -applaunch 799600 ...` (см. `AGENTS.md`), лог `.test-run/save/Mods/globalwar/global-war.log`: `PATCHES applied=30 failed=0`, `BOOT ok`, `MODE loaded`, `WORLD loaded radius=425000 doodads=65 ships=110 sectors=151`, `STRAT blueprints ok=44 missing=0`, `MODE START`, `fpsAvg=164.2 fpsMin=68.6`, ошибок 0; ранняя проверка на `heavytest` - `D:\Temp\gw72_bugfix_smoke_legacy.txt` (`STRAT materialize fallback record=F134 ships=8 spawned=8 restored=0`).
- Повтор замера 10v10: воссоздать временный зонд по `specs/019-stage7/7.2-combat/plan.md` (состав сцены/логов описан в плане; временные sight-префиксы больше не нужны - обзор масштабирует мод), после замера удалить.

## 7.5 (итерация 023): ИИ флотов, команды, Q113, снимок боя

- `StrategyAdapter.AttachFleetAi`: флотам/конвоям создаётся свежий `ShipAI` по `GameApp.Rules.ShipAIs[new ID<ShipAIRules>("Normal")]`, удаляются все `StrategyModules` (иначе `AggroEnemies`/`AreaPatrol` перетирают confirmed-очередь), остаются tactics/targeting/comms; `Origin = spawnPos`; старый `ship.AI` (после decode) отвязывается и `Dispose()`; preflight `STRAT fleet ai ok=Normal`, отсутствие - permanent `ai missing: Normal`. После `Ships.Add` для флотов и станций вызывается `ship.Commands.RefreshCanExecuteCommands()` (blueprint-loaded корабли иначе оставались с `CanExecuteCommands=false`).
- `StrategyRuntime.CommandPinnedShips`/`IssueMoveForPinnedUnit`: единственный владелец confirmed-очереди; в pending-паре выдаёт `AttackCommand` на живую цель (`Target` + `IsValid()`, включая радар `IsWithinRadarOfTeam`; невалидная - fallback `MoveCommand`), вне боя - `MoveCommand` к цели режима (retreat/patrol/enroute/attack/hunt/конвой); кэш `_commandTargets` = `FleetCommandRules.BuildCacheKey` (для Attack-цели без позиции, чтобы движущаяся цель не перевыдавала команду каждые 0.25 с), сброс на materialize/demat/гибель/`ResetRuntimeState`; лог `STRAT cmd record=... mode=... cmd=Attack|Move target=... targetId=... ships=N`.
- Q113 C: `BoostAiPolicy.CanStart(..., modeAllowsBoost)` - ИИ-разгон только в `retreat`/`move`; при смене режима на attack/patrol/hunt или бое/враге в 30 км (`HasHostileNearby`) AI-буст отменяется (`NotifyAiCombat`/`CancelAiBoost`, оба только при `state.AiStarted`); `TryStartAiBoost` проверяет `BoostAiPolicy.CanStartForAiShip` (`BoostMath.cs:317`), который отсекает корабль игрока (`isHumanPlayerShip`) до запуска AI-буста.
- Снимок `StateBytes`: перед `EncodeShipState` `StrategyAdapter.ClearAttackTargetForSnapshot` заменяет confirmed `AttackCommand` на `MoveCommand` в текущую точку (`ClearConfirmed()` убирает старую команду), иначе `AttackCommand.Target` тянул бы граф корабля-цели в снимок; после ремата команда перевыдаётся.
- Экипаж: `CrewFromShip` + `Crew=-1` для blueprint-only записей (см. `Tech_Sim.md` §19) - без этого `CommandPointsProvided < CommandPointsUsed` и `ShipAI.FixedUpdate` не исполнял команды. Смоук (`gw75_smoke_combat.log`): `cmd=Attack`, `realbattle`, `StationDestroyed by=1`, `RealBattleResolved`.
### 7.5.1 (31.12.2026, багфикс по багханту `specs/019-stage7/bughunt-7.5/`)

- Команды: fallback-Move к живой цели pending-пары сверяет `MoveCommand.Location` с `FormationPosition(moveTarget, i, maxR)` (допуск 100 м) — движущаяся цель вне радара не теряется; pinned-флот без стратегической цели в pending-паре получает команды через fallback `fleet.Position` (Attack/Move к живой цели пары); без цели и без боя AI-буст отменяется (`CancelAiBoostWithoutTarget`), конвои тоже — Q113 не оставляет разгон в запрещённом режиме.
- Снимок/экипаж: `CreateShip` после decode и установки `spawnPos` чистит legacy confirmed `AttackCommand` (Move идёт в `spawnPos`); станция в `TryGetLiveShipForUnit` проверяет `ExistsInSim`/junk; `CollectPendingKeys` заменён на scratch `_runPassPendingScratch`.
## 7.8 (итерация 026, 31.12.2026): MVP 10v10, сверх-разгон x5-x10 в бою, негативные сценарии

> С 01.01.2027 (8.6a/B+C, конфиг v5) дефолтный потолок буста снижен x10 -> x7 (`BonusPerSuperEngine=0.4`, `MaxMultiplier=7`); числа x10 ниже - исторический замер 7.8. См. `docs/Tech_Tunnels.md`, `specs/020-stage8/8.6a-tunnels/audit.md` §9.

Проверено в `.test-run` (канонический Observer-сейв, `AutoSave=false`, профиль `.test-run`, сид состава `123456789`; временный сценарный хук `gw-scene.json` удалён после приёмки 7.8, в финальной DLL его строк нет). Логи: `D:\Temp\gw78_{mvp10v10,mvpboost,mvpai,mvpzone,qsl}.log`, скриншоты `D:\Temp\gw78_{mvp10v10,mvpboost,mvpai,mvpzone}.png`, итог - `specs/019-stage7/7.8-mvp/audit.md`.

### MVP 10v10 (`mvp10v10`, 2 повтора одного сида)

- Одна система, 2 фракции A (0) и B (1): A - `Kingfisher` x10, B - `Flamelicker` x10 (Medium, `BlueprintCatalog.Pick`), позиции `HomeSpawn +/- 2000 м` (4 км < 8 км контакт), 20 `ShipRecord`, `State=Patrol`; бой идут сами (только команды `StrategyRuntime`, ручных нет).
- Повтор 1: `RealBattleResolved` на тике 211 (лимит 600), победитель `winner=0`, `dmgA=1.000` (B потеряла 10/10), `dmgB=0.445` (A потеряла 4/10), `dup=0`, `nan=0`, `extra=0`, `pairs=0`, `factions=0/1`. Повтор 2: тик 216, `winner=0`, `dmgA=1.000`, `dmgB=0.397`, потери 3/10 и 10/10, `dup=0`, `nan=0`, `extra=0`. Все `CRIT` ok=1 в обоих повторах; `SCENE validate errors=0`.
- FPS (battle-зонд 7.7, таблица 7.6 `Tech_Perf.md`): r1 `fpsAvg=161.9`/`fpsMin=15.1`/`fpsP5=121.8`, r2 `162.6`/`22.7`/`121.5`; sustained-критерий владельца (31.12.2026) выполнен (`fpsAvg>=60`, `fpsP5>=30` по худшему повтору), `fpsMin` - одиночные фоновые всплески.

### Сверх-разгон в бою (`mvpboost`)

- Чертёж `globalwar.boost_probe` (генератор `scripts/build_boost_probe_ship.py`, `mod/ships/boost_probe/`): шаблон `Model-L` + 5 `globalwar.super_engine` + 1 `cosmoteer.shield_gen_small` + 8 structure-клеток, 54 детали, масса в игре 106.7 т (<=3000 т). Второй корабль игрока - ванильный стартовый `Model-S` (масса 65.7 т, 0 сверх-двигателей). Оба `PlayerIndex=0` (`human=1`, SP `HumanPlayersIndexes=[0]`), в Observer-сейве.
- В бою (battle-зонд активен) нажатием тем же путём, что K (`BoostManager.HandleToggle`): `boost_probe` -> `BOOST toggle ... plannedM=10 super=5 mass=106,7` и `BOOST ship=... Idle->Charging m=10 super=5`, `Model-S` -> `plannedM=5 super=0` (`Idle->Charging m=5`). Через 10 с оба `Charging->Active` (`m=10`/`m=5`), затем под огнём B в `Active` получен урон (`SCENE boost hit tag=boost/plain phase=Active systems=0`), после ручной отмены `Active->Recovery` и `Recovery->Idle`.
- Щиты/оружие выключены в Charging/Active/Recovery: `SCENE boost ... systems=0 shieldHit=0 weaponFire=0` (проверялись `ShipBoostState.SystemsEnabled`, `ArcShield.ValidateShieldHit`, `Weapon.HasPermissionToFire()`), до старта в Idle `systems=1 shieldRes=5900 weaponFire>0` (на спавне `shields=6000`). В Active/Recovery `shieldRes` логировался наблюдением (ванильный `BatteryConsumer` может подзаряжать хранилище при `!SystemsEnabled`, `ValidateShieldHit=false` не даёт щиту принимать урон; `ZeroShields` пишет 0 на входе в Charging и Idle).
- Срыв разгона уроном: третий корабль игрока (`boost_probe`) в 0.8 км от B получил урон в Charging -> `BOOST charge cancelled by damage ship=... phase=Charging` + `Charging->Recovery` (hp 0.998 против 1.000 на входе в Charging), затем `Recovery->Idle systems=1`. Лог добавлен в `BoostManager.OnPartDamaged` (только лог, поведение прежнее).
- ИИ в бою: `SCENE aiboost active=0` (у кораблей A/B нет не-Idle состояния буста, `BOOST ai start` для них нет).
- `CRIT x10/x5/systemsOff/weaponsOff/shieldsOff/damageCancel/idleRestored/aiboost` все ok=1.

### ИИ: разгон только вне боя, отмена при сближении (`mvpai`)

- A (`Kingfisher` x10, `State=Patrol` + `TargetPosition` -> `mode=move`, `AllowAiBoost=true`) стартует в 34 км от B (`Flamelicker` x10, `Patrol`), A в 9 км и B в 25 км от камеры. `HasHostileNearby` 30 км не находит врага -> `TryStartAiBoost` -> `BOOST ai start ship=... name="Kingfisher" -> Charging plannedM=5 super=0 mass=238,6` (лог добавлен в `TryStartAiBoost`); при сближении до 30 км `NotifyAiCombat` -> `BOOST ai cancel ship=... phase=Active reason=combat` для всех 10 кораблей A (лог `ForceCancelToIdle` теперь пишется и для AI-стартовавших, не только human); после контакта `activeA=0 activeB=0`, `violation=0`, `CRIT aiBoostOutOfCombat/aiCancelOnContact/aiNoBoostInCombat` ok=1. Контакт 30 км (`HasHostileNearby`) - первый контур; pending-пара 8 км (`NotifyAiCombatForPendingPairs`) - второй, в этой сцене сработал первый.

### Уход за 35 км (`mvpzone`)

- После первой потери (`live=19 pairs=1`, 43.8 с) камера уходит на +45 км -> break пары, `STRAT dematerialize` обеих сторон F90001/F90002, автобой: `SCENE zone result real=0 battle=1 pending=0 live=0 dup=0 nan=0 extra=0`, `CRIT zone ok=1` (dematBoth=1, resolvedOnce=1, autobattle=1).

### QuickSave/Load в середине боя (`qsl`)

- В `mvpboost` на Active-фазе отправлены Ctrl+S (QuickSave) и Ctrl+L (QuickLoad): `BOOST snapshot cancel ship=... name="boost_probe"/"Model-S" phase=Active reason=snapshot` (буст не сериализуется, `PrepareBoostSnapshotsForSave` снимает его перед снимком), затем `MODE loaded` (новый GameRoot/менеджер), `STRAT adopt tagged=20 stale=0`, `SCENE remove probes n=3` (пробы удалены по тегу `globalwar.probe` до baseline), сцена стартует заново с чистыми `Idle`/`shields=6000`, снова доходит до всех `CRIT` и `SCENE ALLDONE`; дублей и ошибок нет.

### Не проверено (7.8)

- MP 2 ПК и кооп (этап 13); поведение разгона на 300k/600k и на крупных кораблях (>3000 т, x<10 - только формулы `BoostMath` и тесты); длительный бой 10v10 сверх 10 мин (лимит 600 тиков не превышался: 211/216 тиков); визуал разгона на глаз (скриншоты в `D:\Temp\gw78_*.png` - только как факт кадра, числа в логах).
