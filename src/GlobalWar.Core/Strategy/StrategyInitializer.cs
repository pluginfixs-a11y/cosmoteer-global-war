using System;
using System.Collections.Generic;
using System.Linq;
using GlobalWar.Core.Economy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

public static class StrategyInitializer
{
    public const ulong Salt = 0x5354524154454735UL;
    public const int LargeFleetsPerSide = 12;
    public const int MediumFleetsPerSide = 32;
    public const int SmallFleetsPerSide = 64;
    public const int StationsPerSide = 104;
    public const int ConvoysPerSide = 32;
    public const int MiningConvoysPerSide = 2;
    public const int PirateFleets = 16;
    public const int PirateBases = 8;
    public const int TraderConvoys = 8;

    public const float MaxPositionFraction = 0.9f;
    public static readonly string[] Goods = { "iron", "copper", "carbon", "gold", "tritanium", "sulfur", "uranium", "hyperium" };
    public static readonly string[] StationStock = { "supplies", "ammo", "fuel", "iron", "copper", "carbon" };
    /// <summary>8.2 (Q68 D): trade convoys carry all station stock categories: supplies/ammo/fuel + 8 goods (11 keys).</summary>
    public static readonly string[] TradeGoods = { "supplies", "ammo", "fuel", "iron", "copper", "carbon", "gold", "tritanium", "sulfur", "uranium", "hyperium" };

    public static StrategyState Create(ulong seed, float radius, WorldModel world)
    {
        if (world == null)
        {
            throw new ArgumentNullException(nameof(world));
        }
        if (world.Seed != seed)
        {
            throw new ArgumentException("World seed does not match strategy seed");
        }
        if (MathF.Abs(world.RadiusMeters - radius) > 1f)
        {
            throw new ArgumentException("World radius does not match strategy radius");
        }
        float maxR = radius * MaxPositionFraction;
        var rng = new SplitMix64(seed ^ Salt);
        var state = new StrategyState { Version = 1, Seed = seed, Tick = 0 };

        int stationId = 20000;
        int fleetId = 1;
        int convoyId = 10000;
        int shipId = 100000;

        // Stations: world strategic points first, then procedural to reach StationsPerSide per coalition.
        var stationsByFaction = new Dictionary<int, List<StationRecord>>();
        foreach (int faction in new[] { 0, 1 })
        {
            var list = new List<StationRecord>();
            foreach (StrategicPoint point in world.StrategicPoints.Where(p => p.FactionId == faction).OrderBy(p => p.Id))
            {
                var record = new StationRecord
                {
                    Id = stationId++,
                    StrategicPointId = point.Id,
                    Kind = point.Kind,
                    FactionId = faction,
                    Position = point.Position,
                    RadiusMeters = point.RadiusMeters,
                    Health = 1f,
                    Inventory = NewStationInventory()
                };
                list.Add(record);
            }
            var extraKinds = new[] { StrategicPointKind.Station, StrategicPointKind.Base, StrategicPointKind.Hub, StrategicPointKind.Shipyard, StrategicPointKind.RadarTower, StrategicPointKind.Deposit };
            int extraIndex = 0;
            while (list.Count < StationsPerSide)
            {
                WorldVector2 pos = SampleStationPosition(rng, radius, maxR, list, world);
                var record = new StationRecord
                {
                    Id = stationId++,
                    StrategicPointId = null,
                    Kind = extraKinds[extraIndex % extraKinds.Length],
                    FactionId = faction,
                    Position = pos,
                    RadiusMeters = 800f,
                    Health = 1f,
                    Inventory = NewStationInventory()
                };
                extraIndex++;
                list.Add(record);
            }
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            stationsByFaction[faction] = list;
            state.Stations.AddRange(list);
        }

        // Pirate bases near asteroid fields. If a field has no free ring spot, try the next field in
        // the deterministic order (at 100k worlds some fields are boxed in by bodies/stations).
        var fieldOrder = Enumerable.Range(0, world.AsteroidFields.Count).OrderBy(i => HashIndex(seed, i, 1)).ThenBy(i => i).ToList();
        var pirateBases = new List<StationRecord>();
        for (int oi = 0; oi < fieldOrder.Count && pirateBases.Count < PirateBases; oi++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[fieldOrder[oi]];
            // Bases sit just outside the rock field (pirates still live in fields with their fleets,
            // but a base must not coincide with asteroid rocks, bodies, other fields or stations).
            if (!TrySampleBasePosition(rng, field, maxR, state.Stations, world, out WorldVector2 pos))
            {
                continue;
            }
            var record = new StationRecord
            {
                Id = stationId++,
                StrategicPointId = null,
                Kind = StrategicPointKind.Base,
                FactionId = StrategyFactions.Pirates,
                Position = pos,
                RadiusMeters = 800f,
                Health = 1f,
                Inventory = NewStationInventory()
            };
            pirateBases.Add(record);
            state.Stations.Add(record);
        }
        if (pirateBases.Count < Math.Min(PirateBases, fieldOrder.Count))
        {
            throw new InvalidOperationException("StrategyInitializer: no free pirate base positions (" + pirateBases.Count + "/" + PirateBases + ")");
        }

        // Fleets per coalition.
        foreach (int faction in new[] { 0, 1 })
        {
            List<StationRecord> own = stationsByFaction[faction];
            for (int i = 0; i < LargeFleetsPerSide + MediumFleetsPerSide + SmallFleetsPerSide; i++)
            {
                FleetKind kind = i < LargeFleetsPerSide ? FleetKind.Large
                    : i < LargeFleetsPerSide + MediumFleetsPerSide ? FleetKind.Medium
                    : FleetKind.Small;
                StationRecord home = own[rng.NextInt(0, own.Count)];
                WorldVector2 rawFleetPos = ClampToDisk(home.Position + WorldVector2.FromPolar(rng.NextFloat(0f, MathF.PI * 2f), rng.NextFloat(2000f, 9000f)), maxR);
                WorldVector2 pos = EnsureCoalitionFleetPosition(rawFleetPos, home.Position, world, maxR);
                var fleet = new FleetRecord
                {
                    Id = fleetId++,
                    FactionId = faction,
                    Kind = kind,
                    Position = pos,
                    PatrolCenter = pos,
                    HomeStationId = home.Id,
                    State = FleetState.Patrol
                };
                int combatCount = kind == FleetKind.Large ? 12 : kind == FleetKind.Medium ? 6 : 3 + rng.NextInt(0, 3);
                ShipClass combatClass = kind == FleetKind.Large ? ShipClass.Large : kind == FleetKind.Medium ? ShipClass.Medium : ShipClass.Small;
                for (int c = 0; c < combatCount; c++)
                {
                    fleet.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Combat, combatClass, pos));
                }
                if (kind == FleetKind.Large || kind == FleetKind.Medium)
                {
                    int escortCount = kind == FleetKind.Large ? 2 : 2;
                    for (int e = 0; e < escortCount; e++)
                    {
                        fleet.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Escort, ShipClass.Medium, pos));
                    }
                }
                if (kind == FleetKind.Large)
                {
                    for (int t = 0; t < 2; t++)
                    {
                        fleet.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Transport, ShipClass.Civilian, pos));
                    }
                }
                fleet.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
                state.Fleets.Add(fleet);
            }
        }

        // Home guard: first Medium fleet of coalition A near HomeSpawn (materialized in a new game).
        FleetRecord homeGuard = state.Fleets.First(f => f.FactionId == StrategyFactions.CoalitionA && f.Kind == FleetKind.Medium);
        StationRecord homeStationA = stationsByFaction[StrategyFactions.CoalitionA].OrderBy(s => s.Position.DistanceSquaredTo(world.HomeSpawn)).ThenBy(s => s.Id).First();
        WorldVector2 guardPos = ClampToDisk(world.HomeSpawn + WorldVector2.FromPolar(0.7f, 16000f), maxR);
        if (!IsOpenFleetPosition(guardPos, world, maxR))
        {
            guardPos = FindOpenFleetPositionAround(world.HomeSpawn, world, maxR, 16000f, 60000f, 2000f);
        }
        homeGuard.HomeStationId = homeStationA.Id;
        homeGuard.Position = guardPos;
        homeGuard.PatrolCenter = guardPos;
        foreach (ShipRecord ship in homeGuard.Ships)
        {
            ship.Position = guardPos;
        }

        // Convoys per coalition.
        foreach (int faction in new[] { 0, 1 })
        {
            List<StationRecord> own = stationsByFaction[faction];
            for (int i = 0; i < ConvoysPerSide; i++)
            {
                StationRecord from = own[rng.NextInt(0, own.Count)];
                StationRecord to = own[rng.NextInt(0, own.Count)];
                int guard = 0;
                while (to.Id == from.Id && guard++ < 16)
                {
                    to = own[rng.NextInt(0, own.Count)];
                }
                if (to.Id == from.Id)
                {
                    to = own[(own.IndexOf(from) + 1) % own.Count];
                }
                var convoy = new ConvoyRecord
                {
                    Id = convoyId++,
                    FactionId = faction,
                    Kind = ConvoyKind.Trade,
                    Position = from.Position,
                    FromStationId = from.Id,
                    ToStationId = to.Id,
                    State = ConvoyState.Loading,
                    StateTicks = rng.NextInt(0, 30)
                };
                for (int t = 0; t < 4; t++)
                {
                    convoy.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Transport, ShipClass.Civilian, from.Position));
                }
                for (int e = 0; e < 2; e++)
                {
                    convoy.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Escort, ShipClass.Medium, from.Position));
                }
                convoy.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
                state.Convoys.Add(convoy);
            }
            // A valid world model may have no asteroid fields at all: skip mining convoys instead of dividing by zero.
            for (int i = 0; i < MiningConvoysPerSide && world.AsteroidFields.Count > 0; i++)
            {
                AsteroidFieldRecord field = world.AsteroidFields[rng.NextInt(0, world.AsteroidFields.Count)];
                StationRecord from = own.OrderBy(s => s.Position.DistanceSquaredTo(field.Position)).ThenBy(s => s.Id).First();
                var convoy = new ConvoyRecord
                {
                    Id = convoyId++,
                    FactionId = faction,
                    Kind = ConvoyKind.Mining,
                    Position = from.Position,
                    FromStationId = from.Id,
                    ToStationId = from.Id,
                    FieldId = field.Id,
                    State = ConvoyState.EnRoute,
                    StateTicks = 0
                };
                for (int t = 0; t < 2; t++)
                {
                    convoy.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Transport, ShipClass.Civilian, from.Position));
                }
                for (int e = 0; e < 2; e++)
                {
                    convoy.Ships.Add(NewShip(ref shipId, seed, rng, faction, ShipRole.Escort, ShipClass.Medium, from.Position));
                }
                convoy.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
                state.Convoys.Add(convoy);
            }
        }

        // First trade convoy of coalition A near HomeSpawn.
        ConvoyRecord homeConvoy = state.Convoys.First(c => c.FactionId == StrategyFactions.CoalitionA && c.Kind == ConvoyKind.Trade);
        List<StationRecord> nearHome = stationsByFaction[StrategyFactions.CoalitionA].OrderBy(s => s.Position.DistanceSquaredTo(world.HomeSpawn)).ThenBy(s => s.Id).Take(2).ToList();
        // 7.2 bugfix: place the first trade convoy radially outward from HomeSpawn so it can never
        // start inside the 30 km sun heat zone (HomeSpawn >= 41 km, convoy = +20 km outward).
        WorldVector2 homeRadial = world.HomeSpawn.Normalized();
        WorldVector2 convoyPos = ClampToDisk(world.HomeSpawn + homeRadial * 20000f, maxR);
        if (!IsOpenFleetPosition(convoyPos, world, maxR))
        {
            convoyPos = FindOpenFleetPositionAround(world.HomeSpawn, world, maxR, 15000f, 60000f, 2500f);
        }
        homeConvoy.FromStationId = nearHome[0].Id;
        homeConvoy.ToStationId = nearHome[^1].Id;
        homeConvoy.Position = convoyPos;
        homeConvoy.State = ConvoyState.EnRoute;
        homeConvoy.StateTicks = 0;
        foreach (ShipRecord ship in homeConvoy.Ships)
        {
            ship.Position = convoyPos;
        }

        // Pirates: 16 fleets in 16 fields (after bases in the ordering). No fields/bases -> no pirate fleets.
        for (int i = 0; i < PirateFleets && fieldOrder.Count > 0 && pirateBases.Count > 0; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[fieldOrder[(i + PirateBases) % fieldOrder.Count]];
            // Pirates spawn near their field on purpose (inside on large radii; small 100k fields are smaller than minDist),
            // but never inside the giant-asteroid slot:
            // giant center is within GiantMaxOffset of the field center, its spawn radius is 792 m,
            // plus formation/blocking safety for fleet materialization.
            float minDist = MathF.Max(2000f, AsteroidFieldLayout.GiantMaxOffset(field) + AsteroidFieldLayout.GiantSpawnRadiusMeters + 1600f);
            float maxDist = MathF.Max(minDist + 500f, 4000f);
            WorldVector2 rawPiratePos = ClampToDisk(field.Position + WorldVector2.FromPolar(rng.NextFloat(0f, MathF.PI * 2f), rng.NextFloat(minDist, maxDist)), maxR);
            WorldVector2 pos = EnsurePirateFleetPosition(rawPiratePos, field, minDist, maxDist, world, maxR, state.Stations);
            var fleet = new FleetRecord
            {
                Id = fleetId++,
                FactionId = StrategyFactions.Pirates,
                Kind = FleetKind.Pirate,
                Position = pos,
                PatrolCenter = pos,
                HomeStationId = pirateBases[i % pirateBases.Count].Id,
                State = FleetState.Patrol
            };
            int count = 4 + rng.NextInt(0, 5);
            for (int s = 0; s < count; s++)
            {
                ShipClass cls = s % 2 == 0 && count >= 6 ? ShipClass.Medium : ShipClass.Small;
                fleet.Ships.Add(NewShip(ref shipId, seed, rng, StrategyFactions.Pirates, ShipRole.Combat, cls, pos));
            }
            fleet.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
            state.Fleets.Add(fleet);
        }

        // Traders: 8 convoys.
        List<StationRecord> tradeStations = state.Stations.Where(s => s.FactionId == 0 || s.FactionId == 1).OrderBy(s => s.Id).ToList();
        for (int i = 0; i < TraderConvoys; i++)
        {
            StationRecord from = tradeStations[rng.NextInt(0, tradeStations.Count)];
            StationRecord to = tradeStations[rng.NextInt(0, tradeStations.Count)];
            if (to.Id == from.Id)
            {
                to = tradeStations[(tradeStations.IndexOf(from) + 1) % tradeStations.Count];
            }
            var convoy = new ConvoyRecord
            {
                Id = convoyId++,
                FactionId = StrategyFactions.Traders,
                Kind = ConvoyKind.Trade,
                Position = from.Position,
                FromStationId = from.Id,
                ToStationId = to.Id,
                State = ConvoyState.Loading,
                StateTicks = rng.NextInt(0, 30)
            };
            for (int t = 0; t < 3; t++)
            {
                convoy.Ships.Add(NewShip(ref shipId, seed, rng, StrategyFactions.Traders, ShipRole.Transport, ShipClass.Civilian, from.Position));
            }
            for (int e = 0; e < 2; e++)
            {
                convoy.Ships.Add(NewShip(ref shipId, seed, rng, StrategyFactions.Traders, ShipRole.Escort, ShipClass.Medium, from.Position));
            }
            convoy.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
            state.Convoys.Add(convoy);
        }

        // Fleet / convoy position sync (ships follow their unit position at start).
        foreach (FleetRecord fleet in state.Fleets)
        {
            foreach (ShipRecord ship in fleet.Ships)
            {
                ship.Position = fleet.Position;
            }
        }
        foreach (ConvoyRecord convoy in state.Convoys)
        {
            foreach (ShipRecord ship in convoy.Ships)
            {
                ship.Position = convoy.Position;
            }
        }

        // Sectors from world control.
        foreach (HexSectorState sector in world.Sectors.OrderBy(s => s.Q).ThenBy(s => s.R))
        {
            int owner = -1;
            foreach (KeyValuePair<int, float> kv in sector.ControlByFaction.OrderBy(k => k.Key))
            {
                if (kv.Value >= SectorControlRules.ControlledThreshold)
                {
                    owner = kv.Key;
                    break;
                }
            }
            state.Sectors.Add(new SectorState { Q = sector.Q, R = sector.R, OwnerFactionId = owner });
        }

        // Sort everything deterministically.
        state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        state.Convoys.Sort((a, b) => a.Id.CompareTo(b.Id));
        state.Stations.Sort((a, b) => a.Id.CompareTo(b.Id));
        state.Sectors.Sort((a, b) => a.Q != b.Q ? a.Q.CompareTo(b.Q) : a.R.CompareTo(b.R));
        state.Factions = GlobalWar.Core.Factions.FactionState.CreateInitial();
        state.Tuning = new StrategyTuning();
        state.War = new GlobalWar.Core.War.WarState();
        GlobalWar.Core.Territory.TerritoryState.Initialize(state, world);
        state.NextFleetId = fleetId;
        state.NextConvoyId = convoyId;
        state.NextStationId = stationId;
        state.NextShipId = shipId;
        DepositRules.EnsureDeposits(state, world, state.Tuning);
        state.Tunnels = GlobalWar.Core.Tunnels.TunnelSim.InitialRecords(world);
        GlobalWar.Core.Tunnels.TunnelSim.InitializeFromStations(state, world, state.Tuning);
        // 8.4: Core company wallet starts at CompanyStartMoney (runtime Main adopts PlayerState.Money;
        // GlobalWarStateRules.CreateNew zeroes it for non-Main modes before ValidateState).
        state.Company = new GlobalWar.Core.Company.CompanyState { Money = state.Tuning.CompanyStartMoney };
        return state;
    }

    public static SortedDictionary<string, float> NewStationInventory()
    {
        var inventory = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (string key in StationStock)
        {
            inventory[key] = 1000f;
        }
        foreach (string key in Goods)
        {
            if (!inventory.ContainsKey(key))
            {
                inventory[key] = 200f;
            }
        }
        return inventory;
    }

    internal static ShipRecord NewShip(ref int shipId, ulong seed, SplitMix64 rng, int factionId, ShipRole role, ShipClass shipClass, WorldVector2 pos)
    {
        string blueprintFaction = StrategyFactions.BlueprintFactionFor(factionId);
        string blueprint = role == ShipRole.Escort
            ? BlueprintCatalog.PickEscort(blueprintFaction, rng.NextUInt64())
            : role is ShipRole.Transport or ShipRole.Miner
                ? BlueprintCatalog.Pick(blueprintFaction, ShipClass.Civilian, rng.NextUInt64())
                : BlueprintCatalog.Pick(blueprintFaction, shipClass, rng.NextUInt64());
        // 7.5: strategic records are blueprint-only summaries (no real ship yet): Crew = -1 (unknown)
        // so the first blueprint materialization keeps the full crew spawned by LoadFullShip. An abstract
        // 6/20/60 value trimmed real ships (260-298 crew for a Large) below their command points, leaving
        // materialized fleets unable to execute Move/Attack commands. Real crew counts are captured into
        // the record on the first live summary refresh / dematerialization.
        const int crew = -1;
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
            Crew = crew,
            Supplies = 100f,
            Ammo = 100f,
            Fuel = 100f,
            Energy = 100f
        };
    }

    private static bool HasStationClearance(WorldVector2 pos, List<StationRecord> existing, WorldModel world, int ownFieldId)
    {
        if (pos.Length < WorldGenerator.SunSafeRadiusMeters)
        {
            return false;
        }
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].Position.DistanceSquaredTo(pos) < 5000f * 5000f)
            {
                return false;
            }
        }
        foreach (CelestialBody body in world.CelestialBodies)
        {
            if (body.Position.DistanceTo(pos) < body.RadiusMeters + 3000f)
            {
                return false;
            }
        }
        foreach (AsteroidFieldRecord field in world.AsteroidFields)
        {
            float gap = field.Id == ownFieldId ? 1500f : 4000f;
            if (field.Position.DistanceTo(pos) < field.RadiusMeters + gap)
            {
                return false;
            }
        }
        return true;
    }

    private const float FleetFieldGapMeters = 1500f;
    private const float FleetBodyGapMeters = 1500f;

    /// <summary>Open space for coalition fleets/convoys: sun-safe, inside the playable disk, clear of fields and bodies.</summary>
    private static bool IsOpenFleetPosition(WorldVector2 pos, WorldModel world, float maxR)
    {
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y)) return false;
        float len = pos.Length;
        if (len < WorldGenerator.SunSafeRadiusMeters || len > maxR + 0.01f) return false;
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            if (body.Position.DistanceTo(pos) < body.RadiusMeters + FleetBodyGapMeters) return false;
        }
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            if (field.Position.DistanceTo(pos) < field.RadiusMeters + FleetFieldGapMeters) return false;
        }
        return true;
    }

    private static WorldVector2 EnsureCoalitionFleetPosition(WorldVector2 preferred, WorldVector2 home, WorldModel world, float maxR)
    {
        if (IsOpenFleetPosition(preferred, world, maxR)) return preferred;
        return FindOpenFleetPositionAround(home, world, maxR, 2000f, 9000f, 1000f);
    }

    /// <summary>Deterministic ring search (no rng draws) used only when the preferred start point is blocked.</summary>
    private static WorldVector2 FindOpenFleetPositionAround(WorldVector2 center, WorldModel world, float maxR, float minDist, float maxDist, float stepDist)
    {
        for (float dist = minDist; dist <= maxDist + 0.01f; dist += stepDist)
        {
            for (int step = 0; step < 72; step++)
            {
                WorldVector2 candidate = ClampToDisk(center + WorldVector2.FromPolar(MathF.PI * 2f * step / 72f, dist), maxR);
                if (IsOpenFleetPosition(candidate, world, maxR)) return candidate;
            }
        }
        throw new InvalidOperationException("StrategyInitializer: no open fleet/convoy start position near " + center.X.ToString("0") + "," + center.Y.ToString("0"));
    }

    private static bool IsPirateFleetPosition(WorldVector2 pos, AsteroidFieldRecord field, float minDist, float maxDist, WorldModel world, float maxR, IReadOnlyList<StationRecord>? stations = null)
    {
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y)) return false;
        float len = pos.Length;
        if (len < WorldGenerator.SunSafeRadiusMeters || len > maxR + 0.01f) return false;
        float d = field.Position.DistanceTo(pos);
        if (d < minDist - 0.01f || d > maxDist + 0.01f) return false;
        // 7.5.1: never place a pirate fleet on top of a living station/base (100k rings overlap).
        if (stations != null)
        {
            for (int i = 0; i < stations.Count; i++)
            {
                StationRecord station = stations[i];
                if (station == null || station.DestroyedAtTick > 0 || station.Health <= 0f) continue;
                if (station.Position.DistanceTo(pos) < PirateStationGapMeters) return false;
            }
        }
        // Never start inside another field (its own giant slot lives there) or a celestial body.
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord other = world.AsteroidFields[i];
            if (other.Id == field.Id) continue;
            if (other.Position.DistanceTo(pos) < other.RadiusMeters + FleetFieldGapMeters) return false;
        }
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            if (body.Position.DistanceTo(pos) < body.RadiusMeters + FleetBodyGapMeters) return false;
        }
        return true;
    }

    private static WorldVector2 EnsurePirateFleetPosition(WorldVector2 preferred, AsteroidFieldRecord field, float minDist, float maxDist, WorldModel world, float maxR, IReadOnlyList<StationRecord>? stations = null)
    {
        if (IsPirateFleetPosition(preferred, field, minDist, maxDist, world, maxR, stations)) return preferred;
        if (TryFindPirateFleetPosition(field, world, maxR, out WorldVector2 pos, 0, stations)) return pos;
        throw new InvalidOperationException("StrategyInitializer: no pirate fleet position clear of the giant slot for field " + field.Id);
    }

    /// <summary>7.5.1: minimum gap between a pirate fleet spawn slot and a living station/base.</summary>
    public const float PirateStationGapMeters = 2000f;

    /// <summary>
    /// 7.5: deterministic ring search around a field for a pirate fleet slot (sun-safe, clear of the
    /// giant slot, other fields, celestial bodies and optionally stations/occupied points). Used by
    /// the initializer and PirateRespawnRules.
    /// </summary>
    public static bool TryFindPirateFleetPosition(AsteroidFieldRecord field, WorldModel world, float maxR, out WorldVector2 pos, int stepOffset = 0, IReadOnlyList<StationRecord>? stations = null, Func<WorldVector2, bool>? isFree = null)
    {
        pos = default;
        if (field == null || world == null) return false;
        float minDist = MathF.Max(2000f, AsteroidFieldLayout.GiantMaxOffset(field) + AsteroidFieldLayout.GiantSpawnRadiusMeters + 1600f);
        float maxDist = MathF.Max(minDist + 500f, 4000f);
        float[] radii =
        {
            minDist,
            (minDist + maxDist) * 0.5f,
            maxDist,
            (minDist * 3f + maxDist) * 0.25f,
            (minDist + maxDist * 3f) * 0.25f
        };
        int shift = ((stepOffset % 72) + 72) % 72;
        for (int ri = 0; ri < radii.Length; ri++)
        {
            for (int step = 0; step < 72; step++)
            {
                int stepIndex = (step + shift) % 72;
                WorldVector2 candidate = ClampToDisk(field.Position + WorldVector2.FromPolar(MathF.PI * 2f * stepIndex / 72f, radii[ri]), maxR);
                if (isFree != null && !isFree(candidate)) continue;
                if (IsPirateFleetPosition(candidate, field, minDist, maxDist, world, maxR, stations))
                {
                    pos = candidate;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool TrySampleBasePosition(SplitMix64 rng, AsteroidFieldRecord field, float maxR, List<StationRecord> existing, WorldModel world, out WorldVector2 result)
    {
        bool Clear(WorldVector2 pos)
        {
            return pos.Length <= maxR && HasStationClearance(pos, existing, world, field.Id);
        }
        for (int attempt = 0; attempt < 128; attempt++)
        {
            float angle = rng.NextFloat(0f, MathF.PI * 2f);
            float dist = field.RadiusMeters + rng.NextFloat(1500f, 3500f);
            WorldVector2 pos = field.Position + WorldVector2.FromPolar(angle, dist);
            if (Clear(pos))
            {
                result = pos;
                return true;
            }
        }
        // Deterministic fallback scan around the field at the required 1500..3500 m gap.
        for (int ring = 0; ring < 9; ring++)
        {
            float dist = field.RadiusMeters + 1500f + ring * 250f;
            for (int step = 0; step < 144; step++)
            {
                WorldVector2 pos = field.Position + WorldVector2.FromPolar(MathF.PI * 2f * step / 144f, dist);
                if (Clear(pos))
                {
                    result = pos;
                    return true;
                }
            }
        }
        result = default;
        return false;
    }

    private static WorldVector2 SampleStationPosition(SplitMix64 rng, float radius, float maxR, List<StationRecord> existing, WorldModel world)
    {
        bool HasClearance(WorldVector2 pos) => HasStationClearance(pos, existing, world, -1);
        for (int attempt = 0; attempt < 128; attempt++)
        {
            float angle = rng.NextFloat(0f, MathF.PI * 2f);
            float dist = rng.NextFloat(0.12f, 0.84f) * radius;
            WorldVector2 pos = WorldVector2.FromPolar(angle, dist);
            if (HasClearance(pos))
            {
                return ClampToDisk(pos, maxR);
            }
        }
        // Deterministic fallback scan on concentric rings with the same clearances; never return a
        // bare random point inside a body/field/other station.
        float minRingFraction = MathF.Max(0.15f, WorldGenerator.SunSafeRadiusMeters / radius);
        for (int ring = 0; ring < 40; ring++)
        {
            float dist = (minRingFraction + 0.025f * ring) * radius;
            if (dist > 0.84f * radius + 1f)
            {
                break;
            }
            for (int step = 0; step < 72; step++)
            {
                WorldVector2 pos = WorldVector2.FromPolar(MathF.PI * 2f * step / 72f, dist);
                if (HasClearance(pos))
                {
                    return ClampToDisk(pos, maxR);
                }
            }
        }
        throw new InvalidOperationException("StrategyInitializer: no free station position with required clearances");
    }

    public static WorldVector2 ClampToDisk(WorldVector2 pos, float maxRadius)
    {
        // T28: a non-finite position degrades to the origin instead of poisoning the record.
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y))
        {
            return default;
        }
        float len = pos.Length;
        if (len <= maxRadius || len <= 1e-6f)
        {
            return pos;
        }
        return pos * (maxRadius / len);
    }

    private static ulong HashIndex(ulong seed, int index, ulong salt)
    {
        return new SplitMix64(seed ^ (ulong)index * 0x9E3779B97F4A7C15UL ^ salt).NextUInt64();
    }
}
