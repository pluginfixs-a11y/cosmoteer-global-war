using System;
using System.Reflection;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Modes;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Defenses;
using Cosmoteer.Ships.Parts.Thrusters;
using Cosmoteer.Ships.Parts.Weapons;
using Cosmoteer.Simulation;
using HarmonyLib;

namespace GlobalWar;

internal static class BoostPatches
{
    private static int _tickErrors;
    private static int _tickErrorsLogged;
    private static int _tickErrorsSuppressed;

    public static void Patch(Harmony harmony, PatchReport report)
    {
        // H6-4: explicit Harmony priorities (larger = earlier in 0Harmony 2).
        // Save 750 -> Limits 700 -> Boost tick/GUI/Map 600 -> MP input (boost 590, strategy 580)
        // -> Boost systems 500. See docs/Tech_Base.md "Порядок патчей".
        PatchOne(harmony, report, "boost.SimRoot.FixedUpdate", AccessTools.DeclaredMethod(typeof(SimRoot), "FixedUpdate", Type.EmptyTypes), null, nameof(SimTickPostfix), 600);
        PatchOne(harmony, report, "boost.Thruster.Force", AccessTools.PropertyGetter(typeof(Thruster), "Force"), null, nameof(ThrusterForcePostfix), 500);
        PatchOne(harmony, report, "boost.Thruster.MinActivation", AccessTools.PropertyGetter(typeof(Thruster), "MinActivation"), null, nameof(ThrusterMinActivationPostfix), 500);
        PatchOne(harmony, report, "boost.Thruster.MaxActivation", AccessTools.PropertyGetter(typeof(Thruster), "MaxActivation"), null, nameof(ThrusterMaxActivationPostfix), 500);
        PatchOne(harmony, report, "boost.Thruster.ApplyForce", AccessTools.DeclaredMethod(typeof(Thruster), "ApplyForce", new[] { typeof(Halfling.Geometry.Vector2).MakeByRefType() }), nameof(ThrusterApplyForcePrefix), null, 500);
        PatchOne(harmony, report, "boost.Weapon.HasPermissionToFire", AccessTools.DeclaredMethod(typeof(Weapon), "HasPermissionToFire"), null, nameof(WeaponPermissionPostfix), 500);
        PatchOne(harmony, report, "boost.ArcShield.ValidateShieldHit", AccessTools.DeclaredMethod(typeof(ArcShield), "ValidateShieldHit"), nameof(ShieldValidatePrefix), null, 500);
        PatchOne(harmony, report, "boost.Part.OnHealthChanged", AccessTools.DeclaredMethod(typeof(Part), "OnHealthChanged"), nameof(PartHealthChangedPrefix), null, 500);
        PatchOne(harmony, report, "boost.GameModeManager.AllowMPInput", AccessTools.DeclaredMethod(typeof(GameModeManager), "AllowMPInput"), null, nameof(AllowInputPostfix), 590);
        PatchOne(harmony, report, "strategy.GameModeManager.AllowMPInput", AccessTools.DeclaredMethod(typeof(GameModeManager), "AllowMPInput"), null, nameof(StrategyAllowInputPostfix), 580);
        PatchOne(harmony, report, "strategy.GameSaveHandler.TrySaveAsAsync", AccessTools.DeclaredMethod(typeof(Cosmoteer.Game.GameSaveHandler), "TrySaveAsAsync"), nameof(SavePreparePrefix), null, 750);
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
                prefix: prefix == null ? null : new HarmonyMethod(typeof(BoostPatches), prefix) { priority = priority },
                postfix: postfix == null ? null : new HarmonyMethod(typeof(BoostPatches), postfix) { priority = priority });
            report.Ok(name);
        }
        catch (Exception ex)
        {
            report.Fail(name, ex);
        }
    }

    private static void SimTickPostfix(SimRoot __instance)
    {
        try
        {
            BoostManager.Tick(__instance);
        }
        catch (Exception ex)
        {
            _tickErrors++;
            if (_tickErrors <= 5)
            {
                _tickErrorsLogged++;
                ModEntry.Log("BOOST tick error #" + _tickErrors + ": " + ex);
            }
            else if (_tickErrors % 100 == 0)
            {
                _tickErrorsLogged++;
                ModEntry.Log("BOOST tick errors total=" + _tickErrors + " suppressed=" + _tickErrorsSuppressed + ": " + ex);
            }
            else
            {
                _tickErrorsSuppressed++;
            }
        }
    }

    private static void ThrusterForcePostfix(Thruster __instance, ref float __result)
    {
        Ship? ship = __instance.Ship;
        Part? part = __instance.Part;
        if (ship == null || part == null)
        {
            return;
        }
        // Never return Force = 0 for a thruster: ThrusterManager divides by the squared thruster
        // SRF, and a zero force produces a zero vector -> 0/0 NaN -> crash in UncomittedActivationLevel.
        // An inactive super engine is instead disabled by clamping its activation range to zero.
        bool isSuper = BoostManager.IsSuperEngine(part);
        if (!BoostManager.TryGetState(ship, out ShipBoostState state))
        {
            return;
        }
        if (isSuper && !state.Timers.SuperEnginesActive)
        {
            return;
        }
        SimRoot? sim = ship.Sim;
        double now = sim != null ? (double)sim.LogicalTime : 0.0;
        double tf = state.Timers.ThrustFactor(now);
        if (Math.Abs(tf - 1.0) > 1e-9)
        {
            __result *= (float)tf;
        }
    }

    private static bool IsSuperEngineInactive(Thruster thruster)
    {
        Ship? ship = thruster.Ship;
        Part? part = thruster.Part;
        if (ship == null || part == null || !BoostManager.IsSuperEngine(part))
        {
            return false;
        }
        return !BoostManager.TryGetState(ship, out ShipBoostState state) || !state.Timers.SuperEnginesActive;
    }

    private static void ThrusterMinActivationPostfix(Thruster __instance, ref float __result)
    {
        if (IsSuperEngineInactive(__instance))
        {
            __result = 0f;
        }
    }

    private static void ThrusterMaxActivationPostfix(Thruster __instance, ref float __result)
    {
        if (IsSuperEngineInactive(__instance))
        {
            __result = 0f;
        }
    }

    private static bool ThrusterApplyForcePrefix(Thruster __instance, ref Halfling.Geometry.Vector2 wrfAtThruster)
    {
        wrfAtThruster = default;
        try
        {
            Ship? ship = __instance.Ship;
            if (ship == null)
            {
                return true;
            }
            if (!BoostManager.TryGetState(ship, out ShipBoostState state))
            {
                return true;
            }
            if (state.Timers.Phase == BoostPhase.Recovery)
            {
                // Recovery active brake owns the velocity curve; thruster impulses inside the
                // physics step would shift the stopping distance and re-accelerate the ship.
                return false;
            }
            return true;
        }
        catch
        {
            return true;
        }
    }

    private static void WeaponPermissionPostfix(Weapon __instance, ref bool __result)
    {
        if (!__result)
        {
            return;
        }
        Ship? ship = __instance.Ship;
        if (ship != null && BoostManager.TryGetState(ship, out ShipBoostState state) && !state.Timers.SystemsEnabled)
        {
            __result = false;
        }
    }

    private static bool ShieldValidatePrefix(ArcShield __instance, ref bool __result)
    {
        Ship? ship = __instance.Ship;
        if (ship != null && BoostManager.TryGetState(ship, out ShipBoostState state) && !state.Timers.SystemsEnabled)
        {
            __result = false;
            return false;
        }
        return true;
    }

    private static void PartHealthChangedPrefix(Part __instance, int oldHealth, int newHealth)
    {
        bool damaged = newHealth < oldHealth;
        BoostManager.OnPartDamaged(__instance, damaged);
        // H4-M2: damage/destruction AND repair invalidate the radar part scan cache for this ship
        // (a repaired radar block must restore RadarBlocks before the 5 s fallback TTL).
        if (newHealth != oldHealth)
        {
            try
            {
                RadarRuntime.InvalidateScan(__instance.Ship);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("RADAR scan invalidate error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static void StrategyAllowInputPostfix(GameModeManager __instance, MPInput mpInput, ref bool __result)
    {
        // Only Global War mode accepts our custom MP inputs; other modes keep vanilla rules.
        if (__instance is GlobalWarGameModeManager && mpInput is MPStrategyInputV1)
        {
            __result = true;
        }
    }

    private static void SavePreparePrefix(Cosmoteer.Game.GameSaveHandler __instance)
    {
        if (__instance._game?.Mode is GlobalWarGameModeManager manager)
        {
            manager.PrepareStrategySaveCache();
        }
    }

    private static void AllowInputPostfix(GameModeManager __instance, MPInput mpInput, ref bool __result)
    {
        if (__instance is GlobalWarGameModeManager && mpInput is MPBoostInput)
        {
            __result = true;
        }
    }
}
