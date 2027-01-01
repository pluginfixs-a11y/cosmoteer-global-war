using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;

namespace GlobalWar;

public static class ModEntry
{
    private static bool _initialized;
    private static readonly HashSet<string> LoggedOnce = new HashSet<string>(StringComparer.Ordinal);
    private static readonly object LogLock = new object();
    private static WeakReference<Cosmoteer.Game.GameRoot>? _currentGame;

    /// <summary>T06: tracks the active game weakly so settings can refuse live apply in multiplayer.</summary>
    internal static void SetCurrentGame(Cosmoteer.Game.GameRoot? game)
    {
        _currentGame = game == null ? null : new WeakReference<Cosmoteer.Game.GameRoot>(game);
    }

    /// <summary>T06-fix: clears the tracked game when that exact session is disposed/ended.</summary>
    internal static void ClearCurrentGame(Cosmoteer.Game.GameRoot? game)
    {
        try
        {
            if (game != null && _currentGame != null && _currentGame.TryGetTarget(out Cosmoteer.Game.GameRoot? current)
                && ReferenceEquals(current, game))
            {
                _currentGame = null;
            }
        }
        catch
        {
            // Disposed/unreadable target: leave the reference alone (never clear a newer game blindly).
        }
    }

    internal static bool IsMultiplayerGame()
    {
        try
        {
            if (_currentGame != null && _currentGame.TryGetTarget(out Cosmoteer.Game.GameRoot? game) && game != null && game.NetManager != null)
            {
                return game.NetManager.IsMultiplayer;
            }
        }
        catch
        {
            // Disposed game/net manager: treat as single player (nothing to lock).
        }
        return false;
    }

    internal static string ModDir
    {
        get
        {
            string? location = typeof(ModEntry).Assembly.Location;
            return string.IsNullOrEmpty(location) ? AppContext.BaseDirectory : Path.GetDirectoryName(location)!;
        }
    }

    internal static string LogPath => Path.Combine(ModDir, "global-war.log");
    internal static string ConfigPath => Path.Combine(ModDir, "globalwar.json");

    internal static void Log(string message)
    {
        try
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine;
            lock (LogLock)
            {
                File.AppendAllText(LogPath, line);
            }
        }
        catch
        {
            // Logging must never crash the game.
        }
    }

    internal static void LogOnce(string message)
    {
        // 018 (F65): dynamic messages (ship ids, exception texts) must not grow the set without bound.
        lock (LoggedOnce)
        {
            if (LoggedOnce.Contains(message)) return;
            if (LoggedOnce.Count >= 4096) return;
            LoggedOnce.Add(message);
        }
        Log(message);
    }

    internal static void ApplyLiveConfig(GlobalWarConfig config)
    {
        if (config == null)
        {
            throw new ArgumentNullException(nameof(config));
        }
        var errors = GlobalWarConfigIO.ValidateAll(config);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid config: " + string.Join("; ", errors));
        }
        if (!GlobalWarHotkey.TryParse(config.Boost.Hotkey, out _))
        {
            throw new InvalidDataException("Boost.Hotkey is not a valid key name: " + config.Boost.Hotkey);
        }
        if (!RadarHotkey.IsValid(config.Radar.ModeHotkey))
        {
            throw new InvalidDataException("Radar.ModeHotkey is not a valid key: " + config.Radar.ModeHotkey);
        }
        if (!RadarHotkey.IsValid(config.Radar.PassiveHotkey))
        {
            throw new InvalidDataException("Radar.PassiveHotkey is not a valid key: " + config.Radar.PassiveHotkey);
        }
        if (!RadarHotkey.IsValid(config.Radar.LockHotkey))
        {
            throw new InvalidDataException("Radar.LockHotkey is not a valid key: " + config.Radar.LockHotkey);
        }
        BoostManager.Configure(config);
        TunnelManager.Configure(config);
        RadarRuntime.Configure(config);
        Limits.Configure(config);
        BoostGui.RefreshHotkey();
        Log("CONFIG live applied: base=" + config.Boost.BaseMultiplier.ToString(CultureInfo.InvariantCulture) + " hotkey=" + config.Boost.Hotkey
            + " aiBoost=" + config.Boost.AiBoostEnabled + " rwrMinAlpha=" + config.Radar.RwrMinAlpha.ToString(CultureInfo.InvariantCulture)
            + " radarMode=" + config.Radar.ModeHotkey + " radarPassive=" + config.Radar.PassiveHotkey + " radarLock=" + config.Radar.LockHotkey);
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
            GlobalWarConfigIO.HotkeyValidator = text => GlobalWarHotkey.TryParse(text, out _);
            GlobalWarConfigIO.RadarHotkeyValidator = text => RadarHotkey.IsValid(text);
            GlobalWarConfig config = GlobalWarConfigIO.LoadOrCreate(ConfigPath, Log);
            if (!GlobalWarHotkey.TryParse(config.Boost.Hotkey, out _))
            {
                throw new InvalidDataException("Boost.Hotkey is not a valid key name: " + config.Boost.Hotkey);
            }
            Log("CONFIG loaded: charge=" + config.Boost.ChargeSeconds.ToString(CultureInfo.InvariantCulture)
                + "s base=" + config.Boost.BaseMultiplier.ToString(CultureInfo.InvariantCulture)
                + " max=" + config.Boost.MaxMultiplier.ToString(CultureInfo.InvariantCulture));
            Limits.Configure(config);
            BoostManager.Configure(config);
            TunnelManager.Configure(config);
            RadarRuntime.Configure(config);

            var harmony = new Harmony("globalwar.cosmoteer_mod");
            var report = new PatchReport();
            Limits.Patch(harmony, report);
            BoostPatches.Patch(harmony, report);
            BoostGui.Patch(harmony, report);
            WarMapPatches.Patch(harmony, report);
            CombatPatches.Patch(harmony, report);
            Log(report.Summary());

            if (report.Failures > 0)
            {
                // T60: roll back already-applied Harmony patches before throwing so ModLoader does not
                // continue with a half-patched mod (silent degradation).
                try
                {
                    harmony.UnpatchAll("globalwar.cosmoteer_mod");
                    Log("PATCH rollback: UnpatchAll globalwar.cosmoteer_mod");
                }
                catch (Exception rollbackEx)
                {
                    Log("PATCH rollback error: " + rollbackEx.GetType().Name + ": " + rollbackEx.Message);
                }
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
