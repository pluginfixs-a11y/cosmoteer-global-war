# 7.2 bughunt — combat patches / runtime / wiring (iceman-03)

Дата: 2026-12-30. База: `D:\work\cosmoteer-global-war` @ `db11c0c`.
Область: `src/CosmoteerGlobalWar/CombatPatches.cs`, `CombatRuntime.cs`, `ModEntry.cs`, `PatchReport.cs`, `docs/Tech_Combat.md`; сверка с ванилью `D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.Doodads\PlanetDoodad.cs`, `Cosmoteer.Simulation.HitEffects\{DamageEffectRules,MultiHitEffectRules}.cs`, `Cosmoteer.Ships.Parts.Weapons\{Weapon,BeamEmitter,BeamEmitterRules}.cs`, `Cosmoteer.Ships.Parts.Sensors\SensorManager.cs`, `Cosmoteer.Bullets.Graphics\BulletSpriteRenderer.cs`, `Cosmoteer\Range.cs` (Halfling). Не повторял закрытое/отложенное из `specs/019-stage7/7.2-combat/{audit,reports/reviewer-01..02}.md` и `specs/019-stage7/reports/INDEX.md` (ClampCoverage на ракеты/мины/утилитарные, Impulse/fire-size без EffectScaleExponent, маркер `[1,1%]`, CrewSourceRoles).

## Находки

1. [major] [src/CosmoteerGlobalWar/CombatPatches.cs:569-585] — `combat.weapon.SensorSightRadius` масштабирует обзор только при `Sim?.Mode is GlobalWarSimModeManager`, тогда как дальность/фоллофф оружия глобальны (mod.rules overrides + патчи без GW-гейта: BulletOrigin/MultiHit/HitShieldPooled/MediaIntensity/ClampCoverage/BeamGetRangeT/BulletSpriteDraw). → Сценарий: мод включён, игрок запускает ванильный Career/Creative/Skirmish (не GlobalWarSimModeManager); правила дают стволам x4 Range/IdealRange, но `SensorManager.SightRadius` остаётся ванильным, поэтому турели/ShipAI/AttackCommand/TeamSightCircles не видят цели на 700-1400 м, хотя оружие по правилам достаёт. → Минимальный фикс: убрать GW-гейт у SensorSightRadiusPostfix (масштабировать всегда) либо симметрично гейтить все weapon-патчи/пояснить режим; выбрать одно правило «глобально/только GW». → Риск фикса: в не-GW режимах ИИ начнёт стрелять дальше (но правила уже дальше) — поведение станет согласованным. → Проверка: код + ваниль `SensorManager.SightRadius` (кэширует world radius + sensor ranges) и `BeamEmitter`/weapon правила; запуск в не-GW с модом не выполнялся (гипотеза сценария подтверждена по коду/конфигу патчей).

2. [quickwin] [src/CosmoteerGlobalWar/CombatPatches.cs:540-561] — маркер боевого луча в `BeamRangeTPostfix` проверяет `HitEffectsScaleOverRange.Max > 0.0101f || MediaEffectsScaleOverRange.Max > 0.0101f` (Range хранит Min=первый, Max=второй; для `[1,1%]` Max=0.01 — сейчас корректно, см. `Halfling/Range.cs`). → Сценарий: переопределение луча в другом формате/порядке или частичный override (только Hit или только Media) тихо выключает remap дальности, луч останется с ванильной кривой при x4 Range из rules. → Минимальный фикс (1-5 строк): явный whitelist ID боевых лучей или проверка на «оба конца близки к {1,0.01}» без зависимости от позиции; логировать skip при подозрительном combat-ID. → Риск фикса: низкий, но нужен список ID. → Проверка: код + `Halfling/Range.cs:Min/Max` и `BeamEmitterRules.cs` (Range<float>).

## Подтверждено без новых находок

- Солнце (`CombatPatches.cs:108-371`): копия `PlanetDoodad.ProximityEffects.FixedUpdate` совпадает по структуре с ванилью (`D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.Doodads\PlanetDoodad.cs:593+`) — instant kill 750 м (DamageFactor -3, invulnerable guard), raycasts Cat2|Cat9 затем Cat3, `ref localEnd` замыкается, `ValidateShieldHit` с относительной скоростью щита, HitOperational/HitStructural/HitShield ветки, crew kill 1875 м в ванильном круге, heat circle 30 км. Draw/Minimap/GetRenderCircle патчат только GW и рисуют 30 км.
- `FindDrawOnMinimap` находит явную реализацию `IMinimapDoodad.DrawOnMinimap` на `ProximityEffects` (reflection имя заканчивается на `.DrawOnMinimap`) — цель корректна.
- `PatchReport`/fail-closed: `PatchOne` ловит target==null и исключение патча, `ModEntry` при `Failures>0` делает `UnpatchAll("globalwar.cosmoteer_mod")` и бросает (`ModEntry.cs:148-175`); rollback есть.
- Bullet origin: ctor-патч на 4-арг `Bullet` + `ConditionalWeakTable<Bullet,OriginBox>` (Remove/Add) — нет утечки сильных ссылок; fallback даёт distance 0 (безопасно).
- `MultiHitEffectScale`/`HitShieldPooled`: falloff применяется один раз (EffectScale умножается в MultiHitPrefix; pooled урон масштабируется вручную, базовый урон идёт через `Damage.GetValue` уже с масштабированным EffectScale; пул расходуется как `ceil(scaled/falloff)`), не-GW/не-whitelist/falloff>=1 идут ванильным путём.
- `BeamRangeTPostfix`: учитывает `InvertRangeScaling` (undo -> BeamRangeT(distance fraction)), маркер по `[1,1%]` отсекает небоевые лучи.
- `BulletSpriteDraw` мутирует только вершины quad и восстанавливает цвет/координаты; backup полный (4 вершины, цвет+location). Патч применяется к `BulletSpriteRenderer.Draw`.

## Не проверено

- Запуск тестов/сборки/игры не выполнялся (аудит read-only; числа сборки/50ч/сцен теста берутся из `audit.md`/`Tech_Combat.md`).
- Невозможность прицеливания в не-GW режиме с включённым модом — вывод по коду (гипотеза, без запуска).
- Поведение Harmony finalizer vs postfix при исключении — контракт Harmony 2, не прогонялся.
- MP 2 ПК, визуал на глаз, щиты/пул в живом бою, 1280x720/EN — не проверялось.

## Самопроверка

- Ручная сверка: повторно прочитаны `CombatPatches.cs:389-660`, `CombatRuntime.cs`, `ModEntry.cs:130-175`, `PatchReport.cs`, ванильные `PlanetDoodad.ProximityEffects` (FixedUpdate/Draw/DrawOnMinimap/GetRenderCircle), `DamageEffectRules.HitShield`, `BeamEmitter.GetRangeT/Rules`, `SensorManager.SightRadius`, `Range.cs`.
- Вложенный reviewer (agent=reviewer, model=opencode-go/iceman-contributor-free, session=ses_d383f3524ffeIcDPKc1XOLiVSI) подтвердил #1 и #4; #2/#3 (restore quad/EffectScale через обычный postfix при исключении) опровергнуты reviewer'ом со ссылкой на контракт Harmony 2 (postfix выполняется и при исключении оригинала) — снято из находок как ложное. 

## Прочитанное

`src/CosmoteerGlobalWar/CombatPatches.cs`, `src/CosmoteerGlobalWar/CombatRuntime.cs`, `src/CosmoteerGlobalWar/ModEntry.cs` (130-180), `src/CosmoteerGlobalWar/PatchReport.cs`, `src/GlobalWar.Core/Combat/CombatRules.cs`, `docs/Tech_Combat.md`, `specs/019-stage7/7.2-combat/{audit.md,reports/reviewer-01.md,reports/reviewer-02.md}`, `D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.Doodads\PlanetDoodad.cs` (150-170,405-560,593-860), `D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.HitEffects\DamageEffectRules.cs` (48-220), `D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.HitEffects\MultiHitEffectRules.cs` (1-40), `D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\Weapon.cs` (ClampRangeToWeaponCoverage), `D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitter.cs` (GetRangeT/usage), `D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Weapons\BeamEmitterRules.cs` (OverRange), `D:\Temp\decomp\cosmoteer\Cosmoteer.Ships.Parts.Sensors\SensorManager.cs` (SightRadius), `D:\Temp\decomp\cosmoteer\Cosmoteer.Bullets.Graphics\BulletSpriteRenderer.cs` (Draw), `D:\Temp\decomp\halfling\Halfling\Range.cs`.
