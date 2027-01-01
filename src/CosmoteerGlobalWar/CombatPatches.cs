using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cosmoteer;
using Cosmoteer.Bullets;
using Cosmoteer.Bullets.Graphics;
using Cosmoteer.Bullets.Hits;
using Cosmoteer.Crew;
using Cosmoteer.Data;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Buffs;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Colliders;
using Cosmoteer.Ships.Parts.Defenses;
using Cosmoteer.Ships.Parts.Sensors;
using Cosmoteer.Ships.Parts.Weapons;
using Cosmoteer.Simulation;
using Cosmoteer.Simulation.Doodads;
using Cosmoteer.Simulation.HitEffects;
using Cosmoteer.Simulation.MediaEffects;
using GlobalWar.Core.Combat;
using Halfling;
using Halfling.Geometry;
using Halfling.Graphics;
using Halfling.Physics2D.Dynamics;
using Halfling.Pooling;
using Halfling.Random;
using Halfling.Scene2D;
using Halfling.Timing;
using HarmonyLib;

namespace GlobalWar;

/// <summary>
/// Stage 7.2 combat patches: sun heat (Global War sim only), weapon range x4 falloff and bullet visuals.
/// Priorities: sun 340, weapons 330, visuals 320 (below the 500 reserve in docs/Tech_Base.md).
/// </summary>
internal static class CombatPatches
{
    private const int PrioritySun = 340;
    private const int PriorityWeapon = 330;
    private const int PriorityVisual = 320;

    public static void Patch(Harmony harmony, PatchReport report)
    {
        // Sun heat: only inside a Global War sim (GlobalWarSimModeManager).
        PatchOne(harmony, report, "combat.sun.ProximityFixedUpdate", AccessTools.DeclaredMethod(typeof(PlanetDoodad.ProximityEffects), "FixedUpdate"), nameof(SunFixedUpdatePrefix), null, PrioritySun);
        PatchOne(harmony, report, "combat.sun.ProximityDraw", AccessTools.DeclaredMethod(typeof(PlanetDoodad.ProximityEffects), "Draw"), nameof(SunDrawPrefix), null, PrioritySun);
        PatchOne(harmony, report, "combat.sun.ProximityMinimap", FindDrawOnMinimap(), nameof(SunMinimapPrefix), null, PrioritySun);
        PatchOne(harmony, report, "combat.sun.ProximityRenderCircle", AccessTools.DeclaredMethod(typeof(PlanetDoodad.ProximityEffects), "GetRenderCircle"), null, nameof(SunRenderCirclePostfix), PrioritySun);

        // Weapons: distance/time decay is global (rules are global too, like MaxBorders).
        PatchOne(harmony, report, "combat.weapon.BulletOrigin", AccessTools.Constructor(typeof(Bullet), new[] { typeof(BulletRules), typeof(BulletParams), typeof(IReadOnlyDictionary<BuffType, float>), typeof(bool) }), null, nameof(BulletCtorPostfix), PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.MultiHitEffectScale", AccessTools.DeclaredMethod(typeof(MultiHitEffectRules), "DoEffect", new[] { typeof(HitEffectParams) }), nameof(MultiHitPrefix), nameof(MultiHitPostfix), PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.HitShieldPooled", AccessTools.DeclaredMethod(typeof(DamageEffectRules), "HitShield", new[] { typeof(ArcShield), typeof(HitEffectParams) }), nameof(HitShieldPooledPrefix), null, PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.MediaIntensity", AccessTools.PropertyGetter(typeof(MediaEffectParams), "Intensity"), null, nameof(MediaIntensityPostfix), PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.ClampRangeToWeaponCoverage", AccessTools.DeclaredMethod(typeof(Weapon), "ClampRangeToWeaponCoverage", new[] { typeof(float), typeof(WeaponCoverageMode) }), null, nameof(ClampCoveragePostfix), PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.BeamGetRangeT", AccessTools.DeclaredMethod(typeof(BeamEmitter), "GetRangeT"), null, nameof(BeamRangeTPostfix), PriorityWeapon);
        PatchOne(harmony, report, "combat.weapon.SensorSightRadius", AccessTools.PropertyGetter(typeof(SensorManager), nameof(SensorManager.SightRadius)), null, nameof(SensorSightRadiusPostfix), PriorityWeapon);

        // Bullet sprites/glow shrink and dim with distance.
        PatchOne(harmony, report, "combat.weapon.BulletSpriteDraw", AccessTools.DeclaredMethod(typeof(BulletSpriteRenderer), "Draw"), nameof(BulletSpriteDrawPrefix), nameof(BulletSpriteDrawPostfix), PriorityVisual);
    }

    private static MethodInfo? FindDrawOnMinimap()
    {
        return typeof(PlanetDoodad.ProximityEffects)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "DrawOnMinimap" || m.Name.EndsWith(".DrawOnMinimap", StringComparison.Ordinal));
    }

    private static void PatchOne(Harmony harmony, PatchReport report, string name, MethodBase? target, string? prefix, string? postfix, int priority)
    {
        try
        {
            if (target == null)
            {
                throw new MissingMethodException("Patch target not found: " + name);
            }
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(CombatPatches), prefix) { priority = priority },
                postfix: postfix == null ? null : new HarmonyMethod(typeof(CombatPatches), postfix) { priority = priority });
            report.Ok(name);
        }
        catch (Exception ex)
        {
            report.Fail(name, ex);
        }
    }

    // ---------------------------------------------------------------- Sun heat

    private static bool SunFixedUpdatePrefix(PlanetDoodad.ProximityEffects __instance, FixedUpdater fixedUpdater, SceneRoot root)
    {
        bool isGw = false;
        try
        {
            PlanetDoodad? doodad = __instance._doodad;
            if (doodad == null || !(doodad.Sim.Mode is GlobalWarSimModeManager))
            {
                return true;
            }
            isGw = true;
            ApplyGwSunHeat(__instance, fixedUpdater);
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat sun update error: " + ex.GetType().Name + ": " + ex.Message);
            // Fail closed in Global War: do not fall back to the vanilla 1875 m heat/instant-kill
            // logic; outside GW (including a failure before the mode check) keep vanilla behaviour.
            return !isGw;
        }
    }

    private static void ApplyGwSunHeat(PlanetDoodad.ProximityEffects effects, FixedUpdater fixedUpdater)
    {
        PlanetDoodad doodad = effects._doodad;
        PlanetDoodadRules.ProximityEffectsRules rules = effects._rules;
        SimRoot sim = doodad.Sim;
        Vector2 origin = doodad._originLoc;
        float originScale = doodad._originScale;

        // Vanilla instant kill (750 m for our sun), untouched.
        if (rules.InstantKillRadiusFactor.HasValue)
        {
            float killRadius = rules.InstantKillRadiusFactor.GetValueOrDefault() * originScale / 2f;
            Circle killCircle = new Circle(in origin, killRadius);
            using TempList<Ship> ships = TempList<Ship>.Alloc();
            sim.Ships.DetFindIntersectingWith(killCircle, ships);
            foreach (Ship ship in ships)
            {
                // iceman-02 major: same guards/try-catch as the raycast loop - one bad/disposed ship in
                // the instant-kill circle must not fail-close GW sun heat for every other ship.
                if (ship == null) continue;
                try
                {
                    if (ship.IsDisposed || !ship.ExistsInSim(sim) || ship.Rules == null) continue;
                    float damageFactor = sim.Mode.GetDamageFactor(-3, ship.Metadata.PlayerIndex);
                    if (damageFactor <= 0f)
                    {
                        continue;
                    }
                    using TempList<Part> parts = TempList<Part>.Alloc();
                    ship.Parts.DetFindIntersectsWithWorldShape(killCircle, parts);
                    foreach (Part part in parts)
                    {
                        if (!ship.IsInvulnerable)
                        {
                            part.OnHit(part.Health);
                        }
                    }
                }
                catch (Exception killEx)
                {
                    ModEntry.LogOnce("7.2 combat sun kill error ship=" + ship.UniqueID + ": " + killEx.GetType().Name + ": " + killEx.Message);
                }
            }
        }

        if (!(rules.RaycastsPerDiameterPerSecond > 0f))
        {
            return;
        }
        if (!rules.EffectsRadiusFactor.HasValue)
        {
            return;
        }

        float vanillaRadius = rules.EffectsRadiusFactor.GetValueOrDefault() * originScale / 2f;
        Circle crewCircle = new Circle(in origin, vanillaRadius);
        Circle heatCircle = new Circle(in origin, CombatRules.SunHeatMaxRangeMeters);
        using TempList<Ship> shipList = TempList<Ship>.Alloc();
        sim.Ships.DetFindIntersectingWith(heatCircle.Inflate(rules.EffectsRadiusFactorShipQueryBuffer), shipList);
        foreach (Ship ship in shipList)
        {
            // Bugfix (iceman-06 major): a ship destroyed/disposed by the 750 m kill loop above (or
            // otherwise gone this tick) must not reach raycast/transform calls; a per-ship guarded
            // body also keeps one bad ship from fail-closing GW sun heat for every other ship.
            if (ship == null) continue;
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(sim) || ship.Rules == null) continue;
                HashSet<ID<ShipRules>>? ignoreShipTypes = rules.IgnoreShipTypes;
                if (ignoreShipTypes != null && ignoreShipTypes.Contains(ship.Rules.ID))
                {
                    continue;
                }
                // 7.3 giant ore asteroids inherit IsAsteroid but have their own ID not listed in the sun's
                // vanilla IgnoreShipTypes: never spend heat raycasts on any asteroid.
                if (ship.Rules.IsAsteroid)
                {
                    continue;
                }
                PlanetDoodad.ProximityEffects.CustomEffectInfo? fx = null;
                if (rules.MediaEffects != null)
                {
                    effects._shipEffects.TryGetValue(ship, out fx);
                    if (fx == null || fx.Node.Parent != ship)
                    {
                        fx = new PlanetDoodad.ProximityEffects.CustomEffectInfo(ship, MultiMediaEffectNode.Alloc(rules.MediaEffects, ship, Vector2.Zero, Direction.Zero));
                        effects._shipEffects.AddOrUpdate(ship, fx);
                        fx.Node.PlayContinuous();
                    }
                    fx.Node.Parameters.Intensity = 0f;
                    fx.Points.Clear();
                }
                // 036 (iceman-p5 minor): manual max instead of LINQ Max + delegate in the sim tick loop
                // (same null-ignoring semantics as Max on float? values).
                float? maxShieldRadius = null;
                foreach (ArcShield shield in ArcShield.GetAllOnShip(ship))
                {
                    float? radius = shield?.WorldRadius;
                    if (radius == null) continue;
                    if (maxShieldRadius == null || radius.Value > maxShieldRadius.Value) maxShieldRadius = radius;
                }
                float shipRadius = ship.WorldBoundingRadius + maxShieldRadius.GetValueOrDefault();
                // Bugfix (iceman-06 major): non-finite geometry must not reach Arc/vector math.
                if (!float.IsFinite(shipRadius) || shipRadius <= 0f) continue;
                float diameter = shipRadius * 2f;
                float raycastF = diameter * rules.RaycastsPerDiameterPerSecond * (float)fixedUpdater.Interval;
                if (!float.IsFinite(raycastF) || raycastF <= 0f) continue;
                int raycasts = (int)Mathx.Ceiling(raycastF);
                for (int i = 0; i < raycasts; i++)
                {
                    Vector2 shipCenter = ship.DetWorldCenter;
                    if (!float.IsFinite(shipCenter.X) || !float.IsFinite(shipCenter.Y)) break;
                    Circle shipCircle = new Circle(in shipCenter, shipRadius);
                    Arc arc = Arc.FromCircleTangents(in origin, in shipCircle) ?? Arc.ThreeSixty;
                    // Deterministic per (fixed tick, ship, ray): never touches the shared Sim.Rand stream.
                    float rayAngle = SunHeatRays.AngleRadians(
                        fixedUpdater.FixedUpdateCount,
                        (uint)ship.UniqueID.GetHashCode(),
                        i,
                        arc.NearEdge.ToRadians(),
                        (float)arc.Width);
                    if (!float.IsFinite(rayAngle)) break;
                    Direction direction = new Direction(rayAngle);
                    float distToCenter = origin.DistanceTo(in shipCenter);
                    if (!float.IsFinite(distToCenter)) break;
                    Vector2 rayEnd = origin + Vector2.FromAngle(direction) * Mathx.Min(distToCenter + shipRadius, heatCircle.Radius);
                    Vector2 rayStart = rayEnd.TranslateToward(in origin, diameter);
                    if (!float.IsFinite(rayEnd.X) || !float.IsFinite(rayEnd.Y) || !float.IsFinite(rayStart.X) || !float.IsFinite(rayStart.Y)) break;
                    Vector2 localStart = ship.DetTransformPointFromWorld(rayStart);
                    Vector2 localEnd = ship.DetTransformPointFromWorld(rayEnd);
                    if (!float.IsFinite(localStart.X) || !float.IsFinite(localStart.Y) || !float.IsFinite(localEnd.X) || !float.IsFinite(localEnd.Y)) break;
                    DoSunRaycast(effects, ship, localStart, ref localEnd, Category.Cat2 | Category.Cat9, fx);
                    DoSunRaycast(effects, ship, localStart, ref localEnd, Category.Cat3, fx);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("7.2 combat sun ship error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // 7.2 bugfix: ships that left the 30 km zone were never reset because they are no longer in
        // shipList; their last non-zero Intensity kept emitting particles forever. Zero Intensity and
        // clear Points for every ship effect outside the zone (no End/PlayContinuous dance: replaying
        // PlayContinuous duplicates _playingEffects and leaks SimParticleSystem; Intensity=0 with
        // MinIntensity=0 emits nothing and re-entry reuses the same node).
        float queryRadius = heatCircle.Radius + rules.EffectsRadiusFactorShipQueryBuffer;
        foreach (KeyValuePair<Ship, PlanetDoodad.ProximityEffects.CustomEffectInfo> pair in effects._shipEffects)
        {
            Ship? effectShip = pair.Key;
            PlanetDoodad.ProximityEffects.CustomEffectInfo? effectInfo = pair.Value;
            if (effectInfo == null)
            {
                continue;
            }
            bool keep = false;
            try
            {
                if (effectShip != null && effectShip.ExistsInSim(sim))
                {
                    float dist = origin.DistanceTo(effectShip.DetWorldCenter);
                    keep = dist <= queryRadius + effectShip.WorldBoundingRadius;
                }
            }
            catch
            {
                keep = false;
            }
            if (!keep)
            {
                effectInfo.Node.Parameters.Intensity = 0f;
                effectInfo.Points.Clear();
            }
        }

        // Vanilla crew kill radius (1875 m), not the 30 km heat radius.
        using TempList<SpaceCrew> crewList = TempList<SpaceCrew>.Alloc();
        sim.Crew.DetFindSpaceCrewIntersectingWith(crewCircle, crewList);
        foreach (SpaceCrew crew in crewList)
        {
            // Bugfix (iceman-06 minor): one bad crew object must not fail-close the whole sun tick.
            try
            {
                if (crew != null && crew.Soul != null) crew.Soul.Kill(DeathCause.Fire);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("7.2 combat sun crew error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static void DoSunRaycast(PlanetDoodad.ProximityEffects effects, Ship ship, Vector2 localStart, ref Vector2 localEnd, Category categories, PlanetDoodad.ProximityEffects.CustomEffectInfo? fx)
    {
        PlanetDoodad doodad = effects._doodad;
        PlanetDoodadRules.ProximityEffectsRules rules = effects._rules;
        Vector2 endForValidation = localEnd;
        _rayShip = ship;
        _rayLocalStart = localStart;
        _rayLocalEnd = endForValidation;
        Fixture? fixture;
        Vector2 hitPoint;
        try
        {
            fixture = ship.Physics.Body.RayCastFirst(localStart, localEnd, out hitPoint, out Vector2 _, categories, 0f, ValidateSunFixtureRaycast);
        }
        finally
        {
            _rayShip = null;
            _rayLocalStart = default;
            _rayLocalEnd = default;
        }
        if (fixture == null)
        {
            return;
        }
        Vector2 worldHitPoint = ship.DetTransformPointToWorld(hitPoint);
        float effectScale = CombatRules.SunHeatScale(doodad._originLoc.DistanceTo(in worldHitPoint));
        localEnd = hitPoint;
        if (fx != null)
        {
            fx.Points.Add(hitPoint);
            fx.Node.Parameters.Intensity += effectScale;
        }
        BaseCollider? hitCollider = null;
        if (rules.HitOperationalEffects != null || rules.HitStructuralEffects != null)
        {
            Part? contactPart = ship.Physics.GetContactPart(fixture, worldHitPoint, out hitCollider);
            if (contactPart != null)
            {
                if (rules.HitOperationalEffects != null && contactPart.Rules.HealthType == HealthType.Operational)
                {
                    using HitEffectParams hitEffectParams = AllocSunHitEffectParams(doodad, in worldHitPoint, effectScale, ship, hitCollider);
                    hitEffectParams.HitPart = contactPart;
                    hitEffectParams.Target = contactPart;
                    rules.HitOperationalEffects.DoEffect(hitEffectParams);
                    return;
                }
                if (rules.HitStructuralEffects != null && contactPart.Rules.HealthType == HealthType.Structural)
                {
                    using HitEffectParams hitEffectParams = AllocSunHitEffectParams(doodad, in worldHitPoint, effectScale, ship, hitCollider);
                    hitEffectParams.HitPart = contactPart;
                    hitEffectParams.Target = contactPart;
                    rules.HitStructuralEffects.DoEffect(hitEffectParams);
                    return;
                }
                return;
            }
        }
        if (rules.HitShieldEffects != null && fixture.UserData is ArcShield arcShield)
        {
            using HitEffectParams hitEffectParams = AllocSunHitEffectParams(doodad, in worldHitPoint, effectScale, ship, hitCollider);
            hitEffectParams.HitPart = arcShield.Part;
            hitEffectParams.HitShield = arcShield;
            hitEffectParams.Target = arcShield.Part;
            rules.HitShieldEffects.DoEffect(hitEffectParams);
        }
    }

    private static HitEffectParams AllocSunHitEffectParams(PlanetDoodad doodad, in Vector2 worldHitPoint, float effectScale, Ship ship, BaseCollider? hitCollider)
    {
        HitEffectParams hitEffectParams = HitEffectParams.Alloc(doodad.Sim, worldHitPoint);
        hitEffectParams.EffectScale = effectScale;
        hitEffectParams.WorldDirection = doodad._originLoc.DirectionTo(in worldHitPoint);
        hitEffectParams.HitShip = ship;
        hitEffectParams.HitCollider = hitCollider;
        hitEffectParams.TargetShip = ship;
        return hitEffectParams;
    }

    [ThreadStatic] private static Ship? _rayShip;
    [ThreadStatic] private static Vector2 _rayLocalStart;
    [ThreadStatic] private static Vector2 _rayLocalEnd;

    // Static method-group delegate (no per-raycast closure); context is per-thread and set around RayCastFirst.
    private static bool ValidateSunFixtureRaycast(Fixture fixture, Vector2 p)
    {
        Ship? ship = _rayShip;
        if (ship == null) return true;
        return ValidateSunFixture(ship, fixture, p, _rayLocalStart, _rayLocalEnd);
    }

    private static bool ValidateSunFixture(Ship ship, Fixture fixture, Vector2 p, Vector2 localStart, Vector2 localEnd)
    {
        if (fixture.UserData is ArcShield arcShield)
        {
            Vector2 bulletLoc = ship.DetTransformPointToWorld(p);
            Vector2 dir = ship.DetTransformVectorToWorld(localEnd - localStart);
            Ship? shieldShip = arcShield.Ship;
            Vector2 shieldVelocity = (shieldShip?.Physics.Body?.GetLinearVelocityFromWorldPoint(bulletLoc)).GetValueOrDefault();
            return arcShield.ValidateShieldHit(bulletLoc, dir + shieldVelocity);
        }
        return true;
    }

    private static bool SunDrawPrefix(PlanetDoodad.ProximityEffects __instance, SceneViewport viewport, SceneCamera camera, SceneRoot root, RotRect viewRect)
    {
        bool isGw = false;
        try
        {
            PlanetDoodad? doodad = __instance._doodad;
            if (doodad == null || !(doodad.Sim.Mode is GlobalWarSimModeManager))
            {
                return true;
            }
            isGw = true;
            PlanetDoodadRules.ProximityEffectsRules rules = __instance._rules;
            if (rules == null || rules.WarningCircle == null || __instance._raycastDamageCircle == null)
            {
                return false;
            }
            if (doodad.Game != null && doodad.Game.Gui.RootWidget.SelfActive)
            {
                float num = CombatRules.SunHeatMaxRangeMeters;
                __instance._raycastDamageCircle.Thickness = rules.WarningCircle.Thickness * Mathx.Pow(camera.Node.WorldUniformScale, rules.WarningCircleThicknessZoomExponent);
                __instance._raycastDamageCircle.InnerRadius = num - __instance._raycastDamageCircle.Thickness;
                Rect uVRect = rules.WarningCircle.UVRect;
                uVRect.Width = Mathx.Ceiling(uVRect.Width * 2f * (float)Math.PI * num / rules.WarningCircle.Thickness);
                __instance._raycastDamageCircle.UVRect = uVRect;
                __instance._raycastDamageCircle.Draw(App.Graphics, doodad._originLoc, Color.White);
            }
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat sun draw error: " + ex.GetType().Name + ": " + ex.Message);
            return !isGw;
        }
    }

    private static bool SunMinimapPrefix(PlanetDoodad.ProximityEffects __instance, float pixelScale, Color colorScale, RotRect minimapWorldBounds)
    {
        bool isGw = false;
        try
        {
            PlanetDoodad? doodad = __instance._doodad;
            if (doodad == null || !(doodad.Sim.Mode is GlobalWarSimModeManager))
            {
                return true;
            }
            isGw = true;
            PlanetDoodadRules.ProximityEffectsRules rules = __instance._rules;
            if (rules == null || rules.WarningMinimapCircle == null || __instance._raycastDamageMinimapCircle == null)
            {
                return false;
            }
            Circle renderCircle = __instance.GetRenderCircle();
            if (minimapWorldBounds.IntersectsWith(ref renderCircle))
            {
                float num = CombatRules.SunHeatMaxRangeMeters;
                __instance._raycastDamageMinimapCircle.Thickness = rules.WarningMinimapCircle.Thickness * pixelScale;
                __instance._raycastDamageMinimapCircle.InnerRadius = num - __instance._raycastDamageMinimapCircle.Thickness;
                Rect uVRect = rules.WarningMinimapCircle.UVRect;
                uVRect.Width = Mathx.Ceiling(uVRect.Width * 2f * (float)Math.PI * num / rules.WarningMinimapCircle.Thickness);
                __instance._raycastDamageMinimapCircle.UVRect = uVRect;
                __instance._raycastDamageMinimapCircle.Draw(App.Graphics, doodad._originLoc, colorScale);
            }
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat sun minimap error: " + ex.GetType().Name + ": " + ex.Message);
            return !isGw;
        }
    }

    private static void SunRenderCirclePostfix(PlanetDoodad.ProximityEffects __instance, ref Circle __result)
    {
        bool isGw = false;
        PlanetDoodad? doodad = __instance?._doodad;
        try
        {
            if (doodad == null || !(doodad.Sim.Mode is GlobalWarSimModeManager))
            {
                return;
            }
            isGw = true;
            if (__instance!._rules == null || !__instance._rules.EffectsRadiusFactor.HasValue)
            {
                return;
            }
            __result = new Circle(in doodad._originLoc, CombatRules.SunHeatMaxRangeMeters);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat sun render circle error: " + ex.GetType().Name + ": " + ex.Message);
            if (isGw && doodad != null)
            {
                __result = new Circle(in doodad._originLoc, CombatRules.SunHeatMaxRangeMeters);
            }
        }
    }

    // ---------------------------------------------------------------- Weapons: bullets

    private static void BulletCtorPostfix(Bullet __instance, bool isNew)
    {
        try
        {
            // Only whitelisted combat bullets need a falloff origin snapshot; missiles/mines/utility
            // bullets skip the ConditionalWeakTable entirely.
            if (!CombatRuntime.IsFalloffBullet(__instance.Rules))
            {
                return;
            }
            // Save-loaded bullets (isNew=false) get their buffs after this constructor, so their
            // range is not snapshotted; BulletFalloff falls back to the live Range.GetValue.
            CombatRuntime.RememberBulletOrigin(__instance, __instance.Location, isNew);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat bullet origin error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static bool MultiHitPrefix(HitEffectParams effectParams, ref float __state)
    {
        __state = float.NaN;
        try
        {
            Bullet? bullet = effectParams.SourceBullet;
            if (bullet == null)
            {
                return true;
            }
            float falloff = CombatRuntime.BulletFalloff(bullet);
            if (falloff >= 1f)
            {
                return true;
            }
            __state = effectParams.EffectScale;
            effectParams.EffectScale = __state * falloff;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat multi hit scale error: " + ex.GetType().Name + ": " + ex.Message);
        }
        return true;
    }

    private static void MultiHitPostfix(HitEffectParams effectParams, float __state)
    {
        if (!float.IsNaN(__state))
        {
            effectParams.EffectScale = __state;
        }
    }

    private static bool HitShieldPooledPrefix(DamageEffectRules __instance, ArcShield? hitShield, HitEffectParams effectParams)
    {
        try
        {
            ArcShield? shield = hitShield;
            if (shield == null || !__instance.DamagePool.HasValue)
            {
                return true;
            }
            Bullet? bullet = effectParams.SourceBullet;
            if (bullet == null)
            {
                return true;
            }
            float falloff = CombatRuntime.BulletFalloff(bullet);
            if (falloff >= 1f)
            {
                return true;
            }
            float damageFactor = effectParams.Sim.Mode.GetDamageFactor(effectParams.SourceShip, shield.Ship);
            if (__instance.DoPooledDamageFirst)
            {
                ApplyShieldPooledDamage(__instance, shield, effectParams, bullet, falloff);
                ApplyShieldBaseDamage(__instance, shield, effectParams, damageFactor);
            }
            else
            {
                ApplyShieldBaseDamage(__instance, shield, effectParams, damageFactor);
                ApplyShieldPooledDamage(__instance, shield, effectParams, bullet, falloff);
            }
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat shield pool error: " + ex.GetType().Name + ": " + ex.Message);
            return true;
        }
    }

    private static void ApplyShieldBaseDamage(DamageEffectRules rules, ArcShield shield, HitEffectParams effectParams, float damageFactor)
    {
        if (shield.IsOperational)
        {
            shield.OnHit(effectParams.WorldPoint, (int)((float)rules.Damage.GetValue(effectParams) * damageFactor), rules.DamageType);
        }
    }

    private static void ApplyShieldPooledDamage(DamageEffectRules rules, ArcShield shield, HitEffectParams effectParams, Bullet bullet, float falloff)
    {
        if (shield.EffectiveHealth <= 0)
        {
            return;
        }
        ID<BulletComponentRules> poolId = rules.DamagePool!.Value;
        if (!bullet.ComponentsByID.TryGetValue(poolId, out IBulletComponent? component) || !(component is BulletDamagePool pool) || pool.DamageRemaining <= 0)
        {
            return;
        }
        int raw = Math.Min(shield.EffectiveHealth, pool.DamageRemaining);
        int scaled = (int)((float)raw * falloff);
        if (scaled <= 0)
        {
            return;
        }
        shield.OnHit(effectParams.WorldPoint, scaled, rules.DamageType);
        // Consume the unscaled pool equivalent, mirroring HitPart._DoPooledDamage.
        int consumed = (int)Math.Ceiling((float)scaled / falloff);
        if (consumed < 1)
        {
            consumed = 1;
        }
        if (consumed > raw)
        {
            consumed = raw;
        }
        pool.DamageRemaining -= consumed;
    }

    private static void MediaIntensityPostfix(MediaEffectParams __instance, ref float __result)
    {
        try
        {
            Bullet? bullet = __instance.SourceBullet;
            if (bullet == null)
            {
                return;
            }
            float falloff = CombatRuntime.BulletFalloff(bullet);
            if (falloff < 1f)
            {
                __result *= falloff;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat media intensity error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void ClampCoveragePostfix(Weapon __instance, float rawRange, WeaponCoverageMode coverageMode, ref float __result)
    {
        try
        {
            float? coverageRange = __instance.GetWeaponCoverage(coverageMode)?.Range;
            if (!coverageRange.HasValue)
            {
                return;
            }
            __result = Mathx.Min(rawRange, coverageRange.Value * CombatRules.WeaponRangeMultiplier);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat coverage clamp error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- Weapons: beams

    private static void BeamRangeTPostfix(BeamEmitter __instance, ref float __result)
    {
        try
        {
            BeamEmitterRules? rules = __instance.Rules;
            if (rules == null)
            {
                return;
            }
            // Marker: only combat beams overridden in mod.rules carry [1, 1%] distance falloff.
            if (rules.HitEffectsScaleOverRange.Max > 0.0101f || rules.MediaEffectsScaleOverRange.Max > 0.0101f)
            {
                return;
            }
            float raw = __result;
            if (rules.InvertRangeScaling)
            {
                raw = 1f - raw;
            }
            __result = CombatRules.BeamRangeT(raw);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat beam rangeT error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // Sensors: sight radius scales x4 together with the globally x4 weapon range/falloff rules, so
    // turrets, fixed weapons, ShipAI and AttackCommand can acquire targets at the new ranges in every
    // mode (not only Global War; rules cannot be gated per mode). Side effects documented in
    // docs/Tech_Combat.md: fog-of-war/sight circles, minimap radius and CommsRadius also scale x4.
    private static void SensorSightRadiusPostfix(SensorManager __instance, ref float __result)
    {
        try
        {
            if (__instance != null)
            {
                __result *= CombatRules.WeaponRangeMultiplier;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat sight radius error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- Visuals: bullet quads

    private struct QuadBackup
    {
        public bool Active;
        public Color C1, C2, C3, C4;
        public Vector3 L1, L2, L3, L4;
    }

    private static bool BulletSpriteDrawPrefix(BulletSpriteRenderer __instance, out QuadBackup __state)
    {
        __state = default;
        try
        {
            Bullet? bullet = __instance._bullet;
            if (bullet == null)
            {
                return true;
            }
            float falloff = CombatRuntime.BulletFalloff(bullet);
            if (falloff >= 1f)
            {
                return true;
            }
            ref BulletQuad quad = ref __instance._quad;
            __state.Active = true;
            __state.C1 = quad.V1.Color;
            __state.C2 = quad.V2.Color;
            __state.C3 = quad.V3.Color;
            __state.C4 = quad.V4.Color;
            __state.L1 = quad.V1.Location;
            __state.L2 = quad.V2.Location;
            __state.L3 = quad.V3.Location;
            __state.L4 = quad.V4.Location;
            float sizeScale = 0.5f + 0.5f * falloff;
            ScaleBulletVertex(ref quad.V1, sizeScale, falloff);
            ScaleBulletVertex(ref quad.V2, sizeScale, falloff);
            ScaleBulletVertex(ref quad.V3, sizeScale, falloff);
            ScaleBulletVertex(ref quad.V4, sizeScale, falloff);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat bullet draw error: " + ex.GetType().Name + ": " + ex.Message);
        }
        return true;
    }

    private static void BulletSpriteDrawPostfix(BulletSpriteRenderer __instance, ref QuadBackup __state)
    {
        if (!__state.Active)
        {
            return;
        }
        try
        {
            ref BulletQuad quad = ref __instance._quad;
            quad.V1.Color = __state.C1;
            quad.V2.Color = __state.C2;
            quad.V3.Color = __state.C3;
            quad.V4.Color = __state.C4;
            quad.V1.Location = __state.L1;
            quad.V2.Location = __state.L2;
            quad.V3.Location = __state.L3;
            quad.V4.Location = __state.L4;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("7.2 combat bullet draw restore error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void ScaleBulletVertex(ref BulletVert vertex, float sizeScale, float colorScale)
    {
        float centerX = vertex.Center.X;
        float centerY = vertex.Center.Y;
        Vector3 loc = vertex.Location;
        vertex.Location = new Vector3(centerX + (loc.X - centerX) * sizeScale, centerY + (loc.Y - centerY) * sizeScale, loc.Z);
        Color c = vertex.Color;
        c.R *= colorScale;
        c.G *= colorScale;
        c.B *= colorScale;
        c.A *= colorScale;
        vertex.Color = c;
    }
}
