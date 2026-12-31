using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GlobalWar.Core.Combat;

namespace GlobalWar.Core.World;

/// <summary>
/// Vanilla Cosmoteer doodad ids and conservative visual scale upper bounds.
/// Values mirror Data/doodads/planets/*.rules (RandomScaleRange upper bound, otherwise ScaleRange.Max).
/// </summary>
public static class WorldRulesTable
{
    public const string StarRuleId = "cosmoteer.planet_sun";

    public static readonly string[] PlanetRuleIds =
    {
        "cosmoteer.planet_terra",
        "cosmoteer.planet_water",
        "cosmoteer.planet_alien",
        "cosmoteer.planet_rocky",
        "cosmoteer.planet_sand",
        "cosmoteer.planet_lava",
        "cosmoteer.planet_gas",
        "cosmoteer.planet_gas_ringed"
    };

    public static readonly string[] MoonRuleIds =
    {
        "cosmoteer.planet_rocky",
        "cosmoteer.planet_sand",
        "cosmoteer.planet_lava"
    };

    private static readonly Dictionary<string, float> MaxVisualScale = new Dictionary<string, float>(StringComparer.Ordinal)
    {
        ["cosmoteer.planet_sun"] = 3000f,
        ["cosmoteer.planet_terra"] = 1500f,
        ["cosmoteer.planet_water"] = 1500f,
        ["cosmoteer.planet_alien"] = 1500f,
        ["cosmoteer.planet_rocky"] = 1250f,
        ["cosmoteer.planet_sand"] = 1250f,
        ["cosmoteer.planet_lava"] = 1250f,
        ["cosmoteer.planet_gas"] = 2500f,
        ["cosmoteer.planet_gas_ringed"] = 2500f
    };

    public static float GetMaxVisualScale(string ruleId)
    {
        if (ruleId == null || !MaxVisualScale.TryGetValue(ruleId, out float scale))
        {
            throw new InvalidOperationException("Unknown celestial rule id: " + ruleId);
        }
        return scale;
    }

    public static float ScaleFactorFor(CelestialKind kind)
    {
        return kind == CelestialKind.Star ? 0.5f : kind == CelestialKind.Moon ? 0.5f : 1f;
    }
}

public static class WorldGenerator
{
    public const float MinRadiusMeters = 100_000f;
    public const float MaxRadiusMeters = 100_000_000f;
    public const float SoftBorderFraction = 0.9f;
    public const float MaxCenterFraction = 0.84f;
    public const float MaxEdgeFraction = 0.89f;
    public const float HomeSpawnFraction = 0.20f;
    public const float HomeHubOffsetFraction = 0.02f;
    // 7.2 sun heat reaches 30 km; 9 km max fleet offset from a home station + 2 km margin.
    public const float SunSafeRadiusMeters = CombatRules.SunHeatMaxRangeMeters + 11_000f;
    public const int PlanetCount = 12;
    public const int AsteroidFieldCount = 34;
    public const int StationCount = 30;
    public const int BaseCount = 15;
    public const int ShipyardCount = 15;
    public const int HubCount = 20;
    public const int DepositCount = 30;
    public const int RadarTowerCount = 10;
    public const int TunnelPairCount = 3;

    private const ulong FieldPlacementSalt = 0x51A7E1C0FFEE1234UL;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    public static List<string> ValidateRadius(float radius)
    {
        var errors = new List<string>();
        if (float.IsNaN(radius) || float.IsInfinity(radius) || radius < MinRadiusMeters || radius > MaxRadiusMeters)
        {
            errors.Add("world radius must be finite and in [" + MinRadiusMeters + ".." + MaxRadiusMeters + "]");
        }
        return errors;
    }

    public static WorldModel Generate(ulong seed, float radiusMeters)
    {
        return Generate(seed, radiusMeters, placeFields: true, validate: true);
    }

    /// <summary>
    /// Internal entry with test hooks: placeFields=false lets tests prove that asteroid fields
    /// do not shift the rest of the generated world (fields are generated last from their own RNG
    /// stream); validate=false skips full validation for that partial model.
    /// </summary>
    internal static WorldModel Generate(ulong seed, float radiusMeters, bool placeFields, bool validate)
    {
        if (ValidateRadius(radiusMeters).Count > 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radiusMeters), "Invalid world radius: " + radiusMeters);
        }
        float R = radiusMeters;
        var rng = new SplitMix64(seed ^ 0xA0761D6478BD642FUL);
        var model = new WorldModel
        {
            Version = 1,
            Seed = seed,
            RadiusMeters = R,
            SoftBorderRadiusMeters = SoftBorderFraction * R,
            PlayerFactionId = 0
        };

        float homeAngle = 0.37f;
        model.HomeSpawn = WorldVector2.FromPolar(homeAngle, MathF.Max(HomeSpawnFraction * R, SunSafeRadiusMeters));
        var homeRadial = model.HomeSpawn.Normalized();
        var homeTangent = new WorldVector2(-homeRadial.Y, homeRadial.X);
        float pointRadius = MathF.Max(50f, 0.001f * R);
        WorldVector2 homeHubPos = model.HomeSpawn + homeTangent * (HomeHubOffsetFraction * R);
        if (!FitsInside(homeHubPos, pointRadius, R))
        {
            throw new InvalidOperationException("HomeHub position is outside the world bounds");
        }

        float axisAngle = rng.NextAngle();
        var territoryNormal = new WorldVector2(MathF.Cos(axisAngle), MathF.Sin(axisAngle));
        if (SideOf(model.HomeSpawn, territoryNormal) < 0f)
        {
            territoryNormal = new WorldVector2(-territoryNormal.X, -territoryNormal.Y);
        }

        int nextBodyId = 2;
        float starScale = WorldRulesTable.ScaleFactorFor(CelestialKind.Star);
        float starRadius = WorldRulesTable.GetMaxVisualScale(WorldRulesTable.StarRuleId) * starScale;
        var star = new CelestialBody
        {
            Id = 1,
            Kind = CelestialKind.Star,
            RuleId = WorldRulesTable.StarRuleId,
            Position = new WorldVector2(0f, 0f),
            RadiusMeters = starRadius,
            ScaleFactor = starScale,
            ParentBodyId = null,
            IsKeyPoint = true,
            FactionId = -1
        };
        model.CelestialBodies.Add(star);

        // Planets and moons: 12 planets, moons 1-2 each -> 30 moons/planets total.
        for (int i = 0; i < PlanetCount; i++)
        {
            string planetRule = WorldRulesTable.PlanetRuleIds[rng.NextInt(0, WorldRulesTable.PlanetRuleIds.Length)];
            float planetScale = WorldRulesTable.ScaleFactorFor(CelestialKind.Planet);
            float planetRadius = WorldRulesTable.GetMaxVisualScale(planetRule) * planetScale;
            WorldVector2 pos;
            int attempts = 0;
            while (true)
            {
                attempts++;
                if (attempts > 512)
                {
                    throw new InvalidOperationException("World generation failed to place planet " + i + " seed=" + seed + " radius=" + R);
                }
                float t = (i + 0.15f + rng.NextFloat(0f, 0.7f)) / PlanetCount;
                float dist = R * (0.17f + 0.61f * t);
                float angle = rng.NextAngle();
                pos = WorldVector2.FromPolar(angle, dist);
                if (!FitsInside(pos, planetRadius, R)) continue;
                if (pos.DistanceTo(model.HomeSpawn) < planetRadius + 0.015f * R) continue;
                if (pos.DistanceTo(homeHubPos) < planetRadius + 0.012f * R) continue;
                if (!FreeOfBodiesAndFields(model, pos, planetRadius, R)) continue;
                break;
            }
            var planet = new CelestialBody
            {
                Id = nextBodyId++,
                Kind = CelestialKind.Planet,
                RuleId = planetRule,
                Position = pos,
                RadiusMeters = planetRadius,
                ScaleFactor = planetScale,
                ParentBodyId = null,
                IsKeyPoint = false,
                FactionId = -1
            };
            model.CelestialBodies.Add(planet);

            int moonCount = 1 + (i % 2);
            for (int m = 0; m < moonCount; m++)
            {
                string moonRule = WorldRulesTable.MoonRuleIds[rng.NextInt(0, WorldRulesTable.MoonRuleIds.Length)];
                float moonScale = WorldRulesTable.ScaleFactorFor(CelestialKind.Moon);
                float moonRadius = WorldRulesTable.GetMaxVisualScale(moonRule) * moonScale;
                WorldVector2 moonPos;
                int moonAttempts = 0;
                while (true)
                {
                    moonAttempts++;
                    if (moonAttempts > 512)
                    {
                        throw new InvalidOperationException("World generation failed to place moon seed=" + seed + " radius=" + R);
                    }
                    float offset = planet.RadiusMeters + moonRadius + R * (0.004f + rng.NextFloat(0f, 0.008f));
                    moonPos = planet.Position + WorldVector2.FromPolar(rng.NextAngle(), offset);
                    if (!FitsInside(moonPos, moonRadius, R)) continue;
                    if (moonPos.DistanceTo(model.HomeSpawn) < moonRadius + 0.015f * R) continue;
                    if (moonPos.DistanceTo(homeHubPos) < moonRadius + 0.012f * R) continue;
                    if (!FreeOfBodiesAndFields(model, moonPos, moonRadius, R)) continue;
                    break;
                }
                model.CelestialBodies.Add(new CelestialBody
                {
                    Id = nextBodyId++,
                    Kind = CelestialKind.Moon,
                    RuleId = moonRule,
                    Position = moonPos,
                    RadiusMeters = moonRadius,
                    ScaleFactor = moonScale,
                    ParentBodyId = planet.Id,
                    IsKeyPoint = false,
                    FactionId = -1
                });
            }
        }

        // Asteroid fields are generated LAST (after points/tunnels/radar/sectors) from their own
        // RNG stream, so field parameters never shift the rest of the world (see PlaceAsteroidFields).

        // Strategic points: 120 total including 10 radar towers.
        int nextPointId = 2000;
        var homeHub = new StrategicPoint
        {
            Id = nextPointId++,
            Kind = StrategicPointKind.Hub,
            Position = homeHubPos,
            RadiusMeters = pointRadius,
            FactionId = model.PlayerFactionId,
            IsKeyPoint = true
        };
        model.StrategicPoints.Add(homeHub);

        var remaining = new Dictionary<StrategicPointKind, int>
        {
            [StrategicPointKind.Station] = StationCount,
            [StrategicPointKind.Base] = BaseCount,
            [StrategicPointKind.Shipyard] = ShipyardCount,
            [StrategicPointKind.Hub] = HubCount - 1,
            [StrategicPointKind.Deposit] = DepositCount,
            [StrategicPointKind.RadarTower] = RadarTowerCount
        };

        // Key Base and Shipyard for each temporary coalition.
        foreach (int faction in new[] { 0, 1 })
        {
            foreach (StrategicPointKind kind in new[] { StrategicPointKind.Base, StrategicPointKind.Shipyard })
            {
                WorldVector2 keyPos = PlacePoint(model, rng, R, pointRadius, territoryNormal, faction, allowAnySide: false, seed);
                model.StrategicPoints.Add(new StrategicPoint
                {
                    Id = nextPointId++,
                    Kind = kind,
                    Position = keyPos,
                    RadiusMeters = pointRadius,
                    FactionId = faction,
                    IsKeyPoint = true
                });
                remaining[kind]--;
            }
        }

        var kindOrder = new List<StrategicPointKind>();
        foreach (KeyValuePair<StrategicPointKind, int> pair in remaining.OrderBy(p => (int)p.Key))
        {
            for (int i = 0; i < pair.Value; i++)
            {
                kindOrder.Add(pair.Key);
            }
        }
        int radarTowerIndex = 0;
        for (int i = 0; i < kindOrder.Count; i++)
        {
            StrategicPointKind kind = kindOrder[i];
            WorldVector2 pos = PlacePoint(model, rng, R, pointRadius, territoryNormal, -1, allowAnySide: true, seed);
            bool side0 = SideOf(pos, territoryNormal) >= 0f;
            int sideFaction = side0 ? 0 : 1;
            int opposite = 1 - sideFaction;
            int faction;
            if (kind == StrategicPointKind.Deposit)
            {
                double roll = rng.NextDouble();
                faction = roll < 0.70 ? sideFaction : roll < 0.90 ? -1 : opposite;
            }
            else if (kind == StrategicPointKind.RadarTower)
            {
                // First four towers belong to coalitions 2+2 regardless of position, so every
                // world has at least two towers per side and the anti-radar split is stable.
                int towerNo = radarTowerIndex++;
                if (towerNo < 4)
                {
                    faction = towerNo < 2 ? 0 : 1;
                }
                else
                {
                    double roll = rng.NextDouble();
                    faction = roll < 0.20 ? -1 : roll < 0.95 ? sideFaction : opposite;
                }
            }
            else
            {
                faction = rng.NextDouble() < 0.90 ? sideFaction : opposite;
            }
            model.StrategicPoints.Add(new StrategicPoint
            {
                Id = nextPointId++,
                Kind = kind,
                Position = pos,
                RadiusMeters = pointRadius,
                FactionId = faction,
                IsKeyPoint = false
            });
        }
        model.StrategicPoints = model.StrategicPoints.OrderBy(p => p.Id).ToList();

        // Tunnel candidate pairs: 3 pairs of hubs/stations, data only.
        var tunnelCandidates = model.StrategicPoints
            .Where(p => p.Kind == StrategicPointKind.Hub || p.Kind == StrategicPointKind.Station)
            .Where(p => p.Position.Length >= 0.2f * R && p.Position.Length <= 0.8f * R)
            .ToList();
        var usedTunnelPoints = new HashSet<int>();
        rng.Shuffle(tunnelCandidates);
        var tunnels = new List<TunnelPair>();
        foreach (TunnelPair pair in BuildTunnelPairs(tunnelCandidates, R, usedTunnelPoints, TunnelPairCount, 0.35f))
        {
            tunnels.Add(pair);
        }
        if (tunnels.Count < 2)
        {
            tunnels.Clear();
            usedTunnelPoints.Clear();
            foreach (TunnelPair pair in BuildTunnelPairs(tunnelCandidates, R, usedTunnelPoints, TunnelPairCount, 0.2f))
            {
                tunnels.Add(pair);
            }
        }
        if (tunnels.Count < 2)
        {
            throw new InvalidOperationException("World generation failed to build tunnel candidate pairs seed=" + seed + " radius=" + R);
        }
        model.TunnelCandidates = tunnels;

        HexSectors.Populate(model);
        if (placeFields)
        {
            PlaceAsteroidFields(model, R, seed, homeHubPos);
        }
        SortCanonical(model);

        if (validate)
        {
            List<string> errors = Validate(model, requireSectors: true);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException("Generated world is invalid: " + string.Join("; ", errors));
            }
        }
        return model;
    }

    /// <summary>
    /// Asteroid field data (~5 km radius at 425k) placed from a dedicated SplitMix64 stream
    /// (seed ^ FieldPlacementSalt) after every other world entity exists.
    /// </summary>
    private static void PlaceAsteroidFields(WorldModel model, float R, ulong seed, WorldVector2 homeHubPos)
    {
        string[] depositHints = { "iron", "copper", "carbon", "gold", "tritanium", "sulfur", "uranium", "hyperium" };
        var fieldRng = new SplitMix64(seed ^ FieldPlacementSalt);
        float margin = 0.005f * R;
        int nextFieldId = 1000;
        for (int i = 0; i < AsteroidFieldCount; i++)
        {
            float fieldRadius = R * (0.010f + fieldRng.NextFloat(0f, 0.002f));
            WorldVector2 pos;
            int attempts = 0;
            while (true)
            {
                attempts++;
                if (attempts > 512)
                {
                    throw new InvalidOperationException("World generation failed to place asteroid field " + i + " seed=" + seed + " radius=" + R);
                }
                float minCenter = MathF.Max(0.08f * R, SunSafeRadiusMeters + fieldRadius);
                float maxCenter = 0.82f * R;
                float dist = minCenter + fieldRng.NextFloat(0f, MathF.Max(0f, maxCenter - minCenter));
                pos = WorldVector2.FromPolar(fieldRng.NextAngle(), dist);
                if (!FitsInside(pos, fieldRadius, R)) continue;
                if (pos.DistanceTo(model.HomeSpawn) < fieldRadius + 0.012f * R) continue;
                if (pos.DistanceTo(homeHubPos) < fieldRadius + 0.012f * R) continue;
                if (!FreeOfBodiesAndFields(model, pos, fieldRadius, R)) continue;
                if (!FreeOfPointsAndTunnels(model, pos, fieldRadius, margin)) continue;
                break;
            }
            model.AsteroidFields.Add(new AsteroidFieldRecord
            {
                Id = nextFieldId++,
                Position = pos,
                RadiusMeters = fieldRadius,
                IsKeyPoint = false,
                DepositsHint = depositHints[fieldRng.NextInt(0, depositHints.Length)],
                FactionId = -1
            });
        }
    }

    private static bool FreeOfPointsAndTunnels(WorldModel model, WorldVector2 pos, float fieldRadius, float margin)
    {
        for (int i = 0; i < model.StrategicPoints.Count; i++)
        {
            StrategicPoint point = model.StrategicPoints[i];
            if (pos.DistanceTo(point.Position) < fieldRadius + point.RadiusMeters + margin)
            {
                return false;
            }
        }
        for (int i = 0; i < model.TunnelCandidates.Count; i++)
        {
            TunnelPair tunnel = model.TunnelCandidates[i];
            if (DistanceToSegment(pos, tunnel.A, tunnel.B) < fieldRadius + margin)
            {
                return false;
            }
        }
        return true;
    }

    private static float DistanceToSegment(WorldVector2 p, WorldVector2 a, WorldVector2 b)
    {
        float abx = b.X - a.X;
        float aby = b.Y - a.Y;
        float lengthSquared = abx * abx + aby * aby;
        if (lengthSquared <= 1e-6f)
        {
            return p.DistanceTo(a);
        }
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lengthSquared;
        if (t < 0f) t = 0f;
        else if (t > 1f) t = 1f;
        float px = a.X + abx * t;
        float py = a.Y + aby * t;
        float dx = p.X - px;
        float dy = p.Y - py;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static IEnumerable<TunnelPair> BuildTunnelPairs(
        List<StrategicPoint> candidates,
        float R,
        HashSet<int> used,
        int targetCount,
        float minDistanceFraction)
    {
        int id = 1;
        int made = 0;
        for (int i = 0; i < candidates.Count && made < targetCount; i++)
        {
            StrategicPoint a = candidates[i];
            if (used.Contains(a.Id)) continue;
            for (int j = i + 1; j < candidates.Count && made < targetCount; j++)
            {
                StrategicPoint b = candidates[j];
                if (used.Contains(b.Id)) continue;
                if (a.Position.DistanceTo(b.Position) < minDistanceFraction * R) continue;
                used.Add(a.Id);
                used.Add(b.Id);
                yield return new TunnelPair
                {
                    Id = id++,
                    AId = a.Id,
                    BId = b.Id,
                    A = a.Position,
                    B = b.Position
                };
                made++;
                break;
            }
        }
    }

    private static WorldVector2 PlacePoint(
        WorldModel model,
        SplitMix64 rng,
        float R,
        float pointRadius,
        WorldVector2 territoryNormal,
        int requiredFaction,
        bool allowAnySide,
        ulong seed)
    {
        int attempts = 0;
        while (true)
        {
            attempts++;
            if (attempts > 2048)
            {
                throw new InvalidOperationException("World generation failed to place strategic point seed=" + seed + " radius=" + R + " faction=" + requiredFaction);
            }
            float minCenter = MathF.Max(0.08f * R, SunSafeRadiusMeters);
            float maxCenter = 0.84f * R;
            float dist = minCenter + rng.NextFloat(0f, MathF.Max(0f, maxCenter - minCenter));
            WorldVector2 pos = WorldVector2.FromPolar(rng.NextAngle(), dist);
            if (!FitsInside(pos, pointRadius, R)) continue;
            if (!allowAnySide && requiredFaction >= 0)
            {
                float side = SideOf(pos, territoryNormal);
                if (requiredFaction == 0 && side < 0f) continue;
                if (requiredFaction == 1 && side >= 0f) continue;
            }
            // HomeSpawn must stay clear of ordinary points; HomeHub is placed separately.
            if (pos.DistanceTo(model.HomeSpawn) < pointRadius + 0.012f * R) continue;
            bool overlaps = false;
            for (int i = 0; i < model.CelestialBodies.Count; i++)
            {
                CelestialBody body = model.CelestialBodies[i];
                if (pos.DistanceTo(body.Position) < body.RadiusMeters + pointRadius + 0.004f * R)
                {
                    overlaps = true;
                    break;
                }
            }
            if (overlaps) continue;
            for (int i = 0; i < model.StrategicPoints.Count; i++)
            {
                StrategicPoint other = model.StrategicPoints[i];
                if (pos.DistanceTo(other.Position) < other.RadiusMeters + pointRadius + 0.004f * R)
                {
                    overlaps = true;
                    break;
                }
            }
            if (!overlaps)
            {
                return pos;
            }
        }
    }

    private static float SideOf(WorldVector2 pos, WorldVector2 normal)
    {
        return pos.X * normal.X + pos.Y * normal.Y;
    }

    private static bool FitsInside(WorldVector2 pos, float radiusMeters, float R)
    {
        if (float.IsNaN(pos.X) || float.IsNaN(pos.Y) || float.IsInfinity(pos.X) || float.IsInfinity(pos.Y))
        {
            return false;
        }
        float center = pos.Length;
        return center <= MaxCenterFraction * R && center + radiusMeters <= MaxEdgeFraction * R;
    }

    private static bool FreeOfBodiesAndFields(WorldModel model, WorldVector2 pos, float radiusMeters, float R)
    {
        float margin = 0.005f * R;
        for (int i = 0; i < model.CelestialBodies.Count; i++)
        {
            CelestialBody body = model.CelestialBodies[i];
            if (pos.DistanceTo(body.Position) < body.RadiusMeters + radiusMeters + margin)
            {
                return false;
            }
        }
        for (int i = 0; i < model.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = model.AsteroidFields[i];
            if (pos.DistanceTo(field.Position) < field.RadiusMeters + radiusMeters + margin)
            {
                return false;
            }
        }
        return true;
    }

    public static void SortCanonical(WorldModel model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        model.CelestialBodies.Sort((a, b) => a.Id.CompareTo(b.Id));
        model.AsteroidFields.Sort((a, b) => a.Id.CompareTo(b.Id));
        model.StrategicPoints.Sort((a, b) => a.Id.CompareTo(b.Id));
        model.TunnelCandidates.Sort((a, b) => a.Id.CompareTo(b.Id));
        model.Sectors.Sort((a, b) =>
        {
            int c = a.Q.CompareTo(b.Q);
            return c != 0 ? c : a.R.CompareTo(b.R);
        });
    }

    public static string CanonicalJson(WorldModel model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        return JsonSerializer.Serialize(model, JsonOptions);
    }

    public static WorldModel DeserializeJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("World JSON is empty", nameof(json));
        WorldModel? model = JsonSerializer.Deserialize<WorldModel>(json, JsonOptions);
        if (model == null) throw new InvalidDataException("World JSON deserialized to null");
        return model;
    }

    /// <summary>
    /// Stable hash of immutable world generation data only. Excludes fog of war
    /// (PlayerVisibility), sector ControlByFaction and runtime radar activity so multiplayer
    /// clients do not desync. The cached value is per WorldModel instance: static fields
    /// (bodies/fields/points/tunnels/radar sources) must not be mutated in place after
    /// Generate/load; runtime changes are limited to excluded fields.
    /// </summary>
    private static readonly ConditionalWeakTable<WorldModel, StrongBox<int>> StaticHashCache = new();

    public static int StaticHash(WorldModel model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));
        lock (StaticHashCache)
        {
            if (StaticHashCache.TryGetValue(model, out StrongBox<int>? cached))
            {
                return cached.Value;
            }
            int computed = ComputeStaticHash(model);
            StaticHashCache.Add(model, new StrongBox<int>(computed));
            return computed;
        }
    }

    private static int ComputeStaticHash(WorldModel model)
    {
        var projection = new
        {
            model.Version,
            model.Seed,
            model.RadiusMeters,
            model.SoftBorderRadiusMeters,
            model.HomeSpawn,
            model.PlayerFactionId,
            model.CelestialBodies,
            model.AsteroidFields,
            model.StrategicPoints,
            model.TunnelCandidates,
            Sectors = model.Sectors.Select(s => new
            {
                s.Q,
                s.R,
                s.CenterX,
                s.CenterY,
                s.StrategicPointIds,
                PlayerVisibility = SectorVisibility.Unknown
            }).ToList()
        };
        string json = JsonSerializer.Serialize(projection, JsonOptions);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        uint hash = 2166136261u;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 16777619u;
        }
        return unchecked((int)hash);
    }

    public static List<string> Validate(WorldModel? model, bool requireSectors = false)
    {
        var errors = new List<string>();
        if (model == null)
        {
            errors.Add("world is null");
            return errors;
        }
        if (model.Version != 1)
        {
            errors.Add("world.version must be 1, got " + model.Version);
        }
        if (ValidateRadius(model.RadiusMeters).Count > 0)
        {
            errors.Add("world.radiusMeters invalid: " + model.RadiusMeters);
            return errors;
        }
        if (model.CelestialBodies == null) { errors.Add("world.celestialBodies is null"); return errors; }
        if (model.AsteroidFields == null) { errors.Add("world.asteroidFields is null"); return errors; }
        if (model.StrategicPoints == null) { errors.Add("world.strategicPoints is null"); return errors; }
        if (model.TunnelCandidates == null) { errors.Add("world.tunnelCandidates is null"); return errors; }
        if (model.Sectors == null) { errors.Add("world.sectors is null"); return errors; }
        if (model.CelestialBodies.Any(b => b == null)) { errors.Add("world.celestialBodies contains null"); return errors; }
        if (model.AsteroidFields.Any(f => f == null)) { errors.Add("world.asteroidFields contains null"); return errors; }
        if (model.StrategicPoints.Any(p => p == null)) { errors.Add("world.strategicPoints contains null"); return errors; }
        if (model.TunnelCandidates.Any(t => t == null)) { errors.Add("world.tunnelCandidates contains null"); return errors; }
        if (model.Sectors.Any(s => s == null)) { errors.Add("world.sectors contains null"); return errors; }
        float R = model.RadiusMeters;
        float softExpected = SoftBorderFraction * R;
        if (float.IsNaN(model.SoftBorderRadiusMeters) || float.IsInfinity(model.SoftBorderRadiusMeters)
            || MathF.Abs(model.SoftBorderRadiusMeters - softExpected) > MathF.Max(1f, R * 1e-5f))
        {
            errors.Add("world.softBorderRadiusMeters must be 0.9 * radius (" + softExpected + "), got " + model.SoftBorderRadiusMeters);
        }
        if (model.PlayerFactionId != 0 && model.PlayerFactionId != 1)
        {
            errors.Add("world.playerFactionId must be 0 or 1, got " + model.PlayerFactionId);
        }
        if (!FitsInside(model.HomeSpawn, 0f, R))
        {
            errors.Add("world.homeSpawn is outside the soft limit");
        }

        // Celestial bodies.
        int starCount = 0;
        int planetMoonCount = 0;
        var bodyIds = new HashSet<int>();
        for (int i = 0; i < model.CelestialBodies.Count; i++)
        {
            CelestialBody body = model.CelestialBodies[i];
            if (body.Id <= 0)
            {
                errors.Add("celestial has non-positive id " + body.Id);
            }
            if (!bodyIds.Add(body.Id))
            {
                errors.Add("duplicate celestial id " + body.Id);
            }
            if (body.Kind == CelestialKind.Star)
            {
                starCount++;
                if (body.Position.Length > 1f)
                {
                    errors.Add("star must be at the origin");
                }
            }
            else
            {
                planetMoonCount++;
            }
            if (!(body.RadiusMeters > 0f) || float.IsNaN(body.RadiusMeters) || float.IsInfinity(body.RadiusMeters))
            {
                errors.Add("celestial " + body.Id + " has invalid radius");
            }
            if (string.IsNullOrWhiteSpace(body.RuleId) || !(body.RuleId.StartsWith("cosmoteer.", StringComparison.Ordinal)))
            {
                errors.Add("celestial " + body.Id + " has invalid ruleId: " + body.RuleId);
            }
            if (!FitsInside(body.Position, body.RadiusMeters, R))
            {
                errors.Add("celestial " + body.Id + " is outside bounds (center or edge)");
            }
            if (body.ParentBodyId.HasValue && !bodyIds.Contains(body.ParentBodyId.Value) && body.Kind == CelestialKind.Moon)
            {
                // Parent may appear after? Generator adds parent first; validate later after loop.
            }
        }
        if (starCount != 1)
        {
            errors.Add("expected exactly 1 star, got " + starCount);
        }
        if (planetMoonCount < 30)
        {
            errors.Add("expected >= 30 planets/moons, got " + planetMoonCount);
        }
        for (int i = 0; i < model.CelestialBodies.Count; i++)
        {
            CelestialBody a = model.CelestialBodies[i];
            if (a.Kind == CelestialKind.Moon && (!a.ParentBodyId.HasValue || !bodyIds.Contains(a.ParentBodyId.Value)))
            {
                errors.Add("moon " + a.Id + " has missing parent");
            }
        }
        // Body-body overlaps (allow tiny float epsilon).
        for (int i = 0; i < model.CelestialBodies.Count; i++)
        {
            CelestialBody a = model.CelestialBodies[i];
            for (int j = i + 1; j < model.CelestialBodies.Count; j++)
            {
                CelestialBody b = model.CelestialBodies[j];
                float min = a.RadiusMeters + b.RadiusMeters;
                if (a.Position.DistanceTo(b.Position) < min * 0.999f)
                {
                    errors.Add("celestial overlap " + a.Id + " and " + b.Id);
                }
            }
        }
        CelestialBody? star = model.CelestialBodies.FirstOrDefault(b => b.Kind == CelestialKind.Star);
        if (star != null)
        {
            if (model.HomeSpawn.Length < 0.08f * R + star.RadiusMeters)
            {
                errors.Add("homeSpawn is inside the star exclusion zone");
            }
            for (int i = 0; i < model.CelestialBodies.Count; i++)
            {
                CelestialBody b = model.CelestialBodies[i];
                if (b.Kind == CelestialKind.Star) continue;
                if (model.HomeSpawn.DistanceTo(b.Position) < b.RadiusMeters + 0.005f * R)
                {
                    errors.Add("homeSpawn overlaps celestial " + b.Id);
                }
            }
        }

        // Asteroid fields.
        if (model.AsteroidFields.Count < 30)
        {
            errors.Add("expected >= 30 asteroid fields, got " + model.AsteroidFields.Count);
        }
        var fieldIds = new HashSet<int>();
        for (int i = 0; i < model.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord f = model.AsteroidFields[i];
            if (f.Id <= 0)
            {
                errors.Add("asteroid field has non-positive id " + f.Id);
            }
            if (!fieldIds.Add(f.Id))
            {
                errors.Add("duplicate asteroid field id " + f.Id);
            }
            if (!(f.RadiusMeters > 0f) || float.IsNaN(f.RadiusMeters) || float.IsInfinity(f.RadiusMeters))
            {
                errors.Add("asteroid field " + f.Id + " has invalid radius");
            }
            if (!FitsInside(f.Position, f.RadiusMeters, R))
            {
                errors.Add("asteroid field " + f.Id + " is outside bounds");
            }
            if (model.HomeSpawn.DistanceTo(f.Position) < f.RadiusMeters + 0.005f * R)
            {
                errors.Add("homeSpawn overlaps asteroid field " + f.Id);
            }
            for (int b = 0; b < model.CelestialBodies.Count; b++)
            {
                CelestialBody body = model.CelestialBodies[b];
                if (f.Position.DistanceTo(body.Position) < f.RadiusMeters + body.RadiusMeters)
                {
                    errors.Add("asteroid field " + f.Id + " overlaps celestial " + body.Id);
                }
            }
            for (int j = i + 1; j < model.AsteroidFields.Count; j++)
            {
                AsteroidFieldRecord g = model.AsteroidFields[j];
                if (f.Position.DistanceTo(g.Position) < f.RadiusMeters + g.RadiusMeters)
                {
                    errors.Add("asteroid fields overlap " + f.Id + " and " + g.Id);
                }
            }
            for (int p = 0; p < model.StrategicPoints.Count; p++)
            {
                StrategicPoint point = model.StrategicPoints[p];
                if (f.Position.DistanceTo(point.Position) < f.RadiusMeters + point.RadiusMeters)
                {
                    errors.Add("asteroid field " + f.Id + " overlaps point " + point.Id);
                }
            }
            // Legacy v2 saves (fields 0.002-0.004R, generated before the field rework) never
            // checked tunnels and may legitimately cross one; only the new big fields (>= 0.010R)
            // are held to this rule so old saves keep loading unchanged.
            if (f.RadiusMeters >= 0.010f * R)
            {
                for (int t = 0; t < model.TunnelCandidates.Count; t++)
                {
                    TunnelPair tunnel = model.TunnelCandidates[t];
                    if (DistanceToSegment(f.Position, tunnel.A, tunnel.B) < f.RadiusMeters)
                    {
                        errors.Add("asteroid field " + f.Id + " overlaps tunnel " + tunnel.Id);
                    }
                }
                // 7.3: new big fields must host a giant ore asteroid (792 m body inside field.RadiusMeters).
                // For R >= 100 km 0.010R = 1000 m > 892 m threshold, so generated worlds always pass;
                // this guards the invariant for future/manual models.
                if (!AsteroidFieldLayout.GiantFitsField(f))
                {
                    errors.Add("asteroid field " + f.Id + " cannot host giant");
                }
            }
        }

        // Strategic points.
        if (model.StrategicPoints.Count < 100)
        {
            errors.Add("expected >= 100 strategic points, got " + model.StrategicPoints.Count);
        }
        var pointIds = new HashSet<int>();
        var kindCounts = new Dictionary<StrategicPointKind, int>();
        for (int i = 0; i < model.StrategicPoints.Count; i++)
        {
            StrategicPoint p = model.StrategicPoints[i];
            if (p.Id <= 0)
            {
                errors.Add("strategic point has non-positive id " + p.Id);
            }
            if (!pointIds.Add(p.Id))
            {
                errors.Add("duplicate strategic point id " + p.Id);
            }
            if (!(p.RadiusMeters > 0f) || float.IsNaN(p.RadiusMeters) || float.IsInfinity(p.RadiusMeters))
            {
                errors.Add("strategic point " + p.Id + " has invalid radius");
            }
            if (!Enum.IsDefined(typeof(StrategicPointKind), p.Kind))
            {
                errors.Add("strategic point " + p.Id + " has invalid kind");
            }
            kindCounts.TryGetValue(p.Kind, out int kc);
            kindCounts[p.Kind] = kc + 1;
            if (!FitsInside(p.Position, p.RadiusMeters, R))
            {
                errors.Add("strategic point " + p.Id + " is outside bounds");
            }
            if (p.FactionId < -1 || p.FactionId > 1)
            {
                errors.Add("strategic point " + p.Id + " has invalid faction " + p.FactionId);
            }
            for (int b = 0; b < model.CelestialBodies.Count; b++)
            {
                CelestialBody body = model.CelestialBodies[b];
                if (p.Position.DistanceTo(body.Position) < p.RadiusMeters + body.RadiusMeters)
                {
                    errors.Add("strategic point " + p.Id + " overlaps celestial " + body.Id);
                }
            }
            for (int f = 0; f < model.AsteroidFields.Count; f++)
            {
                AsteroidFieldRecord field = model.AsteroidFields[f];
                if (p.Position.DistanceTo(field.Position) < p.RadiusMeters + field.RadiusMeters)
                {
                    errors.Add("strategic point " + p.Id + " overlaps asteroid field " + field.Id);
                }
            }
            for (int j = i + 1; j < model.StrategicPoints.Count; j++)
            {
                StrategicPoint q = model.StrategicPoints[j];
                if (p.Position.DistanceTo(q.Position) < p.RadiusMeters + q.RadiusMeters)
                {
                    errors.Add("strategic points overlap " + p.Id + " and " + q.Id);
                }
            }
        }
        foreach (StrategicPointKind kind in new[]
                 {
                     StrategicPointKind.Station, StrategicPointKind.Base, StrategicPointKind.Shipyard,
                     StrategicPointKind.Hub, StrategicPointKind.Deposit, StrategicPointKind.RadarTower
                 })
        {
            if (!kindCounts.TryGetValue(kind, out int count) || count <= 0)
            {
                errors.Add("missing strategic point kind " + kind);
            }
        }
        StrategicPoint? homeHub = model.StrategicPoints.FirstOrDefault(p => p.IsKeyPoint && p.Kind == StrategicPointKind.Hub && p.FactionId == model.PlayerFactionId);
        if (homeHub == null)
        {
            errors.Add("missing home hub key point for player faction");
        }
        else
        {
            float gap = homeHub.Position.DistanceTo(model.HomeSpawn);
            float minGap = 0.005f * R + homeHub.RadiusMeters;
            if (gap < minGap || gap > 0.03f * R)
            {
                errors.Add("homeSpawn-homeHub gap is invalid: " + gap);
            }
        }
        for (int faction = 0; faction <= 1; faction++)
        {
            bool hasBase = model.StrategicPoints.Any(p => p.IsKeyPoint && p.FactionId == faction && p.Kind == StrategicPointKind.Base);
            bool hasYard = model.StrategicPoints.Any(p => p.IsKeyPoint && p.FactionId == faction && p.Kind == StrategicPointKind.Shipyard);
            if (!hasBase) errors.Add("missing key base for faction " + faction);
            if (!hasYard) errors.Add("missing key shipyard for faction " + faction);
        }

        // Tunnels.
        if (model.TunnelCandidates.Count < 2 || model.TunnelCandidates.Count > 4)
        {
            errors.Add("expected 2-4 tunnel candidate pairs, got " + model.TunnelCandidates.Count);
        }
        var tunnelIds = new HashSet<int>();
        var tunnelEnds = new HashSet<int>();
        float minTunnelEnd = 0.2f * R - 1f;
        float maxTunnelEnd = 0.8f * R + 1f;
        for (int i = 0; i < model.TunnelCandidates.Count; i++)
        {
            TunnelPair t = model.TunnelCandidates[i];
            if (t.Id <= 0) errors.Add("tunnel pair has non-positive id " + t.Id);
            if (!tunnelIds.Add(t.Id)) errors.Add("duplicate tunnel pair id " + t.Id);
            if (t.AId == t.BId) errors.Add("tunnel pair " + t.Id + " has equal endpoints");
            // Bugfix (iceman-13 major): evaluate BOTH Add calls before the check; short-circuit left
            // BId unmarked when AId was already used, hiding later reuse of BId.
            bool duplicateA = !tunnelEnds.Add(t.AId);
            bool duplicateB = !tunnelEnds.Add(t.BId);
            if (duplicateA || duplicateB) errors.Add("tunnel pair " + t.Id + " reuses an endpoint");
            StrategicPoint? a = model.StrategicPoints.FirstOrDefault(p => p.Id == t.AId);
            StrategicPoint? b = model.StrategicPoints.FirstOrDefault(p => p.Id == t.BId);
            if (a == null) errors.Add("tunnel pair " + t.Id + " endpoint A missing: " + t.AId);
            if (b == null) errors.Add("tunnel pair " + t.Id + " endpoint B missing: " + t.BId);
            if (a != null && a.Kind != StrategicPointKind.Hub && a.Kind != StrategicPointKind.Station) errors.Add("tunnel pair " + t.Id + " endpoint A must be hub or station");
            if (b != null && b.Kind != StrategicPointKind.Hub && b.Kind != StrategicPointKind.Station) errors.Add("tunnel pair " + t.Id + " endpoint B must be hub or station");
            // NaN/Infinity would make every range/DistanceTo comparison false and silently pass validation.
            if (!float.IsFinite(t.A.X) || !float.IsFinite(t.A.Y)) errors.Add("tunnel pair " + t.Id + " endpoint A is not finite");
            if (!float.IsFinite(t.B.X) || !float.IsFinite(t.B.Y)) errors.Add("tunnel pair " + t.Id + " endpoint B is not finite");
            if (a != null && !(a.Position.DistanceTo(t.A) <= 1f)) errors.Add("tunnel pair " + t.Id + " A position mismatch");
            if (b != null && !(b.Position.DistanceTo(t.B) <= 1f)) errors.Add("tunnel pair " + t.Id + " B position mismatch");
            if (!(t.A.Length >= minTunnelEnd) || !(t.A.Length <= maxTunnelEnd)) errors.Add("tunnel pair " + t.Id + " endpoint A outside [0.2R..0.8R]");
            if (!(t.B.Length >= minTunnelEnd) || !(t.B.Length <= maxTunnelEnd)) errors.Add("tunnel pair " + t.Id + " endpoint B outside [0.2R..0.8R]");
        }

        // Hex sectors.
        if (requireSectors || model.Sectors.Count > 0)
        {
            if (model.Sectors.Count == 0)
            {
                errors.Add("world has no hex sectors");
            }
            else
            {
                float sectorHexRadius = HexSectors.HexRadiusMetersFor(model.RadiusMeters);
                var pointsById = new Dictionary<int, StrategicPoint>();
                for (int i = 0; i < model.StrategicPoints.Count; i++)
                {
                    StrategicPoint point = model.StrategicPoints[i];
                    pointsById[point.Id] = point;
                }
                var sectorCoords = new HashSet<HexCoord>();
                var assigned = new Dictionary<int, int>();
                for (int i = 0; i < model.Sectors.Count; i++)
                {
                    HexSectorState sector = model.Sectors[i];
                    if (sector.StrategicPointIds == null)
                    {
                        errors.Add("sector " + sector.Q + "," + sector.R + " strategicPointIds is null");
                        continue;
                    }
                    if (sector.ControlByFaction == null)
                    {
                        errors.Add("sector " + sector.Q + "," + sector.R + " controlByFaction is null");
                        continue;
                    }
                    if (!sectorCoords.Add(new HexCoord(sector.Q, sector.R)))
                    {
                        errors.Add("duplicate hex sector " + sector.Q + "," + sector.R);
                    }
                    if (!Enum.IsDefined(typeof(SectorVisibility), sector.PlayerVisibility))
                    {
                        errors.Add("sector " + sector.Q + "," + sector.R + " has invalid visibility");
                    }
                    if (!float.IsFinite(sector.CenterX) || !float.IsFinite(sector.CenterY))
                    {
                        errors.Add("sector " + sector.Q + "," + sector.R + " center is not finite");
                    }
                    else
                    {
                        WorldVector2 expectedCenter = HexSectors.HexToWorldCenter(new HexCoord(sector.Q, sector.R), sectorHexRadius);
                        if (!(new WorldVector2(sector.CenterX, sector.CenterY).DistanceTo(expectedCenter) <= 2f))
                        {
                            errors.Add("sector " + sector.Q + "," + sector.R + " center does not match its hex");
                        }
                    }
                    float sum = 0f;
                    foreach (KeyValuePair<int, float> pair in sector.ControlByFaction)
                    {
                        if (pair.Value < -1e-4f || pair.Value > 1.0001f || float.IsNaN(pair.Value))
                        {
                            errors.Add("sector " + sector.Q + "," + sector.R + " has invalid control value");
                        }
                        sum += pair.Value;
                    }
                    if (sector.StrategicPointIds.Count == 0)
                    {
                        if (sector.ControlByFaction.Count != 0)
                        {
                            errors.Add("empty sector " + sector.Q + "," + sector.R + " has control fractions");
                        }
                    }
                    else if (MathF.Abs(sum - 1f) > 1e-3f)
                    {
                        errors.Add("sector " + sector.Q + "," + sector.R + " control sum is " + sum);
                    }
                    for (int p = 0; p < sector.StrategicPointIds.Count; p++)
                    {
                        int id = sector.StrategicPointIds[p];
                        assigned.TryGetValue(id, out int count);
                        assigned[id] = count + 1;
                        if (!pointsById.TryGetValue(id, out StrategicPoint? point))
                        {
                            errors.Add("sector " + sector.Q + "," + sector.R + " references unknown strategic point " + id);
                            continue;
                        }
                        HexCoord pointHex = HexSectors.WorldToHex(point.Position, sectorHexRadius);
                        if (pointHex.Q != sector.Q || pointHex.R != sector.R)
                        {
                            errors.Add("sector " + sector.Q + "," + sector.R + " point " + id + " is in hex " + pointHex.Q + "," + pointHex.R);
                        }
                    }
                }
                for (int i = 0; i < model.StrategicPoints.Count; i++)
                {
                    int id = model.StrategicPoints[i].Id;
                    assigned.TryGetValue(id, out int count);
                    if (count != 1)
                    {
                        errors.Add("strategic point " + id + " assigned to " + count + " sectors");
                    }
                }
                if (!model.Sectors.Any(s => s.PlayerVisibility == SectorVisibility.Visible))
                {
                    errors.Add("no visible sectors at start");
                }
            }
        }
        return errors;
    }
}
