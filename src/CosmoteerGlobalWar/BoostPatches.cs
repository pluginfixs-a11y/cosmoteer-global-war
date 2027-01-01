using System;
using System.Reflection;
using System.Threading.Tasks;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Modes;
using Cosmoteer.Modes.Career;
using Cosmoteer.Modes.Creative;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Defenses;
using Cosmoteer.Ships.Parts.Thrusters;
using Cosmoteer.Ships.Parts.Weapons;
using Cosmoteer.Simulation;
using Halfling.Geometry;
using Halfling.Network;
using HarmonyLib;

namespace GlobalWar;

internal static class BoostPatches
{
    private static int _tickErrors;
    private static int _tunnelTickErrors;
    private static int _anchorTickErrors;
    // Reviewer 8.6b: true only while Command.GetDesiredLinearSRA is on the stack; the angular axis
    // (GetDesiredRotationalSRA) also calls CalculateDecelerationDistance and must not be zeroed.
    [ThreadStatic] private static bool _linearSraCall;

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
        // 8.6b: inside an active tunnel the autopilot computes its braking distance with the tunnel
        // drag solver and slows down far before the target (15 km -> ~476-494 m/s cap). Suppress that
        // braking term only while inside a corridor and the MoveCommand target is still far (> 5 km).
        PatchOne(harmony, report, "boost.Command.DecelDistance", AccessTools.DeclaredMethod(typeof(Command), "CalculateDecelerationDistance", new[]
        {
            typeof(float), typeof(float), typeof(float), typeof(float), typeof(float),
            typeof(Halfling.Physics2D.Dynamics.Drag.IScalarDragSolver), typeof(float), typeof(float)
        }), nameof(CommandDecelDistancePrefix), null, 500);
        PatchOne(harmony, report, "boost.Command.LinearSRA", AccessTools.DeclaredMethod(typeof(Command), "GetDesiredLinearSRA"), nameof(CommandLinearSRAPrefix), nameof(CommandLinearSRAPostfix), 500);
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
        // 8.6a spike: tunnel corridor state is computed BEFORE BoostManager.Tick so auto-cancel and
        // flight assist see this tick's corridor (enter/exit boundaries); no new Harmony targets.
        _linearSraCall = false;
        try
        {
            TunnelManager.Tick(__instance);
        }
        catch (Exception ex)
        {
            _tunnelTickErrors++;
            if (_tunnelTickErrors <= 5 || _tunnelTickErrors % 100 == 0)
            {
                ModEntry.Log("TUNNEL tick error #" + _tunnelTickErrors + ": " + ex);
            }
        }
        try
        {
            BoostManager.Tick(__instance);
            // 8.6b: after boost flight assist, keep ships inside an active corridor aligned with its axis.
            TunnelManager.AlignTick(__instance);
        }
        catch (Exception ex)
        {
            _tickErrors++;
            if (_tickErrors <= 5 || _tickErrors % 100 == 0)
            {
                ModEntry.Log("BOOST tick error #" + _tickErrors + ": " + ex);
            }
        }
        finally
        {
            _linearSraCall = false;
        }
        // 8.7: anchor hold and GlobalWar solar gravity run last and in their own error scope.
        try
        {
            AnchorManager.Tick(__instance);
        }
        catch (Exception ex)
        {
            _anchorTickErrors++;
            if (_anchorTickErrors <= 5 || _anchorTickErrors % 100 == 0)
            {
                ModEntry.Log("ANCHOR tick error #" + _anchorTickErrors + ": " + ex);
            }
        }
    }

    private static void CommandLinearSRAPrefix()
    {
        _linearSraCall = true;
    }

    private static void CommandLinearSRAPostfix()
    {
        _linearSraCall = false;
    }

    private static bool CommandDecelDistancePrefix(Command __instance, ref float __result)
    {
        try
        {
            if (!_linearSraCall)
            {
                // Angular call from GetDesiredRotationalSRA: keep vanilla braking distance.
                return true;
            }
            if (!TunnelManager.Enabled || __instance == null || !__instance.HasShip)
            {
                return true;
            }
            Ship ship = __instance.Ship;
            if (ship == null || ship.IsDisposed || !TunnelManager.TryGetTunnelDrag(ship, out _))
            {
                return true;
            }
            if (__instance is not MoveCommand move || !move.Location.HasValue)
            {
                return true;
            }
            var body = ship.Physics?.Body;
            if (body == null)
            {
                return true;
            }
            Vector2 loc = move.Location.Value;
            var pos = body.WorldCenter;
            double dx = (double)loc.X - pos.X;
            double dy = (double)loc.Y - pos.Y;
            if (dx * dx + dy * dy <= 5000.0 * 5000.0)
            {
                return true;
            }
            __result = 0f;
            return false;
        }
        catch
        {
            return true;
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
        if (!BoostManager.TryGetState(ship, out ShipBoostState state))
        {
            return;
        }
        // iceman-01 major: only pay the part-ID compare for ships that actually have boost state.
        bool isSuper = BoostManager.IsSuperEngine(part);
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
        // Super engines are activated only by the boost phases (Charging/Active). Inside a tunnel
        // their thrust potential is folded into the tunnel drag factor in TunnelRules instead of
        // physically activating them: they are power-hungry and would drain the battery in ~1 s with
        // shields on (measured 01.01.2027: 610 -> 322 m/s on the probe).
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
                // 036 (iceman-p5): ApplyForce's parameter is 'out' (Thruster.cs:321), the original
                // always assigns it; only skip the original by returning false here.
                wrfAtThruster = default;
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
        if (damaged)
        {
            // 036 (iceman-p5 quickwin): both callees ignore repair (damaged == false); skip them.
            DamageAttribution.Record(__instance, oldHealth, newHealth);
            BoostManager.OnPartDamaged(__instance, damaged: true);
        }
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

    private static bool SavePreparePrefix(Cosmoteer.Game.GameSaveHandler __instance, ref Task<bool> __result)
    {
        Cosmoteer.Game.GameRoot? game = __instance._game;
        if (game?.Mode is not GlobalWarGameModeManager manager)
        {
            // iceman-01 major: boost works in Career/Creative too, but their saves skipped the
            // GlobalWar boost snapshot pass and persisted zeroed shields during Charging/Active.
            if (game?.Mode is CareerGameModeManager || game?.Mode is CreativeGameModeManager)
            {
                try
                {
                    if (!__instance.IsGameSavingBlocked && !__instance.IsSavingAsync && game.Mode != null && game.Mode.AllowSaveGame)
                    {
                        BoostManager.PrepareAllForSnapshot(game);
                    }
                }
                catch (Exception ex)
                {
                    // Fail closed like the GlobalWar path: never save ships whose boost snapshot failed
                    // (they would persist zeroed shields / lost boost state).
                    ModEntry.Log("BOOST save snapshot fail (save aborted) in prefix: " + ex.GetType().Name + ": " + ex.Message);
                    __result = Task.FromResult(false);
                    return false;
                }
            }
            return true;
        }
        try
        {
            // T31: skip preparation when the original call will reject the save anyway (blocked/saving
            // or mode disallows saving): return true = run the original, which shows its own error dialog.
            if (__instance.IsGameSavingBlocked || __instance.IsSavingAsync || game.Mode == null || !game.Mode.AllowSaveGame)
            {
                return true;
            }
            manager.PrepareStrategySaveCache();
            return true;
        }
        catch (Exception ex)
        {
            // T31: fail closed without crashing QuickSave/AutoSave (async void callers): abort this save.
            ModEntry.Log("STRAT cache fail (save aborted) in prefix: " + ex.GetType().Name + ": " + ex.Message);
            __result = Task.FromResult(false);
            return false;
        }
    }

    private static void AllowInputPostfix(GameModeManager __instance, MPInput mpInput, int sourcePlayerIndex, MessengerID sourcePlayerID, ref bool __result)
    {
        if (mpInput is not MPBoostInput)
        {
            return;
        }
        // T05: G1 boost transport must work in Career/Creative (SP and MP) as well as Global War.
        if (__instance is not CareerGameModeManager && __instance is not CreativeGameModeManager && __instance is not GlobalWarGameModeManager)
        {
            return;
        }
        // T08: sender validation. In single player BaseSPManager passes LocalPlayerID = MessengerID.Zero
        // (IsMultiplayer == false) and Creative uses the sentinel index -4 (GetInitHumanPlayerIndex), so
        // single player accepts the local input as-is and only multiplayer sessions resolve the sender.
        var game = __instance.Game;
        if (game?.NetManager == null || !game.NetManager.IsMultiplayer)
        {
            __result = true;
            return;
        }
        // T05-fix: in Creative every human gets the sentinel index -4 (any ship is commandable by -4);
        // other negative indexes (e.g. -5 = unknown sender from GetHumanPlayerIndex(allowUnknown:true)) fail.
        bool creativeSentinel = sourcePlayerIndex == BoostNetRules.CreativePlayerIndex
            && __instance is CreativeGameModeManager;
        bool hasResolved = game!.TryGetHumanPlayerIndex(sourcePlayerID, out int resolved);
        if (!BoostNetRules.IsInputSourceAllowed(sourcePlayerIndex, isMultiplayer: true, hasResolved, hasResolved ? resolved : -1, creativeSentinel))
        {
            if (sourcePlayerIndex < 0 && !creativeSentinel)
            {
                ModEntry.LogOnce("BOOST net rejected reason=input-player-index playerIndex=" + sourcePlayerIndex);
            }
            else
            {
                ModEntry.LogOnce("BOOST net rejected reason=input-sender playerIndex=" + sourcePlayerIndex + " sender=" + sourcePlayerID);
            }
            return;
        }
        __result = true;
    }
}
