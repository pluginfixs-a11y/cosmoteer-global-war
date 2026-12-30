# 7.2 багхант: оружие/дальность/falloff (iceman-02)

База: коммит `8a9a17e`. Источники (прочитано): `specs/019-stage7/reports/hy4-02-weapons-range.md`; декомпил `D:\Temp\decomp\cosmoteer` (`Cosmoteer.Ships.Parts.Weapons/{BeamEmitter,BeamEmitterRules,EmitterRules,Weapon,FixedWeapon,TurretWeapon}.cs`, `Cosmoteer.Bullets/{Bullet,BulletRules}.cs`, `Cosmoteer.Bullets.Death/{BaseBulletDeath,BulletDeathByLifetime,BulletDeathByDistanceTraveled}.cs`, `Cosmoteer.Bullets.Hits/{BulletSimpleHit,BulletPenetratingHit,BulletVolumeHit}.cs`, `Cosmoteer.Bullets.Graphics/{BulletSpriteRenderer,BulletSpriteRules}.cs`, `Cosmoteer.Simulation.HitEffects/DamageEffectRules.cs`, `Cosmoteer.Simulation.Stasis/SimStasisManager.cs`, `Cosmoteer.Simulation/SimRules.cs`), `D:\Temp\decomp\halfling` не понадобился для фактов (Range<float> поведение подтверждено по BeamEmitter/GetRangeT); данные `D:\steam\steamapps\common\Cosmoteer\Data/{cosmoteer.rules,shots/**}`; код `src/CosmoteerGlobalWar/BoostPatches.cs`, `mod/mod.rules`, `scripts/{install-mod,prepare-test-profile,build}.ps1`. Счёт: blocker 0 / major 6 / minor 3 / quickwin 1. Reviewer (`iceman-contributor-free`, ses_d38d358f9ffeQH05ga3907Brpk): 5 minor-расхождений по цитатам/строкам, по сути кода расхождений нет; правки внесены.

## Проверка hy4-02-weapons-range.md (ошибки/пропуски)
- [minor] [specs/019-stage7/reports/hy4-02-weapons-range.md:6,20] — цитата/ссылка `StasisLiveRange=2500, cosmoteer.rules:80-82` неточна по строке источника: `Data/cosmoteer.rules:80` = `StasisCellSize=2500`, `:81` = `StasisLiveRange=&StasisCellSize`, `:82` = `StasisPreloadRange=(&StasisLiveRange)*1.5` (число верное) → риск: ложный ориентир при правке → фикс: указывать `:80-82 (CellSize/Live/Preload)`.
- [minor] [specs/019-stage7/reports/hy4-02-weapons-range.md:18] — «Type = TargetHoming есть и в bullet_railgun.rules:24» буквально верно, но это `Components.Homing.Type=TargetHoming` (компонент), а верхний тип пули `Physics.Type=CirclePhysics`; формулировка «исключить все самонаводящиеся» опасна именно поэтому → фикс: писать «есть компонент Homing TargetHoming», исключать по явному ID/семейству.
- [major] [specs/019-stage7/reports/hy4-02-weapons-range.md:6,14] — пропущен `StretchRange`: `BeamEmitter.cs:1783` считает `GetRangeT()` от `StretchRange ?? Range` (а не только Range). `tractor_beam/tractor_beam.rules:4-6` имеет `Range=300 StretchRange=600`; x4 только Range даст T/визуал/кламп не по ожидаемой 4x-дистанции → риск: трактор-луч станет несогласованным (урон/эффект/длина) → фикс: инвентаризовать и масштабировать StretchRange/IdealRange вместе.
- [major] [specs/019-stage7/reports/hy4-02-weapons-range.md:14] — неполный список производных: `mining_beam_small_overclock.rules:3,11,14` задаёт `RANGE=BASE+50` (`:3`), `Range=&~/Range` (`:11`), `AttenuationLimit` (`:14`); `disruptor_bolt_overclock.rules:3,17` задаёт `RANGE=(&BASE/Range)+50` и `Range=&~/RANGE` (не `:1`, там `BASE`); `laser_bolt_*_overclock.rules` `Range=&BASE/Range` (следуют за базой — ОК при правке базы, но надо зафиксировать); `missile_nuke_stage2.rules:2-3,24-26` `Range=&<stage1>/Range`, смерть `DeathByDistanceTraveled` с `Distance=(&~/Range)*3` (stage1 Lifetime фиксирован 1.25) → риск: «x4 везде» незаметно пропустит overclock/ссылочные правила → фикс: явная таблица наследования.
- [major] [specs/019-stage7/reports/hy4-02-weapons-range.md:6] — не отмечено: `GetRampUpT()` при `RequireHitForRampUp` (`BeamEmitter.cs:1794-1825`) сбрасывает спад при потере попадания (`_hitEndTime` ветка 1815-1821 даёт min(rampUp, rampDown)), поэтому «непрерывный спад по времени удержания» ломается на прерывистом контакте; также `ResourceUsageScaleOverRampUp`/`ValueOverRampUp` по умолчанию `[0,1]` (`BeamEmitterRules.cs:219,227`) — инверсия `[1,1%]` без явного override изменит потребление/Value → риск: луч станет почти бесплатным/бесполезным по Value → фикс: при rampup-инверсии явно задать `ResourceUsageScaleOverRampUp=1` и проверить `ValueOverRampUp`.

## 2a. Инвентаризация Data/shots (все *.rules)

Точки чтения Range в коде: `BeamEmitterRules.GetRange` (`BeamEmitterRules.cs:326-329`) и прямое `Rules.Range.GetValue`/`StretchRange` в `BeamEmitter.cs:1331,1783`; `BulletRules.Range/IdealRange` (`BulletRules.cs:33-45,128-136`); `BulletDeathByLifetime` берёт `Lifetime` или `Range/Speed` (`BulletDeathByLifetime.cs:28-33`); `BulletDeathByDistanceTraveled` берёт `Distance` или `Range` (`BulletDeathByDistanceTraveled.cs:30-37`); `EmitterRules.GetRange/GetIdealRange` абстрактны (`EmitterRules.cs:107-112`).

| Файл (ID) | Range | Lifetime | Type/смерть | Примечание |
|---|---:|---:|---|---|
| bullet_deck/bullet_deck.rules (cosmoteer.bullet_deck) | 190 | auto | CirclePhysics, DBL | обычная пуля |
| bullet_deck/overclock/bullet_deck_overclock.rules (cosmoteer.bullet_deck_overclock) | (&BASE/Range)*2 |  | DamagePool | derived: станет x8 если база x4 |
| bullet_large/bullet_large.rules (cosmoteer.bullet_large) | 190 | auto | CirclePhysics, DBL |  |
| bullet_large/overclock/bullet_large_overclock.rules | &BASE/Range |  | SpawnBullets | derived, следует за базой |
| bullet_large/overclock/bullet_large_overclock_shrapnel.rules (cosmoteer.bullet_large_overclock_shrapnel) | (&Death/Lifetime/0)*Speed | [0.5,0.65] | CirclePhysics, DBL | derived, дальность от Lifetime |
| bullet_med/bullet_med.rules (cosmoteer.bullet_med) | 190 | auto | CirclePhysics, DBL |  |
| bullet_railgun/bullet_railgun.rules (cosmoteer.bullet_railgun) | 300 (Buff RailgunShot, MaxValue=600) | auto | CirclePhysics+Homing(TargetHoming), DBL | НЕ ракета; самонаводящаяся пуля/рельсотрон |
| bullet_railgun/overclock/*_fragment.rules (cosomoteer.* опечатка ID) | нет Range |  |  | осколок, без Range |
| bullet_railgun/overclock/*_overclock.rules | нет Range |  | DamagePool | override урона |
| chaingun_shot/chaingun_shot.rules | 240 |  | Beam | луч |
| chaingun_shot/overclock/chaingun_shot_overclock.rules | наследует Beam |  | Beam override | override hit/attenuation |
| disruptor_bolt/disruptor_bolt.rules (cosmoteer.disruptor_bolt) | 180 | auto | CirclePhysics, DBL | лазер/болт-пуля |
| disruptor_bolt/disruptor_bolt_overclock.rules (cosmoteer.disruptor_bolt_overclock) | (&BASE/Range)+50 (=RANGE:3, Range:17) |  | StatusApplication | derived +50 |
| flak_large/flak_large.rules | 150 |  | ExplosiveDamage | шрапнель/флак (нет DBL в верхнем файле) |
| flak_large/overclock/flak_large_overclock_field.rules (cosmoteer.flak_large_overclock_field) | 0 | 4 | CirclePhysics, DBL | поле, не дальность оружия |
| flak_large/overclock/flak_large_overclock.rules | нет Range |  | SpawnBullets | спавнер |
| ion_beam/ion_beam.rules | 350 (Ideal 300) |  | Beam | луч, HitEffectsScaleOverRange=[1,80%] |
| ion_beam/ion_beam_overclock.rules | наследует |  | Buff/Beam override | MediaEffectsScaleOverRange=1 (сброс), HitEffectsScaleOverRange остаётся [1,80%] (:36-37) |
| laser_bolt_large/laser_bolt_large.rules (cosmoteer.laser_bolt_large) | 260 | auto | CirclePhysics, DBL | лазерная пуля |
| laser_bolt_large/overclock (cosmoteer.laser_bolt_large_overclock) | &BASE/Range |  | AreaDamage | следует за базой |
| laser_bolt_small/laser_bolt_small.rules (cosmoteer.laser_bolt_small) | 260 | auto | CirclePhysics, DBL | лазерная пуля |
| laser_bolt_small/overclock | &BASE/Range |  | Damage | следует за базой |
| manipulator_beam/manipulator_beam.rules | 450 |  | Beam | утилитарный луч |
| mine/mine.rules (cosmoteer.mine) | 600 |  | CirclePhysics | мина-выстрел |
| mine/mine_deployed.rules (cosmoteer.mine_deployed) | 0 | 60 | CirclePhysics, DBL | задеплоенная мина |
| mine/mine_shrapnel.rules (cosmoteer.mine_shrapnel) | 40 | [1,1.3] | CirclePhysics, DBL | дальность от Lifetime (коммент в rules) |
| mining_beam_small/mining_beam_small.rules | 150 (Ideal 140) |  | Beam | майнинг |
| mining_beam_small/mining_beam_small_overclock.rules | (&BASE/Range)+50 (=200), Range=:11 |  | Beam override | derived +50 |
| missile_emp/missile_emp.rules (cosmoteer.missile_emp) | 700 | 12 | CirclePhysics+TargetHoming, DBL | ракета, явный Lifetime |
| missile_he/missile_he.rules (cosmoteer.missile_he) | 450 | 15 | BoxPhysics+TargetHoming, DBL | ракета |
| missile_nuke/missile_nuke_stage1.rules (cosmoteer.missile_nuke_stage1) | 250 | 1.25 | CirclePhysics, DBL | ракета-ступень |
| missile_nuke/missile_nuke_stage2.rules (cosmoteer.missile_nuke_stage2) | &stage1/Range |  | CirclePhysics, DBD (Distance=Range*3) | derived от stage1 |
| missile_thermal/missile_thermal.rules (cosmoteer.missile_thermal) | 450 | 15 | BoxPhysics+TargetHoming, DBL | ракета |
| pd_shot/pd_shot.rules (cosmoteer.pd_shot) | 150 | auto | BuffRemap, DBL | ПД-пуля |
| resonance_beam/resonance_beam.rules | 315 (mod buff) |  | Buff (beam-like) | динамический Range |
| tractor_beam/tractor_beam.rules | 300 (Stretch 600, Ideal 300) |  | Beam | StretchRange критичен |

Не-боевые/частицы: `*/particles/*.rules` имеют Lifetime/Type Particles, Range не задают (не оружейная дальность). `chaingun_shot`/`resonance_beam`/`tractor_beam`/`manipulator_beam`/`ion_beam`/`mining_beam_small` — beam-правила (Type/компоненты beam).

## 2b. Falloff урона снарядов (дистанция)
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Bullets\Bullet.cs:107,198,223-229,387] — `EffectScale` константа спавна (не дистанция/время). `Lifetime=LogicalTime-SpawnedAt` есть, но в уроне не используется.
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Bullets.Hits\BulletSimpleHit.cs:280,309; BulletPenetratingHit.cs:818,825; BulletVolumeHit.cs:302,337,340; Cosmoteer.Bullets.Death\BaseBulletDeath.cs:65,83] — итоговый `EffectScale = base * hitRules.*Scale.GetValue(Bullet, Bullet.EffectScale)` (у Volume ещё `* intersectionData.Length` в `:340`); дистанция не входит. Для 7.2 нужен единый distance-factor в этих 4 точках (или общий helper) на путь пули.
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.HitEffects\DamageEffectRules.cs:133,179,217,262] — урон округляется в `int` после `Damage.GetValue(effectParams) * damageFactor`; щит (`:179`), часть/броня (`:133` через `part.OnHit`), пуля (`:217`), экипаж (`:262`) масштабируются одинаково множителем и потом int-транкацией. 1% от малого `BaseValue` (напр. pd_shot 35) станет 0 → «1% на максимуме» недостижим для малых значений без минимального floor/другого округления.
- [minor] [D:\Temp\decomp\cosmoteer\Cosmoteer.Bullets.Death\BulletDeathByLifetime.cs:28-33; BulletDeathByDistanceTraveled.cs:30-37] — `LifetimeRemaining/DistanceRemaining` фиксируются при создании из `Range/Speed`; in-flight пули после смены Range живут по старой дальности.

## 2c. Лучи (BeamEmitter)
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitter.cs:1777-1789] — `GetRangeT()` = `InverseLerp(0, StretchRange??Range, _length)` + optional `InvertRangeScaling` (`:1784-1788`); при `IsToggleOn=false` возвращает 0. T клампится Lerp/InverseLerp (двухточечный `Range<float>`), поэтому профиль «100% до R0, линейно до 1% на 4R0» нельзя выразить только rules-парой `[1,1%]` без патча маппинга T.
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitter.cs:312,574,731,753,794,865,1565,1653,1728,1771] — тот же `GetRangeT()` масштабирует `ValueOverRange` (`:312`), интенсивность beam/hit media (`:574,731,753,794,865,1653,1728`), `HitEffectsScaleOverRange` (`:1565`) и `ResourceUsageScaleOverRange` (`:1771`); визуал и ресурс будут следовать за выбранным T.
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitter.cs:1794-1825] — `GetRampUpT()`: при `RampUpTime<=0` = 1; если `!RequireHitForRampUp` — рост от `_emitStartTime`; если hit есть — рост, но при `_hitEndTime` спад до min(up,down) (`:1815-1821`) => спадает при потере контакта. Это не «время воздействия независимо от попадания».
- [minor] [D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitterRules.cs:204-254] — defaults: `ResourceUsageScaleOverRampUp=[0,1]`, `ValueOverRampUp=[0,1]`, `Media/Hit/Resource OverRange=1`, `InvertRangeScaling=false`, `RampUpTime=0`, `RequireHitForRampUp=false`. Любая инверсия rampup для «затухания» должна явно фиксировать побочные поля.
- Рендер/«яркость/толщина/плотность»: длина/форма луча — `BeamEmitter` ставит `Parameters.BeamLength=_length+BeamMediaEffectsLengthOffset` (`:573,730,752,793,864`) и `Intensity = BeamMediaEffectsIntensity * Lerp(MediaEffectsScaleOverRange,GetRangeT) * Lerp(MediaEffectsScaleOverRampUp,GetRampUpT)`; ширина коллизии/геометрии = `Rules.Width/2` (`:394,1089`), визуальная ширина/цвет/шейдер задаются в shot rules Sprite (`ion_beam.rules`: `Size=[100%,3.5]`, `VertexColor`, `_baseColor`, blend/shader; `mining_beam_small.rules`: `Size=[100%,.8]`; `tractor_beam.rules` StretchRange+shader). Плотность/«пульсация» — параметры шейдера/частиц в rules, не отдельное поле урона.

## 2d. Рендер лазерных пуль/обычных пуль
- [major] [D:\Temp\decomp\cosmoteer\Cosmoteer.Bullets.Graphics\BulletSpriteRenderer.cs:41-95; BulletSpriteRules.cs:55-118] — спрайт пули: `VertexColor`/UV/Z/IsLit задаются рендерером; масштаб может уменьшаться от пула попаданий через `ReduceScaleWith/ReduceScaleExponent` (`BulletSpriteRules.cs:55-118`) — это связано с `Hit`/penetration, не с пройденной дистанцией.
- [D:\steam\steamapps\common\Cosmoteer\Data\shots\laser_bolt_small/laser_bolt_small.rules:158-206] — лазерная пуля = `AnimatedSprite` + отдельный `GlowSprite` (Add blend, `VertexColor=[255,0,0]`, `Size=[6,6]`, light shader). Яркость/размер/цвет правятся правилами спрайта/частиц (`particles/*flash/*sparks/*spikes`, Lifetime/Size/ColorOverIntensity в particle rules). Дистанционного/временного fade в компоненте нет.
- Обычные пули (bullet_med/large/deck/railgun/pd_shot) используют те же Sprite/particles механики; следы/дым — `MediaEffects` с Lifetime (см. inventory). Для «затухания по дистанции/времени» у пуль нужен либо sim-side фактор, прокинутый в эффект/скейл, либо правило на основе DamagePool/EffectScale.

## Риски
- [major] [D:\steam\steamapps\common\Cosmoteer\Data\cosmoteer.rules:80-82; D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.Stasis\SimStasisManager.cs:922,1116,1165] — `StasisLiveRange=2500` м (StasisCellSize). Старт 10v10 на 2*1400=2800 м ставит корабли вне live-стазиса → неверные замеры/нестрельба.
- [minor] [src\CosmoteerGlobalWar\BoostPatches.cs:160-171; D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\Weapon.cs:507-514; BeamEmitter.cs:823-835,1779-1805] — буст режет только `Weapon.HasPermissionToFire`; уже включённый beam продолжает `DoEmitBeam()` пока `IsToggleOn` и `_emissionTimeRemaining>0` (permission влияет лишь на reset-delay ветку `:830`). Falloff-патч не должен случайно вернуть урон при выключенных системах.
- [major] [инвариант 7.2 + все точки выше] — MP-десинк: любое изменение damage/EffectScale в Harmony должно выполняться в сим-детерминированном контексте одинаково на сервере/клиентах; rules-overrides глобальны (`mod/mod.rules:9-24`) и тоже должны быть одинаковы у всех.
- [minor] [BeamEmitter.cs:1783, BulletDeathByLifetime.cs:28-33] — in-flight/уже растянутые beam-параметры после смены Range: пули сохраняют старый LifetimeRemaining; beam длина ограничена текущей логикой/StretchRange.
- [quickwin] [docs\Tech_Base.md:113 vs specs/019-stage7/breakdown.md:27] — резерв «<400 для жара/оружия/ИИ этапа 7.6» устарел (перенесено в 7.2) → риск путаницы в документации → фикс: заменить `7.6` на `7.2`. 

Не проверялось: реальный бой в игре/MP, численный замер урона по дистанции, поведение модовых шотов вне Data/shots ванили. `reviewer` субагент ещё не запускался (см. первую строку статуса).