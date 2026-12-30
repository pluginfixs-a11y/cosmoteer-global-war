using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// 7.3 (021): repo-level checks for giant ore asteroid rules: custom ShipRules with ShipScale 14
/// (world extent 500+ tiles at 1600..3200 parts), 8 ore GeneratedShipDoodadRules with 100% ore
/// deposits, and mod.rules registration in Ships and Doodads lists.
/// </summary>
public class GiantAsteroidRulesTests
{
    private static readonly string[] Ores = { "iron", "copper", "carbon", "gold", "tritanium", "sulfur", "uranium", "hyperium" };

    private static readonly Dictionary<string, string> DescriptionOre = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["iron"] = "Iron",
        ["copper"] = "Copper",
        ["carbon"] = "Carbon",
        ["gold"] = "Gold",
        ["tritanium"] = "Tritanium",
        ["sulfur"] = "Sulfur",
        ["uranium"] = "Uranium",
        ["hyperium"] = "Hyperium",
    };

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "mod", "mod.rules")) && Directory.Exists(Path.Combine(dir, "mod", "doodads")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Repo root with mod/mod.rules not found from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void GiantShipRules_InheritsAsteroidWithShipScale14()
    {
        string path = Path.Combine(FindRepoRoot(), "mod", "ships", "giant_asteroid", "giant_asteroid.rules");
        Assert.True(File.Exists(path), "missing " + path);
        string text = File.ReadAllText(path);
        Assert.Matches(new Regex(@"GiantAsteroid\s*:\s*<\./Data/ships/asteroid/asteroid\.rules>/Asteroid"), text);
        Assert.Matches(new Regex(@"ID\s*=\s*globalwar\.giant_asteroid\b"), text);
        Assert.Matches(new Regex(@"ShipScale\s*=\s*14(\.0+)?\b"), text);
        Assert.Matches(new Regex(@"OtherIDs\s*=\s*\[\s*\]"), text);
    }

    [Fact]
    public void GiantDoodads_AllEightOres_HaveDepositsAndSpawnRadius792()
    {
        string root = FindRepoRoot();
        Assert.Equal(8, Ores.Length);
        Assert.Equal(Ores, AsteroidFieldLayout.Ores);
        Assert.Equal(8, AsteroidFieldLayout.GiantRuleIds.Length);
        foreach (string ore in Ores)
        {
            string path = Path.Combine(root, "mod", "doodads", "giants", "doodad_giant_" + ore + ".rules");
            Assert.True(File.Exists(path), "missing " + path);
            string text = File.ReadAllText(path);
            Assert.Matches(new Regex(@"^\s*ID\s*=\s*globalwar\.giant_" + ore + @"\s*$", RegexOptions.Multiline), text);
            Assert.Matches(new Regex(@"Type\s*=\s*GeneratedShip\b"), text);
            Assert.Matches(new Regex(@"DescriptionKey\s*=\s*""Doodads/Asteroid" + DescriptionOre[ore] + @"_XXL"""), text);
            Assert.Matches(new Regex(@"CategoryKey\s*=\s*""Doodads/Asteroids"""), text);
            Assert.Matches(new Regex(@"Tags\s*=\s*\[\s*asteroid\s*\]"), text);
            Assert.Matches(new Regex(@"SpawnRadius\s*=\s*792\b"), text);
            Assert.Matches(new Regex(@"ShipRulesID\s*=\s*""globalwar\.giant_asteroid"""), text);
            Assert.Matches(new Regex(@"MinParts\s*=\s*1600\b"), text);
            Assert.Matches(new Regex(@"MaxParts\s*=\s*3200\b"), text);
            Assert.Matches(new Regex(@"Type\s*=\s*AsteroidDepositsStage\b"), text);
            foreach (string size in new[] { "1x", "2x", "3x" })
            {
                Assert.Matches(new Regex(@"cosmoteer\.deposit_" + ore + "_" + size + @"\b"), text);
            }
            Assert.Matches(new Regex(@"MinPartsFraction\s*=\s*0\.125\s*\*\s*\(&<\./Data/resources/" + ore + "/" + ore + @"\.rules>/AsteroidDensity\)"), text);
            Assert.Matches(new Regex(@"MaxPartsFraction\s*=\s*0\.25\s*\*\s*\(&<\./Data/resources/" + ore + "/" + ore + @"\.rules>/AsteroidDensity\)"), text);
            Assert.Matches(new Regex(@"Conversions\s*=\s*&<\./Data/doodads/asteroids/hard_conversions\.rules>/Conversions"), text);
            Assert.DoesNotContain("cosmoteer.megaroid", text);
            Assert.DoesNotContain("cosmoteer.asteroid_", text);
            Assert.DoesNotMatch(new Regex(@"^\s*Icon\s*$", RegexOptions.Multiline), text);
            // 7.4 fix: giant doodads stay out of the Creative-mode Doodads toolbox (no icon/creative use).
            Assert.Matches(new Regex(@"^\s*HideInCreativeMode\s*=\s*true\b", RegexOptions.Multiline), text);
        }
        Assert.Equal(792f, AsteroidFieldLayout.GiantSpawnRadiusMeters);
        string sample = File.ReadAllText(Path.Combine(root, "mod", "doodads", "giants", "doodad_giant_iron.rules"));
        Assert.Matches(new Regex(@"SpawnRadius\s*=\s*792\b"), sample);
    }

    [Fact]
    public void ModRules_RegisterGiantShipAndAllDoodads()
    {
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        Assert.Matches(new Regex(@"Action\s*=\s*AddMany\s+AddTo\s*=\s*""<cosmoteer\.rules>/Ships""\s+ManyToAdd\s*\[\s*&<ships/giant_asteroid/giant_asteroid\.rules>/GiantAsteroid\s*\]", RegexOptions.Singleline), rules);
        Match doodadsBlock = Regex.Match(rules, @"Action\s*=\s*AddMany\s+AddTo\s*=\s*""<doodads/doodads\.rules>/Doodads""\s+ManyToAdd\s*\[(.*?)\]", RegexOptions.Singleline);
        Assert.True(doodadsBlock.Success, "Doodads AddMany block not found");
        string block = doodadsBlock.Groups[1].Value;
        foreach (string ore in Ores)
        {
            Assert.Matches(new Regex(@"&<doodads/giants/doodad_giant_" + ore + @"\.rules>"), block);
        }
        // Exactly 8 giant doodad entries inside the Doodads AddMany block (and none elsewhere).
        Assert.Equal(8, Regex.Matches(block, @"&<doodads/giants/doodad_giant_[a-z]+\.rules>").Count);
        Assert.Equal(8, Regex.Matches(rules, @"&<doodads/giants/doodad_giant_[a-z]+\.rules>").Count);
    }
}
