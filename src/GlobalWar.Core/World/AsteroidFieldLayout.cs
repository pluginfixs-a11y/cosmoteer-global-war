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
/// in world meters. Specs are data only: the game spawns them on demand (LOD); the giant ore
/// asteroid (stage 7.3) is spawned/adopted like other rocks, mining is stage 8.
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
    public const int GiantMax = 1;

    public const string TagPrefix = "globalwar.rock.";
    // 7.3 layout version tag: present on every rock spawned by the 7.3 layout. Rocks without it
    // (old 7.1/7.2 saves) are stale on adopt regardless of position tolerance (re-LOD once).
    public const string LayoutVersionTagPrefix = "globalwar.rockv.";
    public const string LayoutVersionTag = "globalwar.rockv.3";

    public const float SmallSpawnRadiusMeters = 15f;
    public const float MediumSpawnRadiusMeters = 20f;
    public const float LargeSpawnRadiusMeters = 29f;

    // 7.3 giant ore asteroids: exactly one per field in the center. ShipRules.ShipScale=14 with
    // AsteroidStage 1600..3200 parts gives a blueprint blob of 46..81 cells -> 644..1134 world
    // tiles of extent (500+ guaranteed); vanilla formula SpawnRadius = sqrt(MaxParts)*ShipScale
    // = sqrt(3200)*14 = 792 m covers the actual bounding radius (measured <= ~743 m).
    public const float GiantSpawnRadiusMeters = 792f;
    public const float GiantMaxOffsetFraction = 0.08f;
    public const float GiantFitMarginMeters = 100f;
    public const string GiantRulePrefix = "globalwar.giant_";
    public const string GiantShipRulesId = "globalwar.giant_asteroid";
    public const string RegularShipRulesId = "cosmoteer.asteroid";

    /// <summary>Ore names in the same set/order as WorldGenerator's asteroid field depositHints.</summary>
    public static readonly string[] Ores = { "iron", "copper", "carbon", "gold", "tritanium", "sulfur", "uranium", "hyperium" };

    /// <summary>All 8 giant ore doodad rule IDs (preflight/validation order).</summary>
    public static readonly string[] GiantRuleIds = BuildGiantRuleIds();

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

        // 7.3 giant ore asteroid: always placed first near the field center (no silent skip when
        // the field can host it). 100% ore via the field's DepositsHint; plain/unknown hint falls
        // back to iron so legacy saves with empty hints still get an ore giant.
        string giantOre = IsKnownOre(ore) ? ore : Ores[0];
        int giantCount = rng.NextInt(GiantMin, GiantMax + 1);
        if (GiantFitsField(field))
        {
            for (int g = 0; g < giantCount; g++)
            {
                float maxOffset = GiantMaxOffset(field);
                float giantAngle = rng.NextAngle();
                float giantDistance = maxOffset > 0f ? rng.NextFloat(0f, maxOffset) : 0f;
                float ox = MathF.Cos(giantAngle) * giantDistance;
                float oy = MathF.Sin(giantAngle) * giantDistance;
                float giantRotation = rng.NextAngle();
                var giantSpec = new AsteroidRockSpec
                {
                    Index = accepted.Count,
                    OffsetX = ox,
                    OffsetY = oy,
                    RotationRadians = giantRotation,
                    Kind = AsteroidRockKind.Giant,
                    IsOre = true,
                    OreName = giantOre,
                    RuleId = GiantRuleIdFor(giantOre),
                    SpawnRadiusMeters = GiantSpawnRadiusMeters,
                    IsGiant = true
                };
                accepted.Add(giantSpec);
                specs.Add(giantSpec);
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
            return GiantRuleIdFor(oreName);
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

    private static string[] BuildGiantRuleIds()
    {
        var ids = new string[Ores.Length];
        for (int i = 0; i < Ores.Length; i++)
        {
            ids[i] = GiantRulePrefix + Ores[i];
        }
        return ids;
    }

    public static bool IsKnownOre(string? ore)
    {
        if (string.IsNullOrEmpty(ore)) return false;
        for (int i = 0; i < Ores.Length; i++)
        {
            if (string.Equals(Ores[i], ore, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public static string GiantRuleIdFor(string? ore)
    {
        return GiantRulePrefix + (IsKnownOre(ore) ? ore : Ores[0]);
    }

    /// <summary>Largest radial offset of the giant center from the field center while its SpawnRadius body plus the fit margin stays inside field.RadiusMeters.</summary>
    public static float GiantMaxOffset(AsteroidFieldRecord field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        float fit = field.RadiusMeters - GiantSpawnRadiusMeters - GiantFitMarginMeters;
        float fraction = GiantMaxOffsetFraction * field.RadiusMeters;
        float max = fit < fraction ? fit : fraction;
        return max > 0f ? max : 0f;
    }

    /// <summary>True when the field can host the 7.3 giant (its 792 m body stays inside field.RadiusMeters).</summary>
    public static bool GiantFitsField(AsteroidFieldRecord field)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (field.RadiusMeters < GiantSpawnRadiusMeters + GiantFitMarginMeters) return false;
        return GiantMaxOffset(field) + GiantSpawnRadiusMeters <= field.RadiusMeters + 1e-3f;
    }

    /// <summary>ShipRules.ID expected on the spawned Ship for this layout rock (giants use custom 14x asteroid rules).</summary>
    public static string ShipRulesIdFor(AsteroidRockSpec? spec)
    {
        return spec != null && spec.IsGiant ? GiantShipRulesId : RegularShipRulesId;
    }

    /// <summary>
    /// 7.3 adoption check: a saved tagged rock is adopted only when its ShipRules.ID matches the
    /// layout rock kind (old cosmoteer.megaroid giants are stale) and it sits within tolerance of
    /// the current layout position (layout 7.3 shifted rocks, so old saves re-LOD once).
    /// </summary>
    public static bool MatchesSavedRock(AsteroidRockSpec spec, string? shipRulesId, WorldVector2 position, WorldVector2 layoutPos, float toleranceMeters)
    {
        if (spec == null) throw new ArgumentNullException(nameof(spec));
        if (float.IsNaN(toleranceMeters) || float.IsInfinity(toleranceMeters) || toleranceMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(toleranceMeters), "Tolerance must be finite and non-negative.");
        }
        if (!string.Equals(shipRulesId, ShipRulesIdFor(spec), StringComparison.Ordinal))
        {
            return false;
        }
        float dx = layoutPos.X - position.X;
        float dy = layoutPos.Y - position.Y;
        return dx * dx + dy * dy <= toleranceMeters * toleranceMeters;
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
        return TryMatchTaggedRock(rocks, field, rockIndex, position, toleranceMeters, out rock);
    }

    /// <summary>
    /// Same tagged-rock check as <see cref="TryMatchTaggedRock(ulong, IReadOnlyList{AsteroidFieldRecord}, int, int, WorldVector2, float, out AsteroidRockSpec?)"/>
    /// but against an already generated layout, so LOD adoption does not regenerate the field.
    /// </summary>
    public static bool TryMatchTaggedRock(IReadOnlyList<AsteroidRockSpec> layout, AsteroidFieldRecord field, int rockIndex,
        WorldVector2 position, float toleranceMeters, out AsteroidRockSpec? rock)
    {
        if (layout == null) throw new ArgumentNullException(nameof(layout));
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (float.IsNaN(toleranceMeters) || float.IsInfinity(toleranceMeters) || toleranceMeters < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(toleranceMeters), "Tolerance must be finite and non-negative.");
        }
        rock = null;
        for (int i = 0; i < layout.Count; i++)
        {
            AsteroidRockSpec spec = layout[i];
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

/// <summary>
/// Pure LOD/spawn rules shared by the runtime LOD, the multiplayer fallback spawner and tests.
/// Rocks are budgeted in slots: a regular rock takes 1 slot, the 7.3 giant ore asteroid takes 8
/// slots, and a giant is deferred to a later pass when the remaining slots cannot fit it.
/// </summary>
public static class AsteroidLodRules
{
    public const int ActiveRockSlots = 80;
    public const int RegularSlotWeight = 1;
    public const int GiantSlotWeight = 8;
    public const float FastSpeedThresholdMetersPerSecond = 300f;
    public const float VeryFastSpeedThresholdMetersPerSecond = 600f;
    public const float LeadSeconds = 0.5f;
    public const float MaxLeadMeters = 2500f;
    public const float ObserverDebandMeters = 1000f;
    public const float FieldCombatRadiusMeters = 8000f;

    private const ulong RockSeedSalt = 0xD1B54A32D192ED03UL;
    private const ulong RockIndexSalt = 0xBF58476D1CE4E5B9UL;

    public static int SlotWeight(AsteroidRockSpec? spec)
    {
        return spec != null && spec.IsGiant ? GiantSlotWeight : RegularSlotWeight;
    }

    public static int RemainingSlots(int activeSlots)
    {
        int room = ActiveRockSlots - Math.Max(0, activeSlots);
        return room > 0 ? room : 0;
    }

    public static bool CanFit(int activeSlots, AsteroidRockSpec? spec)
    {
        return Math.Max(0, activeSlots) + SlotWeight(spec) <= ActiveRockSlots;
    }

    public static int BatchMultiplier(float speedMetersPerSecond)
    {
        if (speedMetersPerSecond > VeryFastSpeedThresholdMetersPerSecond) return 4;
        if (speedMetersPerSecond > FastSpeedThresholdMetersPerSecond) return 2;
        return 1;
    }

    public static int SpawnBatchSlots(float speedMetersPerSecond, int baseBatch, int roomSlots)
    {
        if (baseBatch <= 0 || roomSlots <= 0) return 0;
        int wanted = baseBatch * BatchMultiplier(speedMetersPerSecond);
        return wanted < roomSlots ? wanted : roomSlots;
    }

    public static float LeadRadiusMeters(float speedMetersPerSecond, float activeRadiusMeters)
    {
        float speed = speedMetersPerSecond > 0f ? speedMetersPerSecond : 0f;
        float lead = speed * LeadSeconds;
        if (lead > MaxLeadMeters) lead = MaxLeadMeters;
        if (lead < 0f || float.IsNaN(lead)) lead = 0f;
        return activeRadiusMeters + lead;
    }

    /// <summary>Dedicated deterministic RNG seed per rock: independent of the game's sim.Rand stream.</summary>
    public static ulong RockSeed(ulong worldSeed, int fieldId, int rockIndex)
    {
        ulong mixed = worldSeed
            ^ ((ulong)(uint)fieldId * 0x9E3779B97F4A7C15UL)
            ^ ((ulong)(uint)rockIndex * RockIndexSalt)
            ^ RockSeedSalt;
        return new SplitMix64(mixed).NextUInt64();
    }

    /// <summary>
    /// Multiplayer fallback plan (stage 13 keeps LOD off): the first regular (non-giant) rocks of
    /// each field layout, capped by rocksPerField and maxTotal. Giants are single-player LOD/stage 13
    /// in multiplayer.
    /// </summary>
    public static List<(int FieldId, AsteroidRockSpec Spec)> PlanFallbackRocks(ulong worldSeed, IReadOnlyList<AsteroidFieldRecord> fields,
        int rocksPerField, int maxTotal)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        if (rocksPerField < 0) throw new ArgumentOutOfRangeException(nameof(rocksPerField));
        if (maxTotal < 0) throw new ArgumentOutOfRangeException(nameof(maxTotal));
        var result = new List<(int FieldId, AsteroidRockSpec Spec)>();
        int remaining = maxTotal;
        for (int i = 0; i < fields.Count && remaining > 0; i++)
        {
            AsteroidFieldRecord field = fields[i];
            if (rocksPerField <= 0) continue;
            int take = Math.Min(rocksPerField, remaining);
            List<AsteroidRockSpec> layout = AsteroidFieldLayout.Generate(worldSeed, field);
            int taken = 0;
            for (int j = 0; j < layout.Count && taken < take; j++)
            {
                AsteroidRockSpec spec = layout[j];
                if (spec.IsGiant)
                {
                    continue;
                }
                result.Add((field.Id, spec));
                taken++;
                remaining--;
            }
        }
        return result;
    }
}
