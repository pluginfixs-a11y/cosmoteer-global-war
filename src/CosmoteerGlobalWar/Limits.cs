using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Cosmoteer.Modes;
using Cosmoteer.Nebulas;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using HarmonyLib;

namespace GlobalWar;

/// <summary>
/// Runtime world radius read by patched wall/pathfinder/camera code. Public so patched Cosmoteer IL can ldsfld it.
/// </summary>
public static class GlobalWarWorld
{
    public static float WorldRadius = 2_000_000f;
}

internal static class Limits
{
    public const float VanillaWall = 100000f;
    public const float NonGlobalWarRadius = 2_000_000f;

    public static float WorldRadius => GlobalWarWorld.WorldRadius;
    public static bool ForceUnlimitedLinearVelocity { get; private set; } = true;

    /// <summary>
    /// Value applied at process startup. ShipPhysics reads the flag only in its constructor, so an
    /// already created ship keeps the old cap until restart; the settings dialog reports RequiresRestart
    /// for ForceUnlimitedLinearVelocity by comparing against this startup value (H6-8).
    /// </summary>
    public static bool StartupForceUnlimitedLinearVelocity { get; private set; } = true;
    private static bool _startupCaptured;

    public static int ReplacedWallConstants { get; private set; }
    private static bool _velocityLogged;
    private static readonly FieldInfo WorldRadiusField = AccessTools.Field(typeof(GlobalWarWorld), nameof(GlobalWarWorld.WorldRadius))
        ?? throw new MissingFieldException(typeof(GlobalWarWorld).FullName, nameof(GlobalWarWorld.WorldRadius));

    public static void Configure(GlobalWarConfig config)
    {
        ForceUnlimitedLinearVelocity = config.Limits.ForceUnlimitedLinearVelocity;
        if (!_startupCaptured)
        {
            _startupCaptured = true;
            StartupForceUnlimitedLinearVelocity = ForceUnlimitedLinearVelocity;
        }
        ModEntry.Log("LIMIT config forceUnlimitedLinearVelocity=" + ForceUnlimitedLinearVelocity + " startup=" + StartupForceUnlimitedLinearVelocity + " defaultWorldRadius=" + WorldRadius);
    }

    public static void SetWorldRadius(float radius, string reason)
    {
        var errors = GlobalWarStateRules.ValidateRadius(radius);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid runtime world radius for " + reason + ": " + string.Join("; ", errors));
        }
        GlobalWarWorld.WorldRadius = radius;
        ModEntry.Log("LIMIT runtime worldRadius=" + radius + " reason=" + reason);
    }

    private static void GameModeOnGameStartingPostfix(GameModeManager __instance)
    {
        if (__instance is GlobalWarGameModeManager)
        {
            return;
        }
        if (GlobalWarWorld.WorldRadius != NonGlobalWarRadius)
        {
            GlobalWarWorld.WorldRadius = NonGlobalWarRadius;
            ModEntry.Log("LIMIT runtime worldRadius=" + NonGlobalWarRadius + " reason=non-globalwar mode " + __instance.GetType().Name);
        }
        WorldPatches.ApplyRuntimeRules(globalWarActive: false);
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
            harmony.Patch(clampCamera, prefix: new HarmonyMethod(typeof(Limits), nameof(ClampCameraPrefix)) { priority = 700 });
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
            harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(Limits), nameof(ShipPhysicsCtorPostfix)) { priority = 700 });
            report.Ok("speed.ShipPhysics.ctor");
        }
        catch (Exception ex)
        {
            report.Fail("speed.ShipPhysics.ctor", ex);
        }

        try
        {
            MethodInfo? onStarting = AccessTools.Method(typeof(GameModeManager), nameof(GameModeManager.OnGameStarting), new[] { typeof(bool) });
            if (onStarting == null)
            {
                throw new MissingMethodException("GameModeManager.OnGameStarting not found");
            }
            harmony.Patch(onStarting, postfix: new HarmonyMethod(typeof(Limits), nameof(GameModeOnGameStartingPostfix)) { priority = 700 });
            report.Ok("wall.GameModeManager.OnGameStarting (postfix)");
        }
        catch (Exception ex)
        {
            report.Fail("wall.GameModeManager.OnGameStarting", ex);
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
            var transpiler = new HarmonyMethod(typeof(Limits), transpilerName) { priority = 700 };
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
                instruction.opcode = OpCodes.Ldsfld;
                instruction.operand = WorldRadiusField;
                replaced++;
            }
            yield return instruction;
        }
        ReplacedWallConstants += replaced;
        if (replaced != expected)
        {
            throw new InvalidOperationException("Unexpected native world boundary count in " + original.DeclaringType?.FullName + "." + original.Name + ": expected " + expected + ", replaced " + replaced + " (game version mismatch?)");
        }
        ModEntry.Log("LIMIT patched " + original.DeclaringType?.Name + "." + original.Name + " replacements=" + replaced + " -> ldsfld GlobalWarWorld.WorldRadius (current " + WorldRadius + ")");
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
