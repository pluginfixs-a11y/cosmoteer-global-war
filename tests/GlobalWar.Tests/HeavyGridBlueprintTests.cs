using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GlobalWar.Core.Strategy;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 7.1 (019): repo-level checks for the heavy grid test blueprint (2220 parts, 158x17 tiles,
/// wider than vanilla 120x120, below Huge 1000x1000) and its builtin ship registration.
/// Game-side loading/validity/spawn/FPS are verified in .test-run (docs/Tech_Grid.md).
/// </summary>
public class HeavyGridBlueprintTests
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
    public void ModRules_RegistersHeavyGridBuiltinShip()
    {
        string root = FindRepoRoot();
        string rules = File.ReadAllText(Path.Combine(root, "mod", "mod.rules"));
        Match block = Regex.Match(rules, @"\{\s*Action\s*=\s*AddMany\s*AddTo\s*=\s*""<builtin_ships/builtins\.rules>/Ships""\s*ManyToAdd\s*\[(?<entries>.*?)\]\s*\}", RegexOptions.Singleline);
        Assert.True(block.Success, "mod.rules has no AddMany into <builtin_ships/builtins.rules>/Ships");
        string entries = block.Groups["entries"].Value;
        Assert.Matches(new Regex(@"ID\s*=\s*""globalwar\.heavy_grid"""), entries);
        Assert.Matches(new Regex(@"File\s*=\s*""ships/heavy_grid/heavy_grid\.ship\.png"""), entries);
    }

    [Fact]
    public void ModRules_SetsMaxBordersHugeForAllBaseShips()
    {
        string root = FindRepoRoot();
        string rules = File.ReadAllText(Path.Combine(root, "mod", "mod.rules"));
        Match block = Regex.Match(rules, @"Action\s*=\s*Overrides\s*OverrideIn\s*=\s*""<ships/base_ship\.rules>""\s*Overrides\s*\{\s*MaxBorders\s*\{(?<body>.*?)\}\s*\}", RegexOptions.Singleline);
        Assert.True(block.Success, "mod.rules has no MaxBorders override for <ships/base_ship.rules>");
        string body = block.Groups["body"].Value;
        Assert.Matches(@"\bLeft\s*=\s*-500\b", body);
        Assert.Matches(@"\bRight\s*=\s*500\b", body);
        Assert.Matches(@"\bTop\s*=\s*-500\b", body);
        Assert.Matches(@"\bBottom\s*=\s*500\b", body);
    }

    [Fact]
    public void HeavyGrid_PngAndMeta_MatchLayoutAndHash()
    {
        string root = FindRepoRoot();
        string dir = Path.Combine(root, "mod", "ships", "heavy_grid");
        string png = Path.Combine(dir, "heavy_grid.ship.png");
        string metaPath = Path.Combine(dir, "heavy_grid.meta.json");
        Assert.True(File.Exists(png), "missing " + png);
        Assert.True(File.Exists(metaPath), "missing " + metaPath);

        byte[] pngBytes = File.ReadAllBytes(png);
        Assert.True(pngBytes.Length > 8);
        byte[] signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Assert.Equal(signature, pngBytes.Take(8).ToArray());

        JsonObject meta = (JsonObject)JsonNode.Parse(File.ReadAllText(metaPath))!;
        Assert.Equal("globalwar.heavy_grid", (string?)meta["id"]);
        Assert.Equal("heavy_grid.ship.png", (string?)meta["file"]);
        int parts = (int)meta["parts"]!;
        int doors = (int)meta["doors"]!;
        int width = (int)meta["width_tiles"]!;
        int height = (int)meta["height_tiles"]!;
        Assert.Equal(2220, parts);
        Assert.Equal(52, doors);
        Assert.Equal(158, width);
        Assert.Equal(17, height);
        Assert.Equal(-6, (int)meta["min_x"]!);
        Assert.Equal(152, (int)meta["max_x"]!);
        Assert.Equal(-7, (int)meta["min_y"]!);
        Assert.Equal(10, (int)meta["max_y"]!);
        Assert.Equal(15385, (int)meta["png_bytes"]!);
        Assert.Equal(512, (int)meta["image_size"]!);
        Assert.Equal(8117, (int)meta["embedded_bytes"]!);
        Assert.True(parts >= 2000, "heavy grid parts < 2000: " + parts);
        Assert.True(width > 120, "heavy grid width does not exceed vanilla 120: " + width);
        Assert.True(width <= 1000 && height <= 1000, "heavy grid bounds exceed Huge 1000x1000: " + width + "x" + height);
        string sha = Convert.ToHexString(SHA256.HashData(pngBytes)).ToLowerInvariant();
        Assert.Equal("7a3d67e236e61efdf10a08b413100a3c9b0658d82cf821b67a99e4173e24e01b", sha);
        Assert.Equal(sha, (string?)meta["png_sha256"]);
    }

    [Fact]
    public void BlueprintCatalog_DoesNotContainTestShip()
    {
        Assert.DoesNotContain("globalwar.heavy_grid", BlueprintCatalog.AllIds());
        Assert.DoesNotContain("heavy_grid", BlueprintCatalog.AllIds());
    }
}
