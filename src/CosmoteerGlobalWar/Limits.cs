using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Cosmoteer.Nebulas;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using HarmonyLib;

namespace GlobalWar;

internal static class Limits
{
    public const float VanillaWall = 100000f;

    public static float WorldRadius { get; private set; } = 2_000_000f;
    public static bool ForceUnlimitedLinearVelocity { get; private set; } = true;
    public static int ReplacedWallConstants { get; private set; }
    private static bool _velocityLogged;

    public static void Configure(GlobalWarConfig config)
    {
        WorldRadius = config.Limits.WorldRadiusMeters;
        ForceUnlimitedLinearVelocity = config.Limits.ForceUnlimitedLinearVelocity;
        ModEntry.Log("LIMIT config worldRadius=" + WorldRadius + " (vanilla " + VanillaWall + ", x" + (WorldRadius / VanillaWall).ToString("0.##") + ") forceUnlimitedLinearVelocity=" + ForceUnlimitedLinearVelocity);
    }

    public static void Patch(Harmony harmony, PatchReport report)
    {
        PatchOne(harmony, report, "wall.SimShipsManager.FixedUpdate",
            AccessTools.DeclaredMethod(typeof(SimShipsManager), "FixedUpdate", new[] { typeof(Halfling.Timing.FixedUpdater), typeof(Halfling.Scene2D.SceneRoot) }),
            nameof(WallTranspiler), expected: 2);

        Type? pathfinderState = AccessTools.Inner(typeof(SimNebulasManager), "PathfinderState");
        MethodBase? isPassable = pathfinderState == null ? null : AccessTools.DeclaredMethod(pathfinderState, "IsPassable", new[] { typeof(TriCoord), typeof(float) });
        PatchOne(harmony, report, "wall.PathfinderState.IsPassable", isPassable, nameof(WallTranspiler), expected: 1);

        try
        {
            MethodInfo? clampCamera = typeof(SimRoot)
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SingleOrDefault(m => m.Name.EndsWith("IViewControllerScene.ClampWorldViewLoc", StringComparison.Ordinal));
            if (clampCamera == null)
            {
                throw new MissingMethodException("SimRoot.IViewControllerScene.ClampWorldViewLoc not found");
            }
            harmony.Patch(clampCamera, prefix: new HarmonyMethod(typeof(Limits), nameof(ClampCameraPrefix)));
            report.Ok("wall.SimRoot.ClampWorldViewLoc (prefix)");
        }
        catch (Exception ex)
        {
            report.Fail("wall.SimRoot.ClampWorldViewLoc", ex);
        }

        try
        {
            ConstructorInfo? ctor = AccessTools.Constructor(typeof(ShipPhysics), new[] { typeof(Ship) });
            if (ctor == null)
            {
                throw new MissingMethodException("ShipPhysics(Ship) constructor not found");
            }
            harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(Limits), nameof(ShipPhysicsCtorPostfix)));
            report.Ok("speed.ShipPhysics.ctor");
        }
        catch (Exception ex)
        {
            report.Fail("speed.ShipPhysics.ctor", ex);
        }
    }

    private static void PatchOne(Harmony harmony, PatchReport report, string name, MethodBase? target, string transpilerName, int expected)
    {
        try
        {
            if (target == null)
            {
                throw new MissingMethodException("Patch target not found: " + name);
            }
            var transpiler = new HarmonyMethod(typeof(Limits), transpilerName);
            harmony.Patch(target, transpiler: transpiler);
            report.Ok(name, "expected " + expected + " replacements");
        }
        catch (Exception ex)
        {
            report.Fail(name, ex);
        }
    }

    public static IEnumerable<CodeInstruction> WallTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        int expected = original.DeclaringType == typeof(SimShipsManager) ? 2 : 1;
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldc_R4 && instruction.operand is float f && f == VanillaWall)
            {
                instruction.operand = WorldRadius;
                replaced++;
            }
            yield return instruction;
        }
        ReplacedWallConstants += replaced;
        if (replaced != expected)
        {
            throw new InvalidOperationException("Unexpected native world boundary count in " + original.DeclaringType?.FullName + "." + original.Name + ": expected " + expected + ", replaced " + replaced + " (game version mismatch?)");
        }
        ModEntry.Log("LIMIT patched " + original.DeclaringType?.Name + "." + original.Name + " replacements=" + replaced + " -> " + WorldRadius);
    }

    private static bool ClampCameraPrefix(SimRoot __instance, Halfling.Geometry.Vector2 worldLoc, ref Halfling.Geometry.Vector2 __result)
    {
        __result = new Halfling.Geometry.Circle(in Halfling.Geometry.Vector2.Zero, WorldRadius).ClampPoint(in worldLoc);
        return false;
    }

    private static void ShipPhysicsCtorPostfix(ShipPhysics __instance, Ship ship)
    {
        float rulesValue = ship.Rules.MaxAbsLinearVelocity;
        if (ForceUnlimitedLinearVelocity)
        {
            __instance.PhysicsWrapper.MaxAbsLinearVelocity = float.PositiveInfinity;
        }
        if (!_velocityLogged)
        {
            _velocityLogged = true;
            ModEntry.Log("LIMIT ShipPhysics.MaxAbsLinearVelocity rules=" + rulesValue + " applied=" + __instance.PhysicsWrapper.MaxAbsLinearVelocity + " (Infinity means no native speed clamp in rules)");
        }
    }
}
