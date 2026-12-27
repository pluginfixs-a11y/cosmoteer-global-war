using System;
using System.Collections.Generic;
using System.Globalization;

namespace GlobalWar.Core.World;

public enum AsteroidRockKind
{
    Small = 0,
    Medium = 1,
    Large = 2,
    Giant = 3
}

/// <summary>
/// One deterministic asteroid rock of a field layout. Offsets are relative to the field center
/// in world meters. Specs are data only: the game spawns them on demand (LOD), Giant slots are
/// reserved for stages 7.6/8.1 and are not materialized in plan 005.
/// </summary>
public sealed class AsteroidRockSpec
{
    public int Index { get; set; }
    public float OffsetX { get; set; }
    public float OffsetY { get; set; }
    public float RotationRadians { get; set; }
    public AsteroidRockKind Kind { get; set; }
    public bool IsOre { get; set; }
    public string OreName { get; set; } = "";
    public string RuleId { get; set; } = "";
    public float SpawnRadiusMeters { get; set; }
    public bool IsGiant { get; set; }
}

/// <summary>
/// Pure deterministic generator of asteroid field layouts (no game types). Every field owns
/// its own SplitMix64 stream keyed by world seed and field id; layouts are never stored in
/// saves. Density falls off smoothly from the center: the outer 12% band gets at most 5% of
/// rocks (all Small), the inner 55% band is the densest and hosts Medium/Large rocks.
/// </summary>
public static class AsteroidFieldLayout
{
    public const float ReferenceRadiusMeters = 5000f;
    public const float BaseRockCount = 350f;
    public const int MinRockCount = 8;
    public const int MaxRockCount = 400;
    public const float OuterBandStart = 0.88f;
    public const float OuterShare = 0.05f;
    public const float InnerRadiusFraction = 0.55f;
    public const float InnerExponent = 0.86f;
    public const float MinCenterGapMeters = 4f;
    public const int MaxPlacementAttempts = 64;
    public const float OreQuotaShare = 0.5f;
    public const float ExtraOreChance = 0.6f;
    public const int GiantMin = 1;
    public const int GiantMax = 2;

    public const string TagPrefix = "globalwar.rock.";

    public const float SmallSpawnRadiusMeters = 15f;
    public const float MediumSpawnRadiusMeters = 20f;
    public const float LargeSpawnRadiusMeters = 29f;
    public const float GiantSpawnRadiusMeters = 160f;

    private const ulong LayoutSalt = 0xD6E8FEB86659FD93UL;
    private const ulong FieldIndexSalt = 0x9E3779B97F4A7C15UL;

    public static int RockCount(AsteroidFieldRecord field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (!(field.RadiusMeters > 0f) || float.IsNaN(field.RadiusMeters) || float.IsInfinity(field.RadiusMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(field), "Field radius must be finite and positive.");
        }
        float scaled = field.RadiusMeters / ReferenceRadiusMeters;
        double raw = BaseRockCount * scaled * scaled;
        int count = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        if (count < MinRockCount) count = MinRockCount;
        if (count > MaxRockCount) count = MaxRockCount;
        return count;
    }

    public static List<AsteroidRockSpec> Generate(ulong worldSeed, AsteroidFieldRecord field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        int count = RockCount(field);
        var rng = new SplitMix64(worldSeed ^ ((ulong)(uint)field.Id * FieldIndexSalt) ^ LayoutSalt);
        float radius = field.RadiusMeters;
        string ore = OreNameForDeposits(field.DepositsHint);

        // Ore quota: at least ceil(50%) of regular rocks carry the field's ore; the rest are ore
        // with ExtraOreChance, the remainder plain.
        int oreQuota = (int)Math.Ceiling(OreQuotaShare * count);
        var oreFlags = new bool[count];
        var order = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            order.Add(i);
        }
        rng.Shuffle(order);
        for (int i = 0; i < order.Count; i++)
        {
            bool isOre = i < oreQuota || rng.Chance(ExtraOreChance);
            oreFlags[order[i]] = isOre;
        }

        int outerCount = (int)Math.Floor(OuterShare * count);
        var specs = new List<AsteroidRockSpec>(count + GiantMax);
        var accepted = new List<AsteroidRockSpec>(count + GiantMax);

        // Giant slots are placed first (inner 0.05..0.20 R) and take part in overlap checks, so
        // regular rocks never spawn inside a giant megaroid (radius 160 m, vanilla doodad_megaroid_l).
        int giantCount = rng.NextInt(GiantMin, GiantMax + 1);
        for (int g = 0; g < giantCount; g++)
        {
            bool placedGiant = false;
            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                float giantAngle = rng.NextAngle();
                float giantNorm = rng.NextFloat(0.05f, 0.2f);
                float distance = radius * giantNorm;
                float ox = MathF.Cos(giantAngle) * distance;
                float oy = MathF.Sin(giantAngle) * distance;
                if (OverlapsAny(accepted, ox, oy, GiantSpawnRadiusMeters))
                {
                    continue;
                }
                float giantRotation = rng.NextAngle();
                bool giantOre = rng.Chance(ExtraOreChance);
                var giantSpec = new AsteroidRockSpec
                {
                    Index = specs.Count,
                    OffsetX = ox,
                    OffsetY = oy,
                    RotationRadians = giantRotation,
                    Kind = AsteroidRockKind.Giant,
                    IsOre = giantOre,
                    OreName = giantOre ? ore : "",
                    RuleId = "cosmoteer.megaroid_l",
                    SpawnRadiusMeters = GiantSpawnRadiusMeters,
                    IsGiant = true
                };
                accepted.Add(giantSpec);
                specs.Add(giantSpec);
                placedGiant = true;
                break;
            }
            if (!placedGiant)
            {
                continue;
            }
        }

        for (int i = 0; i < count; i++)
        {
            bool outer = i < outerCount;
            AsteroidRockKind kind = AsteroidRockKind.Small;
            float spawnRadius = SmallSpawnRadiusMeters;
            float rNorm = 0f;
            float angle = 0f;
            bool placed = false;
            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                angle = rng.NextAngle();
                if (outer)
                {
                    // Outer band: 0.88 .. 0.99 of the field radius, Small only.
                    rNorm = OuterBandStart + (1f - OuterBandStart) * rng.NextFloat(0f, 1f);
                    kind = AsteroidRockKind.Small;
                }
                else
                {
                    float u = rng.NextFloat(0f, 1f);
                    rNorm = OuterBandStart * MathF.Pow(u, InnerExponent);
                    kind = PickKindForZone(rng, rNorm <= InnerRadiusFraction);
                }
                spawnRadius = SpawnRadius(kind);
                float r = radius * rNorm;
                float ox = MathF.Cos(angle) * r;
                float oy = MathF.Sin(angle) * r;
                if (OverlapsAny(accepted, ox, oy, spawnRadius))
                {
                    continue;
                }
                placed = true;
                break;
            }
            if (!placed)
            {
                continue;
            }
            float distance = radius * rNorm;
            float rotation = rng.NextAngle();
            bool isOre = oreFlags[i];
            var spec = new AsteroidRockSpec
            {
                Index = accepted.Count,
                OffsetX = MathF.Cos(angle) * distance,
                OffsetY = MathF.Sin(angle) * distance,
                RotationRadians = rotation,
                Kind = kind,
                IsOre = isOre,
                OreName = isOre ? ore : "",
                RuleId = RuleIdFor(kind, isOre ? ore : ""),
                SpawnRadiusMeters = spawnRadius,
                IsGiant = false
            };
            accepted.Add(spec);
            specs.Add(spec);
        }
        return specs;
    }

    /// <summary>
    /// Kind choice for non-outer rocks: middle band Small 60% / Medium 40%, inner band
    /// Small 35% / Medium 40% / Large 25%.
    /// </summary>
    private static AsteroidRockKind PickKindForZone(SplitMix64 rng, bool inner)
    {
        float roll = rng.NextFloat(0f, 1f);
        if (inner)
        {
            if (roll < 0.35f) return AsteroidRockKind.Small;
            if (roll < 0.75f) return AsteroidRockKind.Medium;
            return AsteroidRockKind.Large;
        }
        return roll < 0.60f ? AsteroidRockKind.Small : AsteroidRockKind.Medium;
    }

    public static float SpawnRadius(AsteroidRockKind kind)
    {
        switch (kind)
        {
            case AsteroidRockKind.Small: return SmallSpawnRadiusMeters;
            case AsteroidRockKind.Medium: return MediumSpawnRadiusMeters;
            case AsteroidRockKind.Large: return LargeSpawnRadiusMeters;
            case AsteroidRockKind.Giant: return GiantSpawnRadiusMeters;
            default: return SmallSpawnRadiusMeters;
        }
    }

    public static string OreNameForDeposits(string? depositsHint)
    {
        return string.IsNullOrEmpty(depositsHint) ? "" : depositsHint!;
    }

    public static string RuleIdFor(AsteroidRockKind kind, string? oreName)
    {
        if (kind == AsteroidRockKind.Giant)
        {
            return "cosmoteer.megaroid_l";
        }
        string size;
        switch (kind)
        {
            case AsteroidRockKind.Small: size = "s"; break;
            case AsteroidRockKind.Medium: size = "m"; break;
            case AsteroidRockKind.Large: size = "l"; break;
            default: size = "s"; break;
        }
        return string.IsNullOrEmpty(oreName)
            ? "cosmoteer.asteroid_" + size
            : "cosmoteer.asteroid_" + oreName + "_" + size;
    }

    private static bool OverlapsAny(List<AsteroidRockSpec> accepted, float ox, float oy, float spawnRadius)
    {
        for (int i = 0; i < accepted.Count; i++)
        {
            AsteroidRockSpec other = accepted[i];
            float dx = other.OffsetX - ox;
            float dy = other.OffsetY - oy;
            float min = other.SpawnRadiusMeters + spawnRadius + MinCenterGapMeters;
            if (dx * dx + dy * dy < min * min)
            {
                return true;
            }
        }
        return false;
    }

    public static string TagFor(int fieldId, int rockIndex)
    {
        return TagPrefix + fieldId.ToString(CultureInfo.InvariantCulture) + "." + rockIndex.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParseTag(string? tag, out int fieldId, out int rockIndex)
    {
        fieldId = 0;
        rockIndex = 0;
        if (string.IsNullOrEmpty(tag) || !tag!.StartsWith(TagPrefix, StringComparison.Ordinal))
        {
            return false;
        }
        string rest = tag.Substring(TagPrefix.Length);
        int dot = rest.IndexOf('.');
        if (dot <= 0 || dot >= rest.Length - 1 || rest.IndexOf('.', dot + 1) >= 0)
        {
            return false;
        }
        if (!int.TryParse(rest.Substring(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out int f) || f <= 0)
        {
            return false;
        }
        if (!int.TryParse(rest.Substring(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int r) || r < 0)
        {
            return false;
        }
        if (!string.Equals(TagFor(f, r), tag, StringComparison.Ordinal))
        {
            return false;
        }
        fieldId = f;
        rockIndex = r;
        return true;
    }

    /// <summary>
    /// Finds the layout rock closest to a world position within toleranceMeters. Returns the
    /// owning field id and rock index; ties are resolved deterministically by field id/index.
    /// </summary>
    public static bool TryFindNearbyRock(ulong worldSeed, IReadOnlyList<AsteroidFieldRecord> fields, WorldVector2 position,
        float toleranceMeters, out int fieldId, out int rockIndex, out AsteroidRockSpec? rock)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        if (float.IsNaN(toleranceMeters) || float.IsInfinity(toleranceMeters) || toleranceMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(toleranceMeters), "Tolerance must be finite and non-negative.");
        }
        fieldId = 0;
        rockIndex = -1;
        rock = null;
        float best = float.PositiveInfinity;
        for (int i = 0; i < fields.Count; i++)
        {
            AsteroidFieldRecord field = fields[i];
            if (field.Position.DistanceTo(position) > field.RadiusMeters + toleranceMeters)
            {
                continue;
            }
            List<AsteroidRockSpec> rocks = Generate(worldSeed, field);
            for (int j = 0; j < rocks.Count; j++)
            {
                AsteroidRockSpec spec = rocks[j];
                float dx = field.Position.X + spec.OffsetX - position.X;
                float dy = field.Position.Y + spec.OffsetY - position.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > toleranceMeters)
                {
                    continue;
                }
                if (dist < best || (dist == best && (field.Id < fieldId || (field.Id == fieldId && spec.Index < rockIndex))))
                {
                    best = dist;
                    fieldId = field.Id;
                    rockIndex = spec.Index;
                    rock = spec;
                }
            }
        }
        return rock != null;
    }

    /// <summary>
    /// Validates that a saved rock with our tag (fieldId, rockIndex) sits within tolerance of
    /// the layout position for that field. Returns the layout spec on success.
    /// </summary>
    public static bool TryMatchTaggedRock(ulong worldSeed, IReadOnlyList<AsteroidFieldRecord> fields, int fieldId,
        int rockIndex, WorldVector2 position, float toleranceMeters, out AsteroidRockSpec? rock)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        rock = null;
        AsteroidFieldRecord? field = null;
        for (int i = 0; i < fields.Count; i++)
        {
            if (fields[i].Id == fieldId)
            {
                field = fields[i];
                break;
            }
        }
        if (field == null)
        {
            return false;
        }
        List<AsteroidRockSpec> rocks = Generate(worldSeed, field);
        for (int i = 0; i < rocks.Count; i++)
        {
            AsteroidRockSpec spec = rocks[i];
            if (spec.Index != rockIndex)
            {
                continue;
            }
            float dx = field.Position.X + spec.OffsetX - position.X;
            float dy = field.Position.Y + spec.OffsetY - position.Y;
            if (dx * dx + dy * dy <= toleranceMeters * toleranceMeters)
            {
                rock = spec;
                return true;
            }
            return false;
        }
        return false;
    }
}
