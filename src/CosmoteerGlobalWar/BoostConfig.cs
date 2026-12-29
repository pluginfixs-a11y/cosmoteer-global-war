using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GlobalWar;

public sealed class GlobalWarConfig
{
    /// <summary>Config schema version. 0/absent = legacy (before 007e), 1 = 007e..014, current = 2. Written by Save/LoadOrCreate.</summary>
    public int ConfigVersion { get; set; }
    public LimitsConfig Limits { get; set; } = new LimitsConfig();
    public BoostTuning Boost { get; set; } = new BoostTuning();
    public GlobalWar.Core.Radar.RadarTuning Radar { get; set; } = new GlobalWar.Core.Radar.RadarTuning();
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
    public double BonusPerSuperEngine { get; set; } = 1.0;
    public double MaxMultiplier { get; set; } = 10.0;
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
        if (ChargeSeconds <= 0) errors.Add("Boost.ChargeSeconds must be > 0");
        if (BaseMultiplier < 1.0) errors.Add("Boost.BaseMultiplier must be >= 1");
        if (MaxMultiplier < BaseMultiplier) errors.Add("Boost.MaxMultiplier must be >= BaseMultiplier");
        if (BonusPerSuperEngine < 0) errors.Add("Boost.BonusPerSuperEngine must be >= 0");
        if (SmallShipMassTonnes <= 0) errors.Add("Boost.SmallShipMassTonnes must be > 0");
        if (HugeShipMassTonnes <= SmallShipMassTonnes) errors.Add("Boost.HugeShipMassTonnes must be > SmallShipMassTonnes");
        if (HugeShipSizeScale <= 0 || HugeShipSizeScale > 1) errors.Add("Boost.HugeShipSizeScale must be in (0, 1]");
        if (ChargeMaxSpeedFactor <= 0 || ChargeMaxSpeedFactor > 1) errors.Add("Boost.ChargeMaxSpeedFactor must be in (0, 1]");
        if (ActiveTurnRateFactor <= 0 || ActiveTurnRateFactor > 1) errors.Add("Boost.ActiveTurnRateFactor must be in (0, 1]");
        if (RecoverySeconds <= 0) errors.Add("Boost.RecoverySeconds must be > 0");
        if (RecoverySmallScale <= 0 || RecoveryHugeScale < RecoverySmallScale) errors.Add("Boost.Recovery*Scale invalid");
        if (string.IsNullOrWhiteSpace(Hotkey)) errors.Add("Boost.Hotkey must be a key name such as K");
        return errors;
    }
}

public static class GlobalWarConfigIO
{
    public const int CurrentConfigVersion = 2;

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
        // Migration 0/1 -> 2 (stage 7 Q113): existing values are kept, AI boost defaults to on
        // for old configs. Negative/unknown versions are left for ValidateAll to reject.
        if (config.ConfigVersion >= 0 && config.ConfigVersion < CurrentConfigVersion)
        {
            if (config.Boost != null)
            {
                config.Boost.AiBoostEnabled = true;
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
            Save(path, config);
            log("CONFIG created defaults at " + path);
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
