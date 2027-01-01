using System;
using System.Collections.Generic;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Convoys;

/// <summary>
/// 8.3: deterministic convoy helpers - composition, roll, ship/convoy factory shared by initializer and
/// replenishment. No game references.
/// </summary>
public static class ConvoyRules
{
    public const ulong SaltComposeTransports = 0xC0A01UL;
    public const ulong SaltComposeEscorts = 0xC0A02UL;
    public const ulong SaltPlanTrip = 0xC0A03UL;
    public const ulong SaltTransitRaid = 0xC0A04UL;
    public const ulong SaltShipLoss = 0xC0A05UL;
    public const ulong SaltBattleRaid = 0xC0A06UL;
    public const ulong SaltOrderKind = 0xC0A07UL;
    public const ulong SaltSuperEngine = 0xC0A20UL;

    /// <summary>8.5 (Q118): abstract convoy speed with the super-engine module (clamped multiplier).</summary>
    public static float SpeedWithSuperEngine(ConvoyRecord? convoy, float baseSpeed, StrategyTuning? tuning)
    {
        return baseSpeed * SuperEngineFactor(convoy, tuning);
    }

    public static float SuperEngineFactor(ConvoyRecord? convoy, StrategyTuning? tuning)
    {
        if (convoy == null || !convoy.HasSuperEngine) return 1f;
        float mult = tuning != null ? tuning.ConvoySuperEngineSpeedMultiplier : 2f;
        if (!float.IsFinite(mult)) return 1f;
        return Math.Clamp(mult, 1f, 10f);
    }

    /// <summary>8.5 (Q118): trip fuel/supplies multiplier for a super-engine convoy.</summary>
    public static float SupplyFactor(ConvoyRecord? convoy, StrategyTuning? tuning)
    {
        if (convoy == null || !convoy.HasSuperEngine) return 1f;
        float mult = tuning != null ? tuning.ConvoySuperEngineSupplyMultiplier : 2f;
        if (!float.IsFinite(mult)) return 1f;
        return Math.Clamp(mult, 1f, 10f);
    }

    /// <summary>Uniform 64-bit roll bound to (seed, tick, a, b, salt). Deterministic, sign-safe casts.</summary>
    public static ulong Roll(ulong seed, long tick, int a, int b, ulong salt)
    {
        ulong mixed = seed ^ (ulong)tick ^ ((ulong)(uint)a << 1) ^ ((ulong)(uint)b << 21) ^ salt;
        return new SplitMix64(mixed).NextUInt64();
    }

    public static bool Chance(ulong seed, long tick, int a, int b, ulong salt, float probability)
    {
        if (!float.IsFinite(probability) || probability <= 0f) return false;
        if (probability >= 1f) return true;
        ulong roll = Roll(seed, tick, a, b, salt);
        double unit = (roll >> 11) * (1.0 / 9007199254740992.0);
        return unit < probability;
    }

    public static ConvoyComposition Compose(ulong seed, long tick, int stationId, StrategyTuning tuning)
    {
        StrategyTuning t = tuning ?? new StrategyTuning();
        int minT = Math.Max(1, t.ConvoyMinTransports);
        int maxT = Math.Max(minT, t.ConvoyMaxTransports);
        int minE = Math.Max(1, t.ConvoyMinEscorts);
        int maxE = Math.Max(minE, t.ConvoyMaxEscorts);
        int transports = minT + (int)(Roll(seed, tick, stationId, 0, SaltComposeTransports) % (ulong)(maxT - minT + 1));
        int escorts = minE + (int)(Roll(seed, tick, stationId, 1, SaltComposeEscorts) % (ulong)(maxE - minE + 1));
        return new ConvoyComposition(transports, escorts);
    }

    public static float CargoCapacity(ConvoyComposition comp)
    {
        return StrategyConstants.ConvoyHoldPerTransport * Math.Max(1, comp.Transports);
    }

    /// <summary>Builds one blueprint-only ship record (same fields as StrategyInitializer.NewShip) using rng for the blueprint.</summary>
    public static ShipRecord CreateShipRecord(ref int shipId, SplitMix64 rng, int factionId, ShipRole role, ShipClass shipClass, WorldVector2 pos)
    {
        return CreateShipRecord(ref shipId, rng, factionId, role, shipClass, pos, blueprintId: null);
    }

    /// <summary>
    /// 8.4: optional explicit blueprint (already validated by the caller, e.g. the player company);
    /// null/empty falls back to the deterministic rng pick.
    /// </summary>
    public static ShipRecord CreateShipRecord(ref int shipId, SplitMix64 rng, int factionId, ShipRole role, ShipClass shipClass, WorldVector2 pos, string? blueprintId)
    {
        string blueprintFaction = StrategyFactions.BlueprintFactionFor(factionId);
        string blueprint = !string.IsNullOrEmpty(blueprintId)
            ? blueprintId!
            : role == ShipRole.Escort
                ? BlueprintCatalog.PickEscort(blueprintFaction, rng.NextUInt64())
                : role is ShipRole.Transport or ShipRole.Miner
                    ? BlueprintCatalog.Pick(blueprintFaction, ShipClass.Civilian, rng.NextUInt64())
                    : BlueprintCatalog.Pick(blueprintFaction, shipClass, rng.NextUInt64());
        int id = shipId++;
        return new ShipRecord
        {
            Id = id,
            BlueprintId = blueprint,
            Role = role,
            FactionId = factionId,
            Class = shipClass,
            Position = pos,
            HealthFraction = 1f,
            Crew = -1,
            Supplies = 100f,
            Ammo = 100f,
            Fuel = 100f,
            Energy = 100f
        };
    }

    public static List<ShipRecord> CreateShips(ref int shipId, SplitMix64 rng, int factionId, ConvoyComposition comp, WorldVector2 pos)
    {
        return CreateShips(ref shipId, rng, factionId, comp, pos, transportBlueprintId: null, escortBlueprintId: null);
    }

    public static List<ShipRecord> CreateShips(ref int shipId, SplitMix64 rng, int factionId, ConvoyComposition comp, WorldVector2 pos, string? transportBlueprintId, string? escortBlueprintId)
    {
        var ships = new List<ShipRecord>(comp.Transports + comp.Escorts);
        for (int i = 0; i < comp.Transports; i++)
        {
            ships.Add(CreateShipRecord(ref shipId, rng, factionId, ShipRole.Transport, ShipClass.Civilian, pos, transportBlueprintId));
        }
        for (int i = 0; i < comp.Escorts; i++)
        {
            ships.Add(CreateShipRecord(ref shipId, rng, factionId, ShipRole.Escort, ShipClass.Medium, pos, escortBlueprintId));
        }
        ships.Sort((a, b) => a.Id.CompareTo(b.Id));
        return ships;
    }

    public static ConvoyRecord CreateConvoyRecord(StrategyState state, StationRecord station, ConvoyKind kind, ConvoyComposition comp, ulong rngSeed)
    {
        return CreateConvoyRecord(state, station, kind, comp, rngSeed, station.FactionId, transportBlueprintId: null, escortBlueprintId: null);
    }

    /// <summary>
    /// 8.4: factory with an explicit ship/convoy faction (the player company builds Coalition A ships
    /// and blueprints even at neutral faction 3/4/5 stations) and optional explicit blueprints.
    /// </summary>
    public static ConvoyRecord CreateConvoyRecord(StrategyState state, StationRecord station, ConvoyKind kind, ConvoyComposition comp, ulong rngSeed, int factionId, string? transportBlueprintId = null, string? escortBlueprintId = null)
    {
        int shipId = state.NextShipId;
        var rng = new SplitMix64(rngSeed);
        List<ShipRecord> ships = CreateShips(ref shipId, rng, factionId, comp, station.Position, transportBlueprintId, escortBlueprintId);
        state.NextShipId = shipId;
        var convoy = new ConvoyRecord
        {
            Id = state.NextConvoyId++,
            FactionId = factionId,
            Kind = kind,
            Position = station.Position,
            FromStationId = station.Id,
            ToStationId = station.Id,
            FieldId = 0,
            State = ConvoyState.Loading,
            StateTicks = 0,
            Ships = ships
        };
        return convoy;
    }

    public static int InsertConvoySorted(StrategyState state, ConvoyRecord convoy)
    {
        int insertAt = state.Convoys.Count;
        while (insertAt > 0 && state.Convoys[insertAt - 1] != null && state.Convoys[insertAt - 1].Id > convoy.Id) insertAt--;
        state.Convoys.Insert(insertAt, convoy);
        return insertAt;
    }
}
