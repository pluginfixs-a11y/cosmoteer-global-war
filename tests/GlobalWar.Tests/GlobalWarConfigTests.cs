using System;
using System.Collections.Generic;
using System.IO;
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
            File.WriteAllText(path, "{\"ConfigVersion\":2,\"Limits\":{},\"Boost\":{}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Out-of-range / non-finite alpha is still rejected.
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":0.05}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));
            File.WriteAllText(path, "{\"ConfigVersion\":1,\"Limits\":{},\"Boost\":{},\"Radar\":{\"RwrMinAlpha\":2.0}}");
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Load(path));

            // Save/LoadOrCreate write version 1; Clone keeps the version.
            string savedPath = Path.Combine(dir, "saved.json");
            var cfg = new GlobalWarConfig();
            GlobalWarConfigIO.Save(savedPath, cfg);
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, cfg.ConfigVersion);
            Assert.Contains("\"ConfigVersion\": 1", File.ReadAllText(savedPath));
            Assert.Equal(1, GlobalWarConfigIO.Load(savedPath).ConfigVersion);
            Assert.Equal(1, GlobalWarConfigIO.Clone(cfg).ConfigVersion);
            string createdPath = Path.Combine(dir, "created.json");
            var created = GlobalWarConfigIO.LoadOrCreate(createdPath, _ => { });
            Assert.Equal(GlobalWarConfigIO.CurrentConfigVersion, created.ConfigVersion);
            Assert.Equal(1, GlobalWarConfigIO.Load(createdPath).ConfigVersion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
