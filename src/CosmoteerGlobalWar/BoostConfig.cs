using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GlobalWar;

public sealed class GlobalWarConfig
{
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
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static GlobalWarConfig Load(string path)
    {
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
        // Legacy configs may carry RwrMinAlpha below 0.75 (validated as [0.75, 1] since 007d, the GUI
        // already clamped it). Clamp such values instead of refusing to boot the mod; out-of-range
        // values outside [0, 0.75) (e.g. > 1) are still reported by ValidateAll.
        if (config.Radar == null)
        {
            config.Radar = new GlobalWar.Core.Radar.RadarTuning();
        }
        else if (config.Radar.RwrMinAlpha >= 0f && config.Radar.RwrMinAlpha < 0.75f)
        {
            config.Radar.RwrMinAlpha = 0.75f;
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
            config = Load(path);
        }
        else
        {
            config = new GlobalWarConfig();
            File.WriteAllText(path, Serialize(config));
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

    public static List<string> ValidateAll(GlobalWarConfig config)
    {
        var errors = new List<string>();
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
        }
        if (config.Radar == null)
        {
            errors.Add("Radar section missing");
        }
        else
        {
            errors.AddRange(config.Radar.Validate());
        }
        return errors;
    }

    public static string Serialize(GlobalWarConfig config)
    {
        return JsonSerializer.Serialize(config, JsonOptions);
    }
}
