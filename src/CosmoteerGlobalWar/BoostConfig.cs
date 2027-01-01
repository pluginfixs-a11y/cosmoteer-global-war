using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GlobalWar;

public sealed class GlobalWarConfig
{
    /// <summary>Config schema version. 0/absent = legacy (before 007e), 1 = 007e..014, 2 = 015..031, 3 = 8.6a Tunnels, 4 = 8.6a B+C boost x7, current = 5 (8.6b Tunnels production: enabled by default + gate economy). Written by Save/LoadOrCreate.</summary>
    public int ConfigVersion { get; set; }
    public LimitsConfig Limits { get; set; } = new LimitsConfig();
    public BoostTuning Boost { get; set; } = new BoostTuning();
    public GlobalWar.Core.Radar.RadarTuning Radar { get; set; } = new GlobalWar.Core.Radar.RadarTuning();

    /// <summary>8.6a/8.6b tunnel zone settings (see TunnelsConfig: enabled by default since config v5).</summary>
    public TunnelsConfig Tunnels { get; set; } = new TunnelsConfig();
}

/// <summary>
/// 8.6b: production tunnel settings (8.6a decision B+C go, 01.01.2027). Enabled by default; gates
/// need live same-faction stations at both ends and pay hourly supplies upkeep (StrategyTuning).
/// </summary>
public sealed class TunnelsConfig
{
    /// <summary>Enables the TunnelManager corridor/drag effect and gate economy.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tunnel speed/drag factor (x5 / x10 / x20 presets), separate from the boost cap x7 (owner decision 01.01.2027, B+C).</summary>
    public double SpeedMultiplier { get; set; } = 10.0;

    /// <summary>Corridor capsule radius around the A-B axis in meters.</summary>
    public float CorridorRadiusMeters { get; set; } = 2000f;

    /// <summary>Telemetry line interval inside an active corridor (seconds, sim time).</summary>
    public float TelemetryIntervalSeconds { get; set; } = 1.0f;

    /// <summary>Hourly supplies upkeep paid by each tunnel (half from each gate station); 0 = free gates.</summary>
    public float GateUpkeepSuppliesPerHour { get; set; } = 2.0f;

    /// <summary>Cooldown before a deactivated tunnel pair may reactivate after gates are restored.</summary>
    public float ActivationCooldownSeconds { get; set; } = 30.0f;

    /// <summary>Maximum simultaneously active tunnel pairs (0 disables activation, max 4).</summary>
    public int MaxActiveTunnels { get; set; } = 3;

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!double.IsFinite(SpeedMultiplier) || SpeedMultiplier < 1.0 || SpeedMultiplier > 20.0)
        {
            errors.Add("Tunnels.SpeedMultiplier must be in [1, 20]");
        }
        if (!float.IsFinite(CorridorRadiusMeters) || CorridorRadiusMeters < 100f || CorridorRadiusMeters > 50000f)
        {
            errors.Add("Tunnels.CorridorRadiusMeters must be in [100, 50000]");
        }
        if (!float.IsFinite(TelemetryIntervalSeconds) || TelemetryIntervalSeconds <= 0f || TelemetryIntervalSeconds > 3600f)
        {
            errors.Add("Tunnels.TelemetryIntervalSeconds must be in (0, 3600]");
        }
        if (!float.IsFinite(GateUpkeepSuppliesPerHour) || GateUpkeepSuppliesPerHour < 0f || GateUpkeepSuppliesPerHour > 1000f)
        {
            errors.Add("Tunnels.GateUpkeepSuppliesPerHour must be in [0, 1000]");
        }
        if (!float.IsFinite(ActivationCooldownSeconds) || ActivationCooldownSeconds < 0f || ActivationCooldownSeconds > 3600f)
        {
            errors.Add("Tunnels.ActivationCooldownSeconds must be in [0, 3600]");
        }
        if (MaxActiveTunnels < 0 || MaxActiveTunnels > 4)
        {
            errors.Add("Tunnels.MaxActiveTunnels must be in [0, 4]");
        }
        return errors;
    }
}

public sealed class LimitsConfig
{
    /// <summary>Force unlimited linear velocity on ship physics bodies.</summary>
    public bool ForceUnlimitedLinearVelocity { get; set; } = true;
}

public sealed class BoostTuning
{
    public double ChargeSeconds { get; set; } = 10.0;
    public double BaseMultiplier { get; set; } = 5.0;
    // 8.6a owner decision B+C (01.01.2027): boost cap x10 -> x7; 5 super engines on a small ship
    // still reach the cap: 5 + 5 * 0.4 = 7.
    public double BonusPerSuperEngine { get; set; } = 0.4;
    public double MaxMultiplier { get; set; } = 7.0;
    public double SmallShipMassTonnes { get; set; } = 3000.0;
    public double HugeShipMassTonnes { get; set; } = 30000.0;
    public double HugeShipSizeScale { get; set; } = 0.5;
    public double ChargeMaxSpeedFactor { get; set; } = 0.5;
    public double ActiveTurnRateFactor { get; set; } = 0.25;
    public double RecoverySeconds { get; set; } = 10.0;
    public double RecoverySmallScale { get; set; } = 0.75;
    public double RecoveryHugeScale { get; set; } = 1.5;
    public string Hotkey { get; set; } = "K";

    /// <summary>Stage 7 Q113: allow AI fleets to use super-boost outside combat (config v2).</summary>
    public bool AiBoostEnabled { get; set; } = true;

    public List<string> Validate()
    {
        var errors = new List<string>();
        // 018 (F21): System.Text.Json turns 1e400 into +Infinity without an error and huge finite
        // values (1e300) produce zero drag/loss factors. Reject non-finite and absurd values here.
        if (!double.IsFinite(ChargeSeconds) || ChargeSeconds <= 0 || ChargeSeconds > 3600) errors.Add("Boost.ChargeSeconds must be in (0, 3600]");
        if (!double.IsFinite(BaseMultiplier) || BaseMultiplier < 1.0 || BaseMultiplier > 1000) errors.Add("Boost.BaseMultiplier must be in [1, 1000]");
        if (!double.IsFinite(MaxMultiplier) || MaxMultiplier < BaseMultiplier || MaxMultiplier > 1000) errors.Add("Boost.MaxMultiplier must be in [BaseMultiplier, 1000]");
        if (!double.IsFinite(BonusPerSuperEngine) || BonusPerSuperEngine < 0 || BonusPerSuperEngine > 1000) errors.Add("Boost.BonusPerSuperEngine must be in [0, 1000]");
        if (!double.IsFinite(SmallShipMassTonnes) || SmallShipMassTonnes <= 0 || SmallShipMassTonnes > 1e8) errors.Add("Boost.SmallShipMassTonnes must be in (0, 1e8]");
        if (!double.IsFinite(HugeShipMassTonnes) || HugeShipMassTonnes <= SmallShipMassTonnes || HugeShipMassTonnes > 1e8) errors.Add("Boost.HugeShipMassTonnes must be in (SmallShipMassTonnes, 1e8]");
        if (!double.IsFinite(HugeShipSizeScale) || HugeShipSizeScale <= 0 || HugeShipSizeScale > 1) errors.Add("Boost.HugeShipSizeScale must be in (0, 1]");
        if (!double.IsFinite(ChargeMaxSpeedFactor) || ChargeMaxSpeedFactor <= 0 || ChargeMaxSpeedFactor > 1) errors.Add("Boost.ChargeMaxSpeedFactor must be in (0, 1]");
        if (!double.IsFinite(ActiveTurnRateFactor) || ActiveTurnRateFactor <= 0 || ActiveTurnRateFactor > 1) errors.Add("Boost.ActiveTurnRateFactor must be in (0, 1]");
        if (!double.IsFinite(RecoverySeconds) || RecoverySeconds <= 0 || RecoverySeconds > 3600) errors.Add("Boost.RecoverySeconds must be in (0, 3600]");
        if (!double.IsFinite(RecoverySmallScale) || !double.IsFinite(RecoveryHugeScale) || RecoverySmallScale <= 0 || RecoverySmallScale > 100 || RecoveryHugeScale < RecoverySmallScale || RecoveryHugeScale > 100) errors.Add("Boost.Recovery*Scale invalid");
        if (string.IsNullOrWhiteSpace(Hotkey)) errors.Add("Boost.Hotkey must be a key name such as K");
        return errors;
    }
}

/// <summary>
/// 018 (F18/F23): game-free radar hotkey syntax ("Y", "Shift+O", "Ctrl+O", "Alt+O").
/// Lives in BoostConfig.cs because that file is linked into the test project (no game DLLs there).
/// </summary>
public static class GlobalWarHotkeySyntax
{
    public static bool IsModifierName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name.Equals("Shift", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Control", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Alt", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Splits a radar hotkey without dropping empty parts: "Shift+", "+O", "O+" and "Shift++O" are
    /// invalid, and a modifier cannot be the main key ("Shift+Shift", "Ctrl+Alt").
    /// modifier is "" or "Shift"/"Control"/"Alt".
    /// </summary>
    public static bool TryParseRadarHotkey(string? text, out string modifier, out string keyName)
    {
        modifier = "";
        keyName = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 2) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) return false;
        }
        keyName = parts[parts.Length - 1];
        if (IsModifierName(keyName)) return false;
        if (parts.Length == 1) return true;
        string mod = parts[0];
        if (mod.Equals("Shift", StringComparison.OrdinalIgnoreCase))
        {
            modifier = "Shift";
            return true;
        }
        if (mod.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || mod.Equals("Control", StringComparison.OrdinalIgnoreCase))
        {
            modifier = "Control";
            return true;
        }
        if (mod.Equals("Alt", StringComparison.OrdinalIgnoreCase))
        {
            modifier = "Alt";
            return true;
        }
        return false;
    }
}

public static class GlobalWarConfigIO
{
    public const int CurrentConfigVersion = 5;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static GlobalWarConfig Load(string path)
    {
        return LoadInternal(path, out _);
    }

    private static GlobalWarConfig LoadInternal(string path, out bool migrated)
    {
        migrated = false;
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Config file not found: " + path, path);
        }
        string json = File.ReadAllText(path);
        GlobalWarConfig config;
        try
        {
            config = JsonSerializer.Deserialize<GlobalWarConfig>(json, JsonOptions)
                ?? throw new InvalidDataException("Config deserialized to null: " + path);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Config JSON is malformed in " + path + ": " + ex.Message, ex);
        }
        if (config.Radar == null)
        {
            config.Radar = new GlobalWar.Core.Radar.RadarTuning();
        }
        // 007e (owner 27.12.2026 14:15): RWR became more transparent (default 0.75 -> 0.45) and the valid
        // range widened to [0.2, 1]. Legacy configs (ConfigVersion 0) are migrated once: the old default
        // 0.75 becomes 0.45, values below 0.2 are clamped to 0.2; other values in [0.2, 1] are kept.
        // Explicitly chosen values in a version 1 config are never rewritten. Invalid versions (negative
        // or > current) and out-of-range/non-finite alphas are reported by ValidateAll.
        if (config.ConfigVersion == 0)
        {
            float alpha = config.Radar.RwrMinAlpha;
            if (float.IsFinite(alpha) && MathF.Abs(alpha - 0.75f) <= 1e-4f)
            {
                config.Radar.RwrMinAlpha = 0.45f;
            }
            else if (float.IsFinite(alpha) && alpha >= 0f && alpha < 0.2f)
            {
                config.Radar.RwrMinAlpha = 0.2f;
            }
        }
        if (config.Tunnels == null)
        {
            config.Tunnels = new TunnelsConfig();
        }
        // Migration 0/1 -> 2 (stage 7 Q113): AI boost defaults to on only for configs older than v2
        // (the field did not exist before v2). A v2+ explicit AiBoostEnabled=false is never overwritten.
        // Migration 2 -> 3 (8.6a): Tunnels section defaults (Enabled=false); all existing values are kept.
        // Migration 3 -> 4 (8.6a decision B+C, 01.01.2027): boost cap x10 -> x7 (BonusPerSuperEngine 1 -> 0.4,
        // MaxMultiplier 10 -> 7). Only the old default pair is rewritten: an explicitly customized pair
        // (custom bonus or max) is preserved, like the radar alpha rule above.
        // Negative/unknown versions are left for ValidateAll to reject.
        if (config.ConfigVersion >= 0 && config.ConfigVersion < CurrentConfigVersion)
        {
            if (config.ConfigVersion < 2 && config.Boost != null)
            {
                config.Boost.AiBoostEnabled = true;
            }
            if (config.ConfigVersion < 4 && config.Boost != null
                && Math.Abs(config.Boost.MaxMultiplier - 10.0) <= 1e-9
                && Math.Abs(config.Boost.BonusPerSuperEngine - 1.0) <= 1e-9
                && double.IsFinite(config.Boost.BaseMultiplier)
                && config.Boost.BaseMultiplier <= 7.0)
            {
                // iceman-06 major: a custom BaseMultiplier > 7 must not be bricked by lowering the
                // cap below it; such custom configs keep their old values and fail-closed validation.
                config.Boost.MaxMultiplier = 7.0;
                config.Boost.BonusPerSuperEngine = 0.4;
            }
            if (config.ConfigVersion < 5 && config.Tunnels != null && !config.Tunnels.Enabled)
            {
                // 8.6b: the 8.6a spike default was Enabled=false; production tunnels are on by default.
                config.Tunnels.Enabled = true;
            }
            config.ConfigVersion = CurrentConfigVersion;
            migrated = true;
        }
        var errors = ValidateAll(config);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid config " + path + ": " + string.Join("; ", errors));
        }
        return config;
    }

    public static GlobalWarConfig LoadOrCreate(string path, Action<string> log)
    {
        GlobalWarConfig config;
        if (File.Exists(path))
        {
            config = LoadInternal(path, out bool migrated);
            if (migrated)
            {
                // T13: persist the migrated schema once so the next load does not re-run migration.
                // T13-fix: a read-only/locked file must not stop the mod from loading; keep the migrated
                // config in memory and log the failed persist instead.
                try
                {
                    Save(path, config, log);
                    log("CONFIG migrated to v" + CurrentConfigVersion + " at " + path);
                }
                catch (Exception ex)
                {
                    log("CONFIG migrate save failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        else
        {
            config = new GlobalWarConfig { ConfigVersion = CurrentConfigVersion };
            // i4: use the atomic tmp+move path for the first write as well.
            // 018 (F24): a read-only mod directory must not stop the mod from loading; keep defaults in memory.
            try
            {
                Save(path, config);
                log("CONFIG created defaults at " + path);
            }
            catch (Exception ex)
            {
                log("CONFIG create save failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        return config;
    }

    public static void Save(string path, GlobalWarConfig config, Action<string>? log = null)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (config == null) throw new ArgumentNullException(nameof(config));
        var errors = ValidateAll(config);
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Invalid config: " + string.Join("; ", errors));
        }
        config.ConfigVersion = CurrentConfigVersion;
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string tmp = full + ".tmp";
        File.WriteAllText(tmp, Serialize(config));
        File.Move(tmp, full, overwrite: true);
        log?.Invoke("CONFIG saved to " + full);
    }

    public static GlobalWarConfig Clone(GlobalWarConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        return JsonSerializer.Deserialize<GlobalWarConfig>(Serialize(config), JsonOptions)
            ?? throw new InvalidDataException("Cloned config deserialized to null");
    }

    /// <summary>
    /// Optional hotkey parser hook installed by the mod (GlobalWarHotkey.TryParse checks the vanilla
    /// ViKey enum). Core config code stays game-free and testable without Halfling references.
    /// </summary>
    public static Func<string, bool>? HotkeyValidator { get; set; }

    /// <summary>Optional radar hotkey parser hook ("O", "Shift+O", ...) installed by the mod.</summary>
    public static Func<string, bool>? RadarHotkeyValidator { get; set; }

    public static List<string> ValidateAll(GlobalWarConfig config)
    {
        var errors = new List<string>();
        if (config.ConfigVersion < 0 || config.ConfigVersion > CurrentConfigVersion)
        {
            errors.Add("ConfigVersion must be in [0, " + CurrentConfigVersion + "]");
        }
        if (config.Limits == null)
        {
            errors.Add("Limits section missing");
        }
        if (config.Boost == null)
        {
            errors.Add("Boost section missing");
        }
        else
        {
            errors.AddRange(config.Boost.Validate());
            if (HotkeyValidator != null && !string.IsNullOrWhiteSpace(config.Boost.Hotkey) && !HotkeyValidator(config.Boost.Hotkey))
            {
                // Unknown key names must fail validation (LOGGED/UI/boot) instead of bricking the
                // mod later when the hotkey is parsed during boot.
                errors.Add("Boost.Hotkey is not a valid key name: " + config.Boost.Hotkey);
            }
        }
        if (config.Tunnels == null)
        {
            errors.Add("Tunnels section missing");
        }
        else
        {
            errors.AddRange(config.Tunnels.Validate());
        }
        if (config.Radar == null)
        {
            errors.Add("Radar section missing");
        }
        else
        {
            errors.AddRange(config.Radar.Validate());
            if (RadarHotkeyValidator != null)
            {
                if (!string.IsNullOrWhiteSpace(config.Radar.ModeHotkey) && !RadarHotkeyValidator(config.Radar.ModeHotkey))
                {
                    errors.Add("Radar.ModeHotkey is not a valid key: " + config.Radar.ModeHotkey);
                }
                if (!string.IsNullOrWhiteSpace(config.Radar.PassiveHotkey) && !RadarHotkeyValidator(config.Radar.PassiveHotkey))
                {
                    errors.Add("Radar.PassiveHotkey is not a valid key: " + config.Radar.PassiveHotkey);
                }
                if (!string.IsNullOrWhiteSpace(config.Radar.LockHotkey) && !RadarHotkeyValidator(config.Radar.LockHotkey))
                {
                    errors.Add("Radar.LockHotkey is not a valid key: " + config.Radar.LockHotkey);
                }
            }
        }
        return errors;
    }

    public static string Serialize(GlobalWarConfig config)
    {
        return JsonSerializer.Serialize(config, JsonOptions);
    }
}
