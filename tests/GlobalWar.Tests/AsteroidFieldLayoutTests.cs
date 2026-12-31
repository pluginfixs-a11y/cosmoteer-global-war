using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class AsteroidFieldLayoutTests
{
    private const ulong Seed = 5287687102695221974UL;
    private const float WorldRadius = 425_000f;

    private static WorldModel World(ulong seed = Seed) => WorldGenerator.Generate(seed, WorldRadius);

    [Fact]
    public void Generate_SameSeedAndField_IsDeterministic()
    {
        AsteroidFieldRecord field = World().AsteroidFields[0];
        List<AsteroidRockSpec> a = AsteroidFieldLayout.Generate(Seed, field);
        List<AsteroidRockSpec> b = AsteroidFieldLayout.Generate(Seed, field);
        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Index, b[i].Index);
            Assert.Equal(a[i].OffsetX, b[i].OffsetX);
            Assert.Equal(a[i].OffsetY, b[i].OffsetY);
            Assert.Equal(a[i].RotationRadians, b[i].RotationRadians);
            Assert.Equal(a[i].Kind, b[i].Kind);
            Assert.Equal(a[i].RuleId, b[i].RuleId);
            Assert.Equal(a[i].IsOre, b[i].IsOre);
            Assert.Equal(a[i].SpawnRadiusMeters, b[i].SpawnRadiusMeters);
            Assert.Equal(a[i].OreName, b[i].OreName);
            Assert.Equal(a[i].IsGiant, b[i].IsGiant);
        }
    }

    [Fact]
    public void Generate_DifferentWorldSeeds_Differ()
    {
        WorldModel worldA = WorldGenerator.Generate(1UL, WorldRadius);
        WorldModel worldB = WorldGenerator.Generate(2UL, WorldRadius);
        AsteroidFieldRecord fieldA = worldA.AsteroidFields[0];
        AsteroidFieldRecord fieldB = worldB.AsteroidFields[0];
        Assert.NotEqual(
            string.Join(";", AsteroidFieldLayout.Generate(1UL, fieldA).Select(r => r.OffsetX.ToString("R"))),
            string.Join(";", AsteroidFieldLayout.Generate(2UL, fieldB).Select(r => r.OffsetX.ToString("R"))));
    }

    [Fact]
    public void RockCount_NewFieldsAt425k_Are250Plus()
    {
        foreach (ulong seed in new[] { Seed, 1UL, 777UL })
        {
            WorldModel world = World(seed);
            Assert.Equal(34, world.AsteroidFields.Count);
            foreach (AsteroidFieldRecord field in world.AsteroidFields)
            {
                Assert.InRange(field.RadiusMeters, 4250f, 5100f);
                int count = AsteroidFieldLayout.RockCount(field);
                Assert.InRange(count, 253, 364);
            }
        }
    }

    [Fact]
    public void RockCount_OldSmallField_GetsFewerRocks()
    {
        var oldField = new AsteroidFieldRecord { Id = 1000, RadiusMeters = 1000f, DepositsHint = "iron" };
        int count = AsteroidFieldLayout.RockCount(oldField);
        Assert.Equal(14, count);
        List<AsteroidRockSpec> rocks = AsteroidFieldLayout.Generate(Seed, oldField);
        Assert.True(rocks.Count(r => !r.IsGiant) >= 8);
        Assert.True(rocks.Count(r => !r.IsGiant) < 250);
        var huge = new AsteroidFieldRecord { Id = 1001, RadiusMeters = 50_000f, DepositsHint = "iron" };
        Assert.Equal(AsteroidFieldLayout.MaxRockCount, AsteroidFieldLayout.RockCount(huge));
        var tiny = new AsteroidFieldRecord { Id = 1002, RadiusMeters = 10f, DepositsHint = "iron" };
        Assert.Equal(AsteroidFieldLayout.MinRockCount, AsteroidFieldLayout.RockCount(tiny));
    }

    [Fact]
    public void Rocks_StayInsideField_NoDuplicateIndices_SpacingRespected()
    {
        foreach (AsteroidFieldRecord field in World().AsteroidFields)
        {
            List<AsteroidRockSpec> rocks = AsteroidFieldLayout.Generate(Seed, field);
            // All pairs (regular and giant) must respect rock-rock spacing: giants are part of the same layout.
            var regular = rocks;
            var seen = new HashSet<int>();
            foreach (AsteroidRockSpec rock in rocks)
            {
                Assert.True(seen.Add(rock.Index), "duplicate index " + rock.Index);
                double rNorm = Math.Sqrt((double)rock.OffsetX * rock.OffsetX + (double)rock.OffsetY * rock.OffsetY) / field.RadiusMeters;
                Assert.True(rNorm <= 1.0 + 1e-4, "rock outside field rNorm=" + rNorm);
            }
            for (int i = 0; i < regular.Count; i++)
            {
                for (int j = i + 1; j < regular.Count; j++)
                {
                    AsteroidRockSpec a = regular[i];
                    AsteroidRockSpec b = regular[j];
                    double dx = a.OffsetX - b.OffsetX;
                    double dy = a.OffsetY - b.OffsetY;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double min = a.SpawnRadiusMeters + b.SpawnRadiusMeters + 3.5;
                    Assert.True(dist >= min, "field " + field.Id + " rocks " + a.Index + "/" + b.Index + " dist=" + dist + " min=" + min);
                }
            }
        }
    }

    [Fact]
    public void OreQuota_AtLeastHalfOreWithFieldDeposits()
    {
        foreach (AsteroidFieldRecord field in World().AsteroidFields)
        {
            List<AsteroidRockSpec> regular = AsteroidFieldLayout.Generate(Seed, field).Where(r => !r.IsGiant).ToList();
            int ore = regular.Count(r => r.IsOre);
            int expectedQuota = (int)Math.Ceiling(0.5 * regular.Count);
            Assert.True(ore >= expectedQuota, "field " + field.Id + " ore=" + ore + " quota=" + expectedQuota);
            foreach (AsteroidRockSpec rock in regular)
            {
                string size = rock.Kind == AsteroidRockKind.Small ? "s" : rock.Kind == AsteroidRockKind.Medium ? "m" : "l";
                if (rock.IsOre)
                {
                    Assert.Equal(field.DepositsHint, rock.OreName);
                    Assert.Equal("cosmoteer.asteroid_" + field.DepositsHint + "_" + size, rock.RuleId);
                }
                else
                {
                    Assert.Equal("", rock.OreName);
                    Assert.Equal("cosmoteer.asteroid_" + size, rock.RuleId);
                }
            }
        }
    }

    [Fact]
    public void OuterBand_AllSmall_QuotaAndPerFieldShare()
    {
        foreach (AsteroidFieldRecord field in World().AsteroidFields)
        {
            List<AsteroidRockSpec> regular = AsteroidFieldLayout.Generate(Seed, field).Where(r => !r.IsGiant).ToList();
            int outerCount = (int)Math.Floor(AsteroidFieldLayout.OuterShare * regular.Count);
            int outer = 0;
            foreach (AsteroidRockSpec rock in regular)
            {
                double rNorm = Math.Sqrt((double)rock.OffsetX * rock.OffsetX + (double)rock.OffsetY * rock.OffsetY) / field.RadiusMeters;
                if (rNorm > 0.88)
                {
                    outer++;
                    Assert.Equal(AsteroidRockKind.Small, rock.Kind);
                }
                if (rock.Kind == AsteroidRockKind.Large)
                {
                    Assert.True(rNorm <= 0.55 + 1e-4, "Large rock outside inner band rNorm=" + rNorm);
                }
            }
            Assert.True(outer <= outerCount, "field " + field.Id + " outer=" + outer + " quota=" + outerCount);
            Assert.True(outer <= 0.05 * regular.Count + 1);
        }
    }

    [Fact]
    public void AggregateDensityAndTypes_FallOffTowardsEdge()
    {
        var counts = new double[3];
        var areas = new double[3];
        var weightSum = new double[3];
        int total = 0;
        int outerTotal = 0;
        foreach (AsteroidFieldRecord field in World().AsteroidFields)
        {
            List<AsteroidRockSpec> regular = AsteroidFieldLayout.Generate(Seed, field).Where(r => !r.IsGiant).ToList();
            double r = field.RadiusMeters;
            areas[0] += 0.55 * 0.55;
            areas[1] += 0.88 * 0.88 - 0.55 * 0.55;
            areas[2] += 1.0 - 0.88 * 0.88;
            foreach (AsteroidRockSpec rock in regular)
            {
                double rNorm = Math.Sqrt((double)rock.OffsetX * rock.OffsetX + (double)rock.OffsetY * rock.OffsetY) / r;
                int zone = rNorm <= 0.55 ? 0 : rNorm <= 0.88 ? 1 : 2;
                counts[zone]++;
                weightSum[zone] += rock.Kind == AsteroidRockKind.Small ? 1 : rock.Kind == AsteroidRockKind.Medium ? 2 : 3;
                total++;
                if (zone == 2) outerTotal++;
            }
        }
        Assert.True(total > 34 * 250);
        double outerShare = (double)outerTotal / total;
        Assert.True(outerShare <= 0.055, "outer share=" + outerShare);
        double[] density = { counts[0] / areas[0], counts[1] / areas[1], counts[2] / areas[2] };
        Assert.True(density[0] >= 1.3 * density[1], "inner density=" + density[0] + " mid=" + density[1]);
        Assert.True(density[1] >= 2.0 * density[2], "mid density=" + density[1] + " outer=" + density[2]);
        double[] weight = { weightSum[0] / counts[0], weightSum[1] / counts[1], weightSum[2] / counts[2] };
        Assert.True(weight[0] > weight[1], "inner weight=" + weight[0] + " mid=" + weight[1]);
        Assert.True(weight[1] > weight[2], "mid weight=" + weight[1] + " outer=" + weight[2]);
        Assert.Equal(1.0, weight[2]);
    }

    [Fact]
    public void GiantSlots_OneOreGiantNearCenterWithSpawnRadius()
    {
        foreach (AsteroidFieldRecord field in World().AsteroidFields)
        {
            List<AsteroidRockSpec> giants = AsteroidFieldLayout.Generate(Seed, field).Where(r => r.IsGiant).ToList();
            Assert.Single(giants);
            AsteroidRockSpec giant = giants[0];
            Assert.Equal(AsteroidRockKind.Giant, giant.Kind);
            Assert.True(giant.IsGiant);
            Assert.True(giant.IsOre);
            Assert.Equal(field.DepositsHint, giant.OreName);
            Assert.Equal("globalwar.giant_" + field.DepositsHint, giant.RuleId);
            Assert.Equal(AsteroidFieldLayout.GiantSpawnRadiusMeters, giant.SpawnRadiusMeters);
            double offset = Math.Sqrt((double)giant.OffsetX * giant.OffsetX + (double)giant.OffsetY * giant.OffsetY);
            Assert.InRange(offset, 0.0, 0.08 * field.RadiusMeters + 1e-3);
            Assert.True(offset + giant.SpawnRadiusMeters <= field.RadiusMeters + 1e-3,
                "giant outside field: offset=" + offset + " radius=" + giant.SpawnRadiusMeters + " field=" + field.RadiusMeters);
        }
    }

    [Theory]
    [InlineData(100_000f)]
    [InlineData(150_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void Giant_EveryNewFieldHasOneOreGiantInsideField(float radius)
    {
        for (ulong s = 0; s < 4; s++)
        {
            ulong seed = 7_300_000UL + s * 977UL + (ulong)radius;
            WorldModel world = WorldGenerator.Generate(seed, radius);
            Assert.Equal(34, world.AsteroidFields.Count);
            foreach (AsteroidFieldRecord field in world.AsteroidFields)
            {
                Assert.True(AsteroidFieldLayout.GiantFitsField(field));
                List<AsteroidRockSpec> layout = AsteroidFieldLayout.Generate(seed, field);
                List<AsteroidRockSpec> giants = layout.Where(r => r.IsGiant).ToList();
                Assert.Single(giants);
                AsteroidRockSpec giant = giants[0];
                Assert.Equal(AsteroidFieldLayout.GiantRuleIdFor(field.DepositsHint), giant.RuleId);
                Assert.Equal("globalwar.giant_" + field.DepositsHint, giant.RuleId);
                Assert.Equal(field.DepositsHint, giant.OreName);
                Assert.True(giant.IsOre);
                Assert.Equal(AsteroidFieldLayout.GiantSpawnRadiusMeters, giant.SpawnRadiusMeters);
                double offset = Math.Sqrt((double)giant.OffsetX * giant.OffsetX + (double)giant.OffsetY * giant.OffsetY);
                Assert.True(offset <= 0.08 * field.RadiusMeters + 1e-3);
                Assert.True(offset + giant.SpawnRadiusMeters <= field.RadiusMeters + 1e-3,
                    "giant outside field radius=" + radius + " field=" + field.RadiusMeters + " offset=" + offset);
                // Indices are unique and contiguous 0..Count-1.
                for (int i = 0; i < layout.Count; i++)
                {
                    Assert.Equal(i, layout[i].Index);
                }
            }
        }
    }

    [Fact]
    public void Giant_ThresholdAndOffsets()
    {
        Assert.Equal(792f, AsteroidFieldLayout.GiantSpawnRadiusMeters);
        Assert.Equal(892f, AsteroidFieldLayout.GiantSpawnRadiusMeters + AsteroidFieldLayout.GiantFitMarginMeters);
        var fit = new AsteroidFieldRecord { Id = 1, RadiusMeters = 892f };
        var tooSmall = new AsteroidFieldRecord { Id = 2, RadiusMeters = 891f };
        Assert.True(AsteroidFieldLayout.GiantFitsField(fit));
        Assert.False(AsteroidFieldLayout.GiantFitsField(tooSmall));
        var field1000 = new AsteroidFieldRecord { Id = 3, RadiusMeters = 1000f };
        Assert.True(AsteroidFieldLayout.GiantFitsField(field1000));
        float maxOffset = AsteroidFieldLayout.GiantMaxOffset(field1000);
        Assert.Equal(80f, maxOffset, 3);
        Assert.True(maxOffset + AsteroidFieldLayout.GiantSpawnRadiusMeters <= field1000.RadiusMeters);
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.GiantFitsField(null!));
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.GiantMaxOffset(null!));
    }

    [Fact]
    public void Giant_LegacySmallFields_OnlyWhenBodyFits()
    {
        var oldField = new AsteroidFieldRecord { Id = 1000, RadiusMeters = 1000f, DepositsHint = "iron" };
        List<AsteroidRockSpec> oldLayout = AsteroidFieldLayout.Generate(Seed, oldField);
        Assert.Single(oldLayout, r => r.IsGiant);
        foreach (AsteroidFieldRecord tiny in new[]
        {
            new AsteroidFieldRecord { Id = 1001, RadiusMeters = 10f, DepositsHint = "iron" },
            new AsteroidFieldRecord { Id = 1002, RadiusMeters = 200f, DepositsHint = "copper" },
            new AsteroidFieldRecord { Id = 1003, RadiusMeters = 400f, DepositsHint = "carbon" },
        })
        {
            List<AsteroidRockSpec> layout = AsteroidFieldLayout.Generate(Seed, tiny);
            Assert.DoesNotContain(layout, r => r.IsGiant);
            Assert.True(layout.Count(r => !r.IsGiant) >= 1);
            Assert.All(layout.Where(r => !r.IsGiant), r =>
            {
                Assert.StartsWith("cosmoteer.asteroid_", r.RuleId);
                Assert.Equal(AsteroidFieldLayout.RegularShipRulesId, AsteroidFieldLayout.ShipRulesIdFor(r));
            });
        }
    }

    [Fact]
    public void MatchesSavedRock_ChecksShipRulesAndTolerance()
    {
        AsteroidFieldRecord field = World().AsteroidFields[0];
        AsteroidRockSpec giant = AsteroidFieldLayout.Generate(Seed, field).First(r => r.IsGiant);
        AsteroidRockSpec regular = AsteroidFieldLayout.Generate(Seed, field).First(r => !r.IsGiant);
        var layoutPos = new WorldVector2(field.Position.X + giant.OffsetX, field.Position.Y + giant.OffsetY);
        var near = new WorldVector2(layoutPos.X + 9f, layoutPos.Y);
        var far = new WorldVector2(layoutPos.X + 11f, layoutPos.Y);
        Assert.True(AsteroidFieldLayout.MatchesSavedRock(giant, "globalwar.giant_asteroid", near, layoutPos, 10f));
        Assert.False(AsteroidFieldLayout.MatchesSavedRock(giant, "cosmoteer.megaroid", layoutPos, layoutPos, 10f));
        Assert.False(AsteroidFieldLayout.MatchesSavedRock(giant, "cosmoteer.asteroid", layoutPos, layoutPos, 10f));
        Assert.False(AsteroidFieldLayout.MatchesSavedRock(giant, "globalwar.giant_asteroid", far, layoutPos, 10f));
        var regularPos = new WorldVector2(field.Position.X + regular.OffsetX, field.Position.Y + regular.OffsetY);
        Assert.True(AsteroidFieldLayout.MatchesSavedRock(regular, "cosmoteer.asteroid", regularPos, regularPos, 10f));
        Assert.False(AsteroidFieldLayout.MatchesSavedRock(regular, "globalwar.giant_asteroid", regularPos, regularPos, 10f));
        Assert.Equal("globalwar.giant_iron", AsteroidFieldLayout.GiantRuleIdFor("iron"));
        Assert.Equal("globalwar.giant_iron", AsteroidFieldLayout.GiantRuleIdFor("unknown"));
        Assert.Equal("globalwar.giant_iron", AsteroidFieldLayout.GiantRuleIdFor(""));
        Assert.Equal(8, AsteroidFieldLayout.GiantRuleIds.Length);
        Assert.All(AsteroidFieldLayout.GiantRuleIds, id => Assert.StartsWith("globalwar.giant_", id));
    }

    [Fact]
    public void RotationRadians_AreInRange()
    {
        AsteroidFieldRecord field = World().AsteroidFields[0];
        foreach (AsteroidRockSpec rock in AsteroidFieldLayout.Generate(Seed, field))
        {
            Assert.InRange(rock.RotationRadians, 0f, MathF.PI * 2f);
        }
    }

    [Fact]
    public void Tag_RoundTripAndRejectsGarbage()
    {
        Assert.Equal("globalwar.rock.1000.17", AsteroidFieldLayout.TagFor(1000, 17));
        Assert.Equal("globalwar.rockv.3", AsteroidFieldLayout.LayoutVersionTag);
        Assert.StartsWith(AsteroidFieldLayout.LayoutVersionTagPrefix, AsteroidFieldLayout.LayoutVersionTag);
        Assert.True(AsteroidFieldLayout.TryParseTag("globalwar.rock.1000.17", out int fieldId, out int index));
        Assert.Equal(1000, fieldId);
        Assert.Equal(17, index);
        foreach (string? bad in new[] { null, "", "globalwar.rock.", "globalwar.rock.1000", "globalwar.rock.1000.", "globalwar.rock.a.1", "globalwar.rock.1000.-1", "globalwar.rock.0.1", "other.1000.1", "globalwar.rock.1000.1.2", "globalwar.rock.01000.1" })
        {
            Assert.False(AsteroidFieldLayout.TryParseTag(bad, out _, out _), "accepted: " + bad);
        }
    }

    [Fact]
    public void FindNearbyRock_ResolvesFieldAndIndex_WithinToleranceOnly()
    {
        WorldModel world = World();
        AsteroidFieldRecord field = world.AsteroidFields[0];
        AsteroidRockSpec target = AsteroidFieldLayout.Generate(Seed, field).First(r => !r.IsGiant);
        var pos = new WorldVector2(field.Position.X + target.OffsetX + 0.4f, field.Position.Y + target.OffsetY - 0.3f);
        Assert.True(AsteroidFieldLayout.TryFindNearbyRock(Seed, world.AsteroidFields, pos, 1f, out int foundField, out int foundIndex, out AsteroidRockSpec? found));
        Assert.Equal(field.Id, foundField);
        Assert.Equal(target.Index, foundIndex);
        Assert.Equal(target.RuleId, found!.RuleId);
        Assert.False(AsteroidFieldLayout.TryFindNearbyRock(Seed, world.AsteroidFields, new WorldVector2(0f, 0f), 1f, out _, out _, out _));
        // Full-world uniqueness: every regular rock resolves to a distinct (fieldId, index).
        var pairs = new HashSet<(int, int)>();
        foreach (AsteroidFieldRecord f in world.AsteroidFields)
        {
            foreach (AsteroidRockSpec rock in AsteroidFieldLayout.Generate(Seed, f))
            {
                if (rock.IsGiant) continue;
                var p = new WorldVector2(f.Position.X + rock.OffsetX, f.Position.Y + rock.OffsetY);
                Assert.True(AsteroidFieldLayout.TryFindNearbyRock(Seed, world.AsteroidFields, p, 0.5f, out int ff, out int fi, out AsteroidRockSpec? fr));
                Assert.Equal(f.Id, ff);
                Assert.Equal(rock.Index, fi);
                Assert.Equal(rock.RuleId, fr!.RuleId);
                Assert.True(pairs.Add((ff, fi)));
            }
        }
    }

    [Fact]
    public void TryMatchTaggedRock_ChecksFieldIndexAndTolerance()
    {
        WorldModel world = World();
        AsteroidFieldRecord field = world.AsteroidFields.First(f => f.Position.Length > 100_000f);
        AsteroidRockSpec target = AsteroidFieldLayout.Generate(Seed, field).First(r => !r.IsGiant && r.Kind == AsteroidRockKind.Medium);
        var layoutPos = new WorldVector2(field.Position.X + target.OffsetX, field.Position.Y + target.OffsetY);
        Assert.True(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id, target.Index, layoutPos, 500f, out AsteroidRockSpec? matched));
        Assert.Equal(target.Index, matched!.Index);
        var shifted = new WorldVector2(layoutPos.X + 400f, layoutPos.Y);
        Assert.True(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id, target.Index, shifted, 500f, out _));
        Assert.False(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id, target.Index, new WorldVector2(layoutPos.X + 600f, layoutPos.Y), 500f, out _));
        Assert.False(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id + 999, target.Index, layoutPos, 500f, out _));
        Assert.False(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id, 9999, layoutPos, 500f, out _));
        // Giant slots participate in layout matching (materialization in LOD remains stage 7.6).
        AsteroidRockSpec giant = AsteroidFieldLayout.Generate(Seed, field).First(r => r.IsGiant);
        var giantPos = new WorldVector2(field.Position.X + giant.OffsetX, field.Position.Y + giant.OffsetY);
        Assert.True(AsteroidFieldLayout.TryMatchTaggedRock(Seed, world.AsteroidFields, field.Id, giant.Index, giantPos, 500f, out AsteroidRockSpec? giantMatched));
        Assert.True(giantMatched!.IsGiant);
        Assert.Equal(792f, AsteroidFieldLayout.GiantSpawnRadiusMeters);
        Assert.Equal("globalwar.giant_" + field.DepositsHint, giantMatched.RuleId);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.RockCount(null!));
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.Generate(1UL, null!));
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.TryFindNearbyRock(1UL, null!, new WorldVector2(0f, 0f), 1f, out _, out _, out _));
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.TryMatchTaggedRock(1UL, null!, 1000, 0, new WorldVector2(0f, 0f), 1f, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsteroidFieldLayout.TryFindNearbyRock(1UL, new List<AsteroidFieldRecord>(), new WorldVector2(0f, 0f), -1f, out _, out _, out _));
        var invalid = new AsteroidFieldRecord { Id = 1000, RadiusMeters = -5f };
        Assert.Throws<ArgumentOutOfRangeException>(() => AsteroidFieldLayout.RockCount(invalid));
    }

    [Fact]
    public void LodSlotBudget_GiantWeighsEightSlots_DeferredWhenNoRoom()
    {
        WorldModel world = World();
        AsteroidFieldRecord field = world.AsteroidFields[0];
        List<AsteroidRockSpec> layout = AsteroidFieldLayout.Generate(Seed, field);
        AsteroidRockSpec giant = layout.First(r => r.IsGiant);
        AsteroidRockSpec regular = layout.First(r => !r.IsGiant);
        Assert.Equal(80, AsteroidLodRules.ActiveRockSlots);
        Assert.Equal(8, AsteroidLodRules.GiantSlotWeight);
        Assert.Equal(8, AsteroidLodRules.SlotWeight(giant));
        Assert.Equal(1, AsteroidLodRules.SlotWeight(regular));
        Assert.Equal(0, AsteroidLodRules.RemainingSlots(AsteroidLodRules.ActiveRockSlots));
        Assert.Equal(8, AsteroidLodRules.RemainingSlots(72));
        Assert.Equal(AsteroidLodRules.ActiveRockSlots, AsteroidLodRules.RemainingSlots(-10));
        Assert.True(AsteroidLodRules.CanFit(72, giant));
        Assert.False(AsteroidLodRules.CanFit(73, giant));
        Assert.True(AsteroidLodRules.CanFit(79, regular));
        Assert.False(AsteroidLodRules.CanFit(80, regular));
    }

    [Fact]
    public void LodSpawnBatchAndLeadRadius_ScaleWithAnchorSpeed()
    {
        Assert.Equal(1, AsteroidLodRules.BatchMultiplier(0f));
        Assert.Equal(1, AsteroidLodRules.BatchMultiplier(300f));
        Assert.Equal(2, AsteroidLodRules.BatchMultiplier(300.1f));
        Assert.Equal(2, AsteroidLodRules.BatchMultiplier(600f));
        Assert.Equal(4, AsteroidLodRules.BatchMultiplier(600.1f));
        Assert.Equal(4, AsteroidLodRules.SpawnBatchSlots(0f, 4, 80));
        Assert.Equal(8, AsteroidLodRules.SpawnBatchSlots(301f, 4, 80));
        Assert.Equal(16, AsteroidLodRules.SpawnBatchSlots(601f, 4, 80));
        Assert.Equal(3, AsteroidLodRules.SpawnBatchSlots(0f, 4, 3));
        Assert.Equal(5, AsteroidLodRules.SpawnBatchSlots(601f, 4, 5));
        Assert.Equal(0, AsteroidLodRules.SpawnBatchSlots(0f, 4, 0));
        Assert.Equal(0, AsteroidLodRules.SpawnBatchSlots(0f, 0, 80));
        Assert.Equal(2500f, AsteroidLodRules.LeadRadiusMeters(0f, 2500f));
        Assert.Equal(2550f, AsteroidLodRules.LeadRadiusMeters(100f, 2500f));
        Assert.Equal(5000f, AsteroidLodRules.LeadRadiusMeters(5000f, 2500f));
        Assert.Equal(5000f, AsteroidLodRules.LeadRadiusMeters(10000f, 2500f));
        Assert.Equal(2500f, AsteroidLodRules.LeadRadiusMeters(-50f, 2500f));
    }

    [Fact]
    public void LodRockSeed_IsDeterministicAndIndependentPerRock()
    {
        ulong a = AsteroidLodRules.RockSeed(Seed, 1000, 3);
        Assert.Equal(a, AsteroidLodRules.RockSeed(Seed, 1000, 3));
        Assert.NotEqual(a, AsteroidLodRules.RockSeed(Seed, 1000, 4));
        Assert.NotEqual(a, AsteroidLodRules.RockSeed(Seed, 1001, 3));
        Assert.NotEqual(a, AsteroidLodRules.RockSeed(Seed + 1, 1000, 3));
    }

    [Fact]
    public void FallbackPlan_UsesFirstRegularLayoutRocks_NoGiants()
    {
        WorldModel world = World();
        List<(int FieldId, AsteroidRockSpec Spec)> plan = AsteroidLodRules.PlanFallbackRocks(Seed, world.AsteroidFields, 3, 150);
        Assert.Equal(world.AsteroidFields.Count * 3, plan.Count);
        foreach (AsteroidFieldRecord field in world.AsteroidFields)
        {
            List<AsteroidRockSpec> expected = AsteroidFieldLayout.Generate(Seed, field).Where(r => !r.IsGiant).Take(3).ToList();
            List<AsteroidRockSpec> actual = plan.Where(p => p.FieldId == field.Id).Select(p => p.Spec).ToList();
            Assert.Equal(3, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.False(actual[i].IsGiant);
                Assert.Equal(expected[i].Index, actual[i].Index);
                Assert.Equal(expected[i].RuleId, actual[i].RuleId);
                Assert.Equal(expected[i].OreName, actual[i].OreName);
            }
            foreach (AsteroidRockSpec spec in actual)
            {
                string tag = AsteroidFieldLayout.TagFor(field.Id, spec.Index);
                Assert.True(AsteroidFieldLayout.TryParseTag(tag, out int tf, out int tr));
                Assert.Equal(field.Id, tf);
                Assert.Equal(spec.Index, tr);
            }
        }
        List<(int FieldId, AsteroidRockSpec Spec)> capped = AsteroidLodRules.PlanFallbackRocks(Seed, world.AsteroidFields, 3, 2);
        Assert.Equal(2, capped.Count);
        Assert.Equal(plan[0].FieldId, capped[0].FieldId);
        Assert.Equal(plan[0].Spec.Index, capped[0].Spec.Index);
        Assert.Equal(plan[1].Spec.Index, capped[1].Spec.Index);
        Assert.Empty(AsteroidLodRules.PlanFallbackRocks(Seed, world.AsteroidFields, 0, 10));
        Assert.Throws<ArgumentNullException>(() => AsteroidLodRules.PlanFallbackRocks(Seed, null!, 3, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsteroidLodRules.PlanFallbackRocks(Seed, world.AsteroidFields, -1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsteroidLodRules.PlanFallbackRocks(Seed, world.AsteroidFields, 3, -1));
    }

    [Fact]
    public void TryMatchTaggedRock_CachedLayoutOverload_MatchesGiantsAndRegular()
    {
        WorldModel world = World();
        AsteroidFieldRecord field = world.AsteroidFields.First(f => f.Position.Length > 100_000f);
        List<AsteroidRockSpec> layout = AsteroidFieldLayout.Generate(Seed, field);
        foreach (AsteroidRockSpec target in new[] { layout.First(r => r.IsGiant), layout.First(r => !r.IsGiant) })
        {
            var layoutPos = new WorldVector2(field.Position.X + target.OffsetX, field.Position.Y + target.OffsetY);
            Assert.True(AsteroidFieldLayout.TryMatchTaggedRock(layout, field, target.Index, layoutPos, 500f, out AsteroidRockSpec? matched));
            Assert.Equal(target.Index, matched!.Index);
            Assert.Equal(target.IsGiant, matched.IsGiant);
            var shifted = new WorldVector2(layoutPos.X + 400f, layoutPos.Y);
            Assert.True(AsteroidFieldLayout.TryMatchTaggedRock(layout, field, target.Index, shifted, 500f, out _));
            var tooFar = new WorldVector2(layoutPos.X + 600f, layoutPos.Y);
            Assert.False(AsteroidFieldLayout.TryMatchTaggedRock(layout, field, target.Index, tooFar, 500f, out _));
            Assert.False(AsteroidFieldLayout.TryMatchTaggedRock(layout, field, 9999, layoutPos, 500f, out _));
        }
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.TryMatchTaggedRock(null!, field, 0, new WorldVector2(0f, 0f), 1f, out _));
        Assert.Throws<ArgumentNullException>(() => AsteroidFieldLayout.TryMatchTaggedRock(layout, null!, 0, new WorldVector2(0f, 0f), 1f, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => AsteroidFieldLayout.TryMatchTaggedRock(layout, field, 0, new WorldVector2(0f, 0f), -1f, out _));
    }
}
