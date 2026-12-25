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
    public void SaveAndLoad_Roundtrip_AndLogs()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "nested", "globalwar.json");
            var cfg = new GlobalWarConfig();
            cfg.Boost.BaseMultiplier = 6.0;
            cfg.Boost.Hotkey = "J";
            cfg.Limits.WorldRadiusMeters = 1_000_000f;
            cfg.Limits.ForceUnlimitedLinearVelocity = false;

            var logs = new List<string>();
            GlobalWarConfigIO.Save(path, cfg, logs.Add);

            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));
            Assert.Contains(logs, l => l.Contains("CONFIG saved", StringComparison.Ordinal));

            var loaded = GlobalWarConfigIO.Load(path);
            Assert.Equal(6.0, loaded.Boost.BaseMultiplier);
            Assert.Equal("J", loaded.Boost.Hotkey);
            Assert.Equal(1_000_000f, loaded.Limits.WorldRadiusMeters);
            Assert.False(loaded.Limits.ForceUnlimitedLinearVelocity);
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
            Assert.Equal(2_000_000f, cfg.Limits.WorldRadiusMeters);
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

            var tooBigRadius = new GlobalWarConfig();
            tooBigRadius.Limits.WorldRadiusMeters = 100_000_008f;
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, tooBigRadius));
            Assert.False(File.Exists(path));

            var smallRadius = new GlobalWarConfig();
            smallRadius.Limits.WorldRadiusMeters = 50_000f;
            Assert.Throws<InvalidDataException>(() => GlobalWarConfigIO.Save(path, smallRadius));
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
        cfg.Limits.WorldRadiusMeters = 4_000_000f;
        var clone = GlobalWarConfigIO.Clone(cfg);
        cfg.Boost.BaseMultiplier = 3.0;
        cfg.Limits.WorldRadiusMeters = 1_000_000f;
        Assert.Equal(7.0, clone.Boost.BaseMultiplier);
        Assert.Equal(4_000_000f, clone.Limits.WorldRadiusMeters);
    }

    [Fact]
    public void Load_InvalidValues_Throws()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            File.WriteAllText(path, "{ \"Limits\": { \"WorldRadiusMeters\": 100000008 }, \"Boost\": {} }");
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
