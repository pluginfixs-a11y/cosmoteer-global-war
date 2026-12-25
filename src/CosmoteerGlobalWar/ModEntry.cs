using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;

namespace GlobalWar;

public static class ModEntry
{
    private static bool _initialized;
    private static readonly HashSet<string> LoggedOnce = new HashSet<string>(StringComparer.Ordinal);

    internal static string ModDir
    {
        get
        {
            string? location = typeof(ModEntry).Assembly.Location;
            return string.IsNullOrEmpty(location) ? AppContext.BaseDirectory : Path.GetDirectoryName(location)!;
        }
    }

    internal static string LogPath => Path.Combine(ModDir, "global-war.log");

    internal static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
        }
        catch
        {
            // Logging must never crash the game.
        }
    }

    internal static void LogOnce(string message)
    {
        if (LoggedOnce.Add(message))
        {
            Log(message);
        }
    }

    public static void AssemblyLoadInitializer()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;
        try
        {
            Log("=== Global War base initializing (pid=" + Environment.ProcessId + ") ===");
            GlobalWarConfig config = GlobalWarConfigIO.LoadOrCreate(Path.Combine(ModDir, "globalwar.json"), Log);
            Log("CONFIG loaded: radius=" + config.Limits.WorldRadiusMeters + " charge=" + config.Boost.ChargeSeconds + "s base=" + config.Boost.BaseMultiplier + " max=" + config.Boost.MaxMultiplier);
            Limits.Configure(config);
            BoostManager.Configure(config);

            var harmony = new Harmony("globalwar.cosmoteer_mod");
            var report = new PatchReport();
            Limits.Patch(harmony, report);
            BoostPatches.Patch(harmony, report);
            BoostGui.Patch(harmony, report);
            Log(report.Summary());

            if (report.Failures > 0)
            {
                throw new InvalidOperationException("Global War base failed to apply " + report.Failures + " required patch(es); see global-war.log. Mod disabled to avoid silent degradation.");
            }
            Log("BOOT ok: all required patches applied");
        }
        catch (Exception ex)
        {
            Log("INIT ERROR: " + ex);
            throw;
        }
    }
}
