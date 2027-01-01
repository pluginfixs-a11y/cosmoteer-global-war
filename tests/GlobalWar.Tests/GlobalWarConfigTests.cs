using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GlobalWar;
using Xunit;

namespace GlobalWar.Tests;

public class GlobalWarConfigTests
{
    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw-config-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void LegacyJsonWithoutRadar_GetsRadarDefaults()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            File.WriteAllText(path, "{\"Limits\":{\"ForceUnlimitedLinearVelocity\":true},\"Boost\":{\"Hotkey\":\"K\"}}");
            var loaded = GlobalWarConfigIO.Load(path);
            Assert.NotNull(loaded.Radar);
            Assert.Equal("O", loaded.Radar.ModeHotkey);
            Assert.Equal("Shift+O", loaded.Radar.PassiveHotkey);
            Assert.Equal(30_000f, loaded.Radar.RangeForBlocks(1), 3);
            Assert.Equal(6.0f, loaded.Radar.TotalSweepSeconds, 3);
            Assert.Empty(loaded.Radar.Validate());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void InvalidRadarTuning_IsRejectedByValidateAll()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"TrackSeconds\":1,\"DetectSeconds\":2}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_Roundtrip_AndLogs()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "nested", "globalwar.json");
            var cfg = new GlobalWarConfig();
            cfg.Boost.BaseMultiplier = 6.0;
            cfg.Boost.Hotkey = "J";
            cfg.Limits.ForceUnlimitedLinearVelocity = false;

            var logs = new List<string>();
            GlobalWarConfigIO.Save(path, cfg, logs.Add);

            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));
            Assert.Contains(logs, l => l.Contains("CONFIG saved", StringComparison.Ordinal));

            var loaded = GlobalWarConfigIO.Load(path);
            Assert.Equal(6.0, loaded.Boost.BaseMultiplier);
            Assert.Equal("J", loaded.Boost.Hotkey);
            Assert.False(loaded.Limits.ForceUnlimitedLinearVelocity);
            Assert.DoesNotContain("WorldRadiusMeters", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadOrCreate_MissingFile_CreatesDefaults()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            var logs = new List<string>();
            var cfg = GlobalWarConfigIO.LoadOrCreate(path, logs.Add);
            Assert.True(File.Exists(path));
            Assert.True(cfg.Limits.ForceUnlimitedLinearVelocity);
            Assert.DoesNotContain("WorldRadiusMeters", File.ReadAllText(path));
            Assert.Equal(5.0, cfg.Boost.BaseMultiplier);
            Assert.Equal("K", cfg.Boost.Hotkey);
            Assert.Contains(logs, l => l.Contains("CONFIG created defaults", StringComparison.Ordinal));
            Assert.Throws<FileNotFoundException>(() => GlobalWarConfigIO.Load(Path.Combine(dir, "missing.json")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Save_InvalidConfig_Throws_AndWritesNothing()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");

            var lowBase = new GlobalWarConfig();
            lowBase.Boost.BaseMultiplier = 0.5;
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, lowBase));
            Assert.False(File.Exists(path));

            var emptyHotkey = new GlobalWarConfig();
            emptyHotkey.Boost.Hotkey = "  ";
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, emptyHotkey));
            Assert.False(File.Exists(path));

            // A syntactically unknown key must be rejected at validation time, not at mod boot.
            var badHotkey = new GlobalWarConfig();
            badHotkey.Boost.Hotkey = "NOTAKEY";
            GlobalWarConfigIO.HotkeyValidator = s => !string.Equals(s, "NOTAKEY", StringComparison.OrdinalIgnoreCase);
            try
            {
                Assert.Contains(GlobalWarConfigIO.ValidateAll(badHotkey), e => e.Contains("Boost.Hotkey"));
                Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, badHotkey));
                Assert.False(File.Exists(path));
            }
            finally
            {
                GlobalWarConfigIO.HotkeyValidator = null;
            }

            // Radar hotkeys are validated with the same hook mechanism before save/apply.
            var badRadar = new GlobalWarConfig();
            badRadar.Radar.ModeHotkey = "NOTAKEY";
            GlobalWarConfigIO.RadarHotkeyValidator = s => !string.Equals(s, "NOTAKEY", StringComparison.OrdinalIgnoreCase);
            try
            {
                Assert.Contains(GlobalWarConfigIO.ValidateAll(badRadar), e => e.Contains("Radar.ModeHotkey"));
                Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, badRadar));
                Assert.False(File.Exists(path));
            }
            finally
            {
                GlobalWarConfigIO.RadarHotkeyValidator = null;
            }

            var badMax = new GlobalWarConfig();
            badMax.Boost.BaseMultiplier = 7.0;
            badMax.Boost.MaxMultiplier = 6.0;
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, badMax));
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var cfg = new GlobalWarConfig();
        cfg.Boost.BaseMultiplier = 7.0;
        cfg.Limits.ForceUnlimitedLinearVelocity = false;
        var clone = GlobalWarConfigIO.Clone(cfg);
        cfg.Boost.BaseMultiplier = 3.0;
        cfg.Limits.ForceUnlimitedLinearVelocity = true;
        Assert.Equal(7.0, clone.Boost.BaseMultiplier);
        Assert.False(clone.Limits.ForceUnlimitedLinearVelocity);
    }

    [Fact]
    public void Load_InvalidValues_Throws()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            File.WriteAllText(path, "{ \"Limits\": { \"WorldRadiusMeters\": 100000008 }, \"Boost\": {} }");
            GlobalWarConfig legacy = GlobalWarConfigIO.Load(path);
            Assert.True(legacy.Limits.ForceUnlimitedLinearVelocity);
            Assert.DoesNotContain("WorldRadiusMeters", GlobalWarConfigIO.Serialize(legacy));

            File.WriteAllText(path, "{ \"Boost\": { \"BaseMultiplier\": 0.5 } }");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            File.WriteAllText(path, "not json");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ConfigVersion_MigratesLegacyRwrMinAlpha_Once()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            // Legacy (no ConfigVersion): old default 0.75 -> new default 0.45.
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.75}}");
            var legacy = GlobalWarConfigIO.Load(path);
            Assert.Equal(0.45f, legacy.Radar.RwrMinAlpha, 3);
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, legacy.ConfigVersion);

            // Legacy value below the new lower bound is clamped to 0.2 (not left invalid).
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.1}}");
            Assert.Equal(0.2f, GlobalWarConfigIO.Load(path).Radar.RwrMinAlpha, 3);
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.0}}");
            Assert.Equal(0.2f, GlobalWarConfigIO.Load(path).Radar.RwrMinAlpha, 3);

            // Legacy non-default value in [0.2, 1] stays as chosen.
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.55}}");
            Assert.Equal(0.55f, GlobalWarConfigIO.Load(path).Radar.RwrMinAlpha, 3);

            // Version 1: an explicit 0.75 is respected (no repeated migration).
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.75}}");
            var v1 = GlobalWarConfigIO.Load(path);
            Assert.Equal(0.75f, v1.Radar.RwrMinAlpha, 3);

            // Legacy file without the Radar section: default 0.45, migrated to version 1.
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{}}");
            var noRadar = GlobalWarConfigIO.Load(path);
            Assert.Equal(0.45f, noRadar.Radar.RwrMinAlpha, 3);
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, noRadar.ConfigVersion);

            // Legacy out-of-range alpha is not migrated into a valid value -> rejected.
            File.WriteAllText(path, "{\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":2.0}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Unknown future config version is rejected.
            File.WriteAllText(path, "{\"ConfigVersion\":6,\"Limits\":{},\"Boost\":{}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Out-of-range / non-finite alpha is still rejected.
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.05}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":2.0}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Save/LoadOrCreate write the current version; Clone keeps the version.
            string savedPath = Path.Combine(dir, "saved.json");
            var cfg = new GlobalWarConfig();
            GlobalWarConfigIO.Save(savedPath, cfg);
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, cfg.ConfigVersion);
            Assert.Contains("\"ConfigVersion\": 5", File.ReadAllText(savedPath));
            Assert.Equal(5, GlobalWarConfigIO.Load(savedPath).ConfigVersion);
            Assert.Equal(5, GlobalWarConfigIO.Clone(cfg).ConfigVersion);
            string createdPath = Path.Combine(dir, "created.json");
            var created = GlobalWarConfigIO.LoadOrCreate(createdPath, _ => { });
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, created.ConfigVersion);
            Assert.Equal(5, GlobalWarConfigIO.Load(createdPath).ConfigVersion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ConfigVersion_MigratesToCurrent_AiBoostEnabled_KeepsValuesAndRespectsExplicitFalse()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");

            // Defaults: v5, AI boost on, tunnels on (8.6b), boost cap x7 (B+C 01.01.2027).
            Assert.Equal(5, GlobalWarConfigIO.CurrentConfigVersion);
            var defaults = new GlobalWarConfig();
            Assert.True(defaults.Boost.AiBoostEnabled);
            Assert.True(defaults.Tunnels.Enabled);
            Assert.Equal(0.4, defaults.Boost.BonusPerSuperEngine, 6);
            Assert.Equal(7.0, defaults.Boost.MaxMultiplier, 6);
            Assert.Equal(2.0f, defaults.Tunnels.GateUpkeepSuppliesPerHour, 3);
            Assert.Equal(30.0f, defaults.Tunnels.ActivationCooldownSeconds, 3);
            Assert.Equal(3, defaults.Tunnels.MaxActiveTunnels);
            Assert.Empty(GlobalWarConfigIO.ValidateAll(defaults));

            // Version 1 config without the field: all values kept, AI boost defaults to on, version -> 5.
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{\"ForceUnlimitedLinearVelocity\":false},\"Boost\":{\"BaseMultiplier\":6.5,\"Hotkey\":\"J\"},\"Radar\":{\"RwrMinAlpha\":0.75,\"ModeHotkey\":\"P\",\"PassiveHotkey\":\"Shift+P\"}}");
            var migrated = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, migrated.ConfigVersion);
            Assert.True(migrated.Boost.AiBoostEnabled);
            Assert.Equal(6.5, migrated.Boost.BaseMultiplier);
            Assert.Equal("J", migrated.Boost.Hotkey);
            Assert.False(migrated.Limits.ForceUnlimitedLinearVelocity);
            Assert.Equal(0.75f, migrated.Radar.RwrMinAlpha, 3);
            Assert.Equal("P", migrated.Radar.ModeHotkey);
            Assert.Equal("Shift+P", migrated.Radar.PassiveHotkey);
            Assert.True(migrated.Tunnels.Enabled);
            Assert.Equal(10.0, migrated.Tunnels.SpeedMultiplier, 6);

            // Legacy v1 with an explicit false still migrates to AI on (old configs had no AI setting).
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{\"AiBoostEnabled\":false}}");
            var migratedFalse = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, migratedFalse.ConfigVersion);
            Assert.True(migratedFalse.Boost.AiBoostEnabled);

            // Version 2 explicit false is respected: v2 -> v5 keeps AiBoostEnabled=false (Goldfish major).
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Limits\":{},\"Boost\":{\"AiBoostEnabled\":false}}");
            var v2 = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, v2.ConfigVersion);
            Assert.False(v2.Boost.AiBoostEnabled);
            Assert.True(v2.Tunnels.Enabled);

            // v4 spike default Enabled=false migrates to production true; v5 explicit false is kept.
            File.WriteAllText(path, "{\"ConfigVersion\":4,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"Enabled\":false}}");
            var v4 = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, v4.ConfigVersion);
            Assert.True(v4.Tunnels.Enabled);
            File.WriteAllText(path, "{\"ConfigVersion\":5,\"Limits\":{},\"Boost\":{},\"Tunnels\":{\"Enabled\":false}}");
            var v5 = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, v5.ConfigVersion);
            Assert.False(v5.Tunnels.Enabled);

            // Old default boost pair (x10, bonus 1.0) from v0..v3 migrates to (x7, bonus 0.4).
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{\"MaxMultiplier\":10,\"BonusPerSuperEngine\":1.0,\"Hotkey\":\"J\"}}");
            var rebalanced = GlobalWarConfigIO.Load(path);
            Assert.Equal(5, rebalanced.ConfigVersion);
            Assert.Equal(7.0, rebalanced.Boost.MaxMultiplier, 6);
            Assert.Equal(0.4, rebalanced.Boost.BonusPerSuperEngine, 6);
            Assert.Equal("J", rebalanced.Boost.Hotkey);

            // Explicitly customized boost values are preserved (tunable config).
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{\"MaxMultiplier\":9,\"BonusPerSuperEngine\":0.7}}");
            var custom = GlobalWarConfigIO.Load(path);
            Assert.Equal(9.0, custom.Boost.MaxMultiplier, 6);
            Assert.Equal(0.7, custom.Boost.BonusPerSuperEngine, 6);

            // iceman-06 major: old default cap with a custom BaseMultiplier > 7 is NOT lowered below it
            // (would brick validation); it stays loadable as a customized boost.
            File.WriteAllText(path, "{\"ConfigVersion\":3,\"Limits\":{},\"Boost\":{\"BaseMultiplier\":8,\"MaxMultiplier\":10,\"BonusPerSuperEngine\":1.0}}");
            var highBase = GlobalWarConfigIO.Load(path);
            Assert.Equal(8.0, highBase.Boost.BaseMultiplier, 6);
            Assert.Equal(10.0, highBase.Boost.MaxMultiplier, 6);
            Assert.Equal(1.0, highBase.Boost.BonusPerSuperEngine, 6);

            // ValidateAll accepts 0..5 and rejects out-of-range versions.
            foreach (int version in new[] { 0, 1, 2, 3, 4, 5 })
            {
                var cfg = new GlobalWarConfig { ConfigVersion = version };
                Assert.Empty(GlobalWarConfigIO.ValidateAll(cfg));
            }
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig { ConfigVersion = 6 }));
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig { ConfigVersion = -1 }));

            // Wrong JSON type for the bool field is rejected by Load.
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Limits\":{},\"Boost\":{\"AiBoostEnabled\":\"yes\"}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Save writes v5 and the AI boost flag round-trips.
            string savedPath = Path.Combine(dir, "saved.json");
            var saved = new GlobalWarConfig();
            saved.Boost.AiBoostEnabled = false;
            GlobalWarConfigIO.Save(savedPath, saved);
            var loaded = GlobalWarConfigIO.Load(savedPath);
            Assert.Equal(5, loaded.ConfigVersion);
            Assert.False(loaded.Boost.AiBoostEnabled);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BoostAndRadarValidate_RejectNonFiniteEveryNumericField()
    {
        // 018 (F21/F22): every double/float knob must reject NaN and Infinity, not just key fields.
        var boost = new BoostTuning();
        var boostChecked = 0;
        foreach (PropertyInfo prop in typeof(BoostTuning).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanWrite) continue;
            if (prop.PropertyType != typeof(double) && prop.PropertyType != typeof(float)) continue;
            object original = prop.GetValue(boost)!;
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                prop.SetValue(boost, prop.PropertyType == typeof(float) ? (object)(float)bad : bad);
                Assert.NotEmpty(boost.Validate());
            }
            prop.SetValue(boost, original);
            boostChecked++;
        }
        Assert.True(boostChecked >= 11, "boostChecked=" + boostChecked);
        Assert.Empty(boost.Validate());

        var radar = new GlobalWar.Core.Radar.RadarTuning();
        var radarChecked = 0;
        foreach (PropertyInfo prop in typeof(GlobalWar.Core.Radar.RadarTuning).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanWrite || prop.PropertyType != typeof(float)) continue;
            object original = prop.GetValue(radar)!;
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                prop.SetValue(radar, bad);
                Assert.NotEmpty(radar.Validate());
            }
            prop.SetValue(radar, original);
            radarChecked++;
        }
        Assert.True(radarChecked >= 50, "radarChecked=" + radarChecked);
        var intChecked = 0;
        foreach (PropertyInfo prop in typeof(GlobalWar.Core.Radar.RadarTuning).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanWrite || prop.PropertyType != typeof(int)) continue;
            object original = prop.GetValue(radar)!;
            foreach (int bad in new[] { int.MinValue, 0 })
            {
                prop.SetValue(radar, bad);
                Assert.NotEmpty(radar.Validate());
            }
            prop.SetValue(radar, original);
            intChecked++;
        }
        Assert.True(intChecked >= 2, "intChecked=" + intChecked);
        Assert.Empty(radar.Validate());
    }

    [Fact]
    public void Load_RejectsOneE400AndHugeFiniteValues()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            // System.Text.Json parses 1e400 as +Infinity without error; validation must reject it.
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Boost\":{\"ChargeSeconds\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Boost\":{\"Hotkey\":\"K\"},\"Radar\":{\"ConeRangeFactor\":1e400}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            // Huge finite multipliers previously produced zero drag/loss factors.
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Boost\":{\"BaseMultiplier\":1e300,\"MaxMultiplier\":1e300}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig
            {
                Boost = new BoostTuning { ChargeSeconds = double.PositiveInfinity }
            }));
            // Review 018: huge finite radar values overflow downstream range math into Infinity.
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Radar\":{\"ConeRangeFactor\":1e35}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Radar\":{\"TickIntervalSeconds\":1e9}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig
            {
                Radar = new GlobalWar.Core.Radar.RadarTuning { ConeRangeFactor = 1e35f }
            }));
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig
            {
                Radar = new GlobalWar.Core.Radar.RadarTuning { SignalSmall = 1e10f }
            }));
            Assert.NotEmpty(GlobalWarConfigIO.ValidateAll(new GlobalWarConfig
            {
                Radar = new GlobalWar.Core.Radar.RadarTuning { CabinClarity = 1e30f }
            }));
            Assert.Empty(new GlobalWar.Core.Radar.RadarTuning().Validate());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void RadarHotkeySyntax_RejectsEmptyPartsAndModifierAsMain()
    {
        foreach (string bad in new[] { "Shift+", "+O", "O+", "Shift++O", "Shift+Shift", "Ctrl+Alt", "Shift", "Control", "Alt", "+", "alt+Y+Z" })
        {
            Assert.False(GlobalWarHotkeySyntax.TryParseRadarHotkey(bad, out _, out _), "should reject '" + bad + "'");
        }
        Assert.True(GlobalWarHotkeySyntax.TryParseRadarHotkey("Y", out string mod, out string key));
        Assert.Equal("", mod);
        Assert.Equal("Y", key);
        Assert.True(GlobalWarHotkeySyntax.TryParseRadarHotkey("Shift+O", out mod, out key));
        Assert.Equal("Shift", mod);
        Assert.Equal("O", key);
        Assert.True(GlobalWarHotkeySyntax.TryParseRadarHotkey("Ctrl+o", out mod, out key));
        Assert.Equal("Control", mod);
        Assert.Equal("o", key);
        Assert.True(GlobalWarHotkeySyntax.TryParseRadarHotkey("Alt+F5", out mod, out key));
        Assert.Equal("Alt", mod);
        Assert.Equal("F5", key);
    }

    [Fact]
    public void ValidateAll_ReportsInvalidRadarLockHotkey()
    {
        var badLock = new GlobalWarConfig();
        badLock.Radar.LockHotkey = "NOTAKEY";
        GlobalWarConfigIO.RadarHotkeyValidator = s => !string.Equals(s, "NOTAKEY", StringComparison.OrdinalIgnoreCase);
        try
        {
            Assert.Contains(GlobalWarConfigIO.ValidateAll(badLock), e => e.Contains("Radar.LockHotkey"));
        }
        finally
        {
            GlobalWarConfigIO.RadarHotkeyValidator = null;
        }
    }
}
