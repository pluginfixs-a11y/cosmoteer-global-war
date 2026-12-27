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
}
