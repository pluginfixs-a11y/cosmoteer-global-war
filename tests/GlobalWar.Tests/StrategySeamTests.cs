using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GlobalWar.Core.Combat;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>Bughunt 7.1-7.3 seams: start positions vs giant/sun/fields, layout determinism, sun-heat rays.</summary>
public class StrategySeamTests
{
    [Theory]
    [InlineData(100_000f)]
    [InlineData(300_000f)]
    [InlineData(425_000f)]
    [InlineData(600_000f)]
    public void FleetStartPositions_ClearOfGiantAndSun(float radius)
    {
        foreach (ulong seed in new[] { 123456789UL, 20261226UL, 42UL })
        {
            WorldModel world = WorldGenerator.Generate(seed, radius);
            StrategyState state = StrategyInitializer.Create(seed, radius, world);
            float maxR = radius * StrategyInitializer.MaxPositionFraction;
            Assert.NotEmpty(state.Fleets);

            foreach (FleetRecord fleet in state.Fleets)
            {
                WorldVector2 pos = fleet.Position;
                float len = pos.Length;
                Assert.True(float.IsFinite(len), "non-finite fleet position");
                Assert.True(len >= WorldGenerator.SunSafeRadiusMeters - 0.5f, "fleet F" + fleet.Id + " inside sun-safe radius: " + len);
                Assert.True(len <= maxR + 0.5f, "fleet F" + fleet.Id + " outside maxR: " + len + " > " + maxR);
                if (fleet.FactionId == StrategyFactions.Pirates)
                {
                    // Pirate fleets live inside fields, but must keep clear of the giant-asteroid slot.
                    AsteroidFieldRecord field = world.AsteroidFields.OrderBy(f => f.Position.DistanceSquaredTo(pos)).First();
                    float minDist = MathF.Max(2000f, AsteroidFieldLayout.GiantMaxOffset(field) + AsteroidFieldLayout.GiantSpawnRadiusMeters + 1600f);
                    float dist = field.Position.DistanceTo(pos);
                    Assert.True(dist >= minDist - 1f, "pirate fleet F" + fleet.Id + " too close to giant slot: " + dist + " < " + minDist);
                }
                else
                {
                    // Coalition fleets never start inside a rock field (which hosts the giant) or a body.
                    foreach (AsteroidFieldRecord field in world.AsteroidFields)
                    {
                        float dist = field.Position.DistanceTo(pos);
                        Assert.True(dist >= field.RadiusMeters + 1500f - 1f,
                            "coalition fleet F" + fleet.Id + " inside field " + field.Id + ": " + dist + " < " + (field.RadiusMeters + 1500f));
                    }
                    foreach (CelestialBody body in world.CelestialBodies)
                    {
                        float dist = body.Position.DistanceTo(pos);
                        Assert.True(dist >= body.RadiusMeters + 1500f - 1f,
                            "coalition fleet F" + fleet.Id + " inside body " + body.Id + ": " + dist);
                    }
                }
            }

            foreach (ConvoyRecord convoy in state.Convoys)
            {
                WorldVector2 pos = convoy.Position;
                float len = pos.Length;
                Assert.True(float.IsFinite(len), "non-finite convoy position");
                Assert.True(len >= WorldGenerator.SunSafeRadiusMeters - 0.5f, "convoy C" + convoy.Id + " inside sun-safe radius: " + len);
                Assert.True(len <= maxR + 0.5f, "convoy C" + convoy.Id + " outside maxR");
                // Convoys starting at a station inherit the station's (already validated) clearance;
                // the home convoy and any free-start convoy must be in open space.
                bool atStation = false;
                foreach (StationRecord station in state.Stations)
                {
                    if (station.Position.DistanceSquaredTo(pos) < 1f) { atStation = true; break; }
                }
                if (atStation) continue;
                foreach (AsteroidFieldRecord field in world.AsteroidFields)
                {
                    float dist = field.Position.DistanceTo(pos);
                    Assert.True(dist >= field.RadiusMeters + 1500f - 1f, "convoy C" + convoy.Id + " inside field " + field.Id);
                }
                foreach (CelestialBody body in world.CelestialBodies)
                {
                    float dist = body.Position.DistanceTo(pos);
                    Assert.True(dist >= body.RadiusMeters + 1500f - 1f, "convoy C" + convoy.Id + " inside body " + body.Id);
                }
            }
        }
    }

    [Fact]
    public void AsteroidFieldLayout_AllFieldsAndSeeds_Deterministic()
    {
        foreach (ulong seed in new[] { 123456789UL, 20261226UL })
        {
            WorldModel world = WorldGenerator.Generate(seed, 425_000f);
            foreach (AsteroidFieldRecord field in world.AsteroidFields)
            {
                List<AsteroidRockSpec> a = AsteroidFieldLayout.Generate(seed, field);
                List<AsteroidRockSpec> b = AsteroidFieldLayout.Generate(seed, field);
                Assert.Equal(a.Count, b.Count);
                string ha = string.Join(";", a.Select(r => r.Index + "," + r.OffsetX.ToString("R", CultureInfo.InvariantCulture) + "," + r.OffsetY.ToString("R", CultureInfo.InvariantCulture) + "," + r.RotationRadians.ToString("R", CultureInfo.InvariantCulture) + "," + r.RuleId + "," + r.Kind));
                string hb = string.Join(";", b.Select(r => r.Index + "," + r.OffsetX.ToString("R", CultureInfo.InvariantCulture) + "," + r.OffsetY.ToString("R", CultureInfo.InvariantCulture) + "," + r.RotationRadians.ToString("R", CultureInfo.InvariantCulture) + "," + r.RuleId + "," + r.Kind));
                Assert.Equal(ha, hb);
                if (AsteroidFieldLayout.GiantFitsField(field))
                {
                    Assert.Contains(a, r => r.IsGiant);
                }
            }
        }
    }

    [Fact]
    public void SunHeatRays_DeterministicAndIndependentOfOtherRandomCalls()
    {
        const float near = -0.75f;
        const float width = 1.5f;
        float first = SunHeatRays.AngleRadians(4242, 777u, 0, near, width);
        // Consume unrelated random numbers between calls: the ray must not depend on any shared RNG stream.
        var other = new Random(123);
        for (int i = 0; i < 1000; i++) other.NextDouble();
        Assert.Equal(first, SunHeatRays.AngleRadians(4242, 777u, 0, near, width));
        Assert.InRange(first, near, near + width);

        // Every ray index/tick/ship gives a different seed and a direction inside the arc.
        var seeds = new HashSet<ulong>();
        var angles = new HashSet<float>();
        for (int ray = 0; ray < 8; ray++)
        {
            ulong s = SunHeatRays.Seed(4242, 777u, ray);
            Assert.True(seeds.Add(s));
            float angle = SunHeatRays.AngleRadians(4242, 777u, ray, near, width);
            Assert.InRange(angle, near, near + width);
            angles.Add(angle);
        }
        Assert.True(seeds.Add(SunHeatRays.Seed(4243, 777u, 0)));
        Assert.True(seeds.Add(SunHeatRays.Seed(4242, 778u, 0)));
        Assert.True(angles.Count > 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => SunHeatRays.AngleRadians(1, 2u, 0, 0f, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => SunHeatRays.AngleRadians(1, 2u, 0, float.NaN, 1f));
    }
}
