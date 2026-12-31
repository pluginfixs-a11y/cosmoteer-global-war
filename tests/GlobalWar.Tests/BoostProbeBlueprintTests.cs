using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 7.8 (019): repo-level checks for the boost test blueprint (globalwar.boost_probe: 5 super engines
/// + 1 shield generator on a vanilla Model-L hull, mass verified in game via BOOST ... mass=),
/// its builtin ship registration and the build whitelist. Behaviour in game is verified in .test-run
/// (docs/Tech_Combat.md, specs/019-stage7/7.8-mvp/audit.md).
/// </summary>
public class BoostProbeBlueprintTests
{
    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "mod", "mod.rules")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Repo root with mod/mod.rules not found from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void ModRules_RegistersBoostProbeBuiltinShip()
    {
        string root = FindRepoRoot();
        string rules = File.ReadAllText(Path.Combine(root, "mod", "mod.rules"));
        Match block = Regex.Match(rules, @"\{\s*Action\s*=\s*AddMany\s*AddTo\s*=\s*""<builtin_ships/builtins\.rules>/Ships""\s*ManyToAdd\s*\[(?<entries>.*?)\]\s*\}", RegexOptions.Singleline);
        Assert.True(block.Success, "mod.rules has no AddMany into <builtin_ships/builtins.rules>/Ships");
        string entries = block.Groups["entries"].Value;
        Assert.Matches(new Regex(@"ID\s*=\s*""globalwar\.boost_probe"""), entries);
        Assert.Matches(new Regex(@"File\s*=\s*""ships/boost_probe/boost_probe\.ship\.png"""), entries);
    }

    [Fact]
    public void BoostProbe_MetaAndPng_MatchLayoutAndHash()
    {
        string root = FindRepoRoot();
        string dir = Path.Combine(root, "mod", "ships", "boost_probe");
        string png = Path.Combine(dir, "boost_probe.ship.png");
        string metaPath = Path.Combine(dir, "boost_probe.meta.json");
        Assert.True(File.Exists(png), "boost_probe.ship.png missing");
        Assert.True(File.Exists(metaPath), "boost_probe.meta.json missing");
        JsonNode meta = JsonNode.Parse(File.ReadAllText(metaPath))!;
        Assert.Equal("globalwar.boost_probe", (string?)meta["id"]);
        Assert.Equal("boost_probe.ship.png", (string?)meta["file"]);
        Assert.Equal("Model-L", (string?)meta["template"]);
        int hullParts = (int)meta["hull_parts"]!;
        int supers = (int)meta["super_engines"]!;
        int shields = (int)meta["shield_generators"]!;
        int filler = (int)meta["structure_filler"]!;
        int parts = (int)meta["parts"]!;
        Assert.Equal(5, supers);
        Assert.Equal(1, shields);
        Assert.True(hullParts > 0);
        Assert.Equal(hullParts + supers + shields + filler, parts);
        Assert.InRange((int)meta["width_tiles"]!, 1, 1000);
        Assert.InRange((int)meta["height_tiles"]!, 1, 1000);
        byte[] bytes = File.ReadAllBytes(png);
        string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Assert.Equal((string?)meta["png_sha256"], sha);
        Assert.Equal((int)meta["png_bytes"]!, bytes.Length);
    }

    [Fact]
    public void BuildScript_KeepsBoostProbeInModWhitelist()
    {
        string root = FindRepoRoot();
        string script = File.ReadAllText(Path.Combine(root, "scripts", "build.ps1"));
        Assert.Contains("ships\\boost_probe", script);
    }
}
