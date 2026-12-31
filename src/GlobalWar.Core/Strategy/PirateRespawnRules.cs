using System;
using System.Collections.Generic;
using GlobalWar.Core.Factions;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// 7.5: pirates replenish lost fleets from living pirate bases. Deterministic, no new save fields:
/// every RespawnIntervalTicks one fleet is spawned at a field near a living base (round-robin over
/// bases by NextFleetId), while the pirate fleet count is below MaxPirateFleets. Dead bases and
/// absent fields produce no respawn.
/// 7.5.1: respawn prefers a field without a living pirate fleet, checks station clearance and
/// existing pirate fleet positions, and tries other bases/fields before giving up (no starvation).
/// </summary>
public static class PirateRespawnRules
{
    public const long RespawnIntervalTicks = 1800;
    public const int MaxPirateFleets = StrategyInitializer.PirateFleets;
    /// <summary>7.5.1: minimum gap between a new pirate fleet spawn point and existing pirate fleets.</summary>
    public const float PirateFleetSpacingMeters = 1500f;

    public static bool Tick(StrategyState state, WorldModel world, long tick)
    {
        if (state == null || world == null || tick <= 0 || tick % RespawnIntervalTicks != 0)
        {
            return false;
        }
        int pirateFleets = 0;
        var occupiedFields = new HashSet<int>();
        var piratePositions = new List<WorldVector2>();
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord existing = state.Fleets[i];
            if (existing.FactionId == FactionModel.Pirates && existing.Ships.Count > 0)
            {
                pirateFleets++;
                piratePositions.Add(existing.Position);
                AsteroidFieldRecord? nearest = NearestField(world, existing.Position);
                if (nearest != null) occupiedFields.Add(nearest.Id);
            }
        }
        if (pirateFleets >= MaxPirateFleets)
        {
            return false;
        }
        var bases = new List<StationRecord>();
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord station = state.Stations[i];
            if (station.FactionId == FactionModel.Pirates
                && station.Kind == StrategicPointKind.Base
                && station.DestroyedAtTick == 0
                && station.Health > 0f)
            {
                bases.Add(station);
            }
        }
        if (bases.Count == 0 || world.AsteroidFields.Count == 0)
        {
            return false;
        }
        bases.Sort((a, b) => a.Id.CompareTo(b.Id));
        int startBase = (int)((uint)state.NextFleetId % (uint)bases.Count);
        float maxR = world.RadiusMeters * StrategyInitializer.MaxPositionFraction;
        // Deterministic shift by NextFleetId: several respawns from the same base/field spread around the
        // ring instead of stacking on the first free point.
        int stepOffset = (int)(((uint)state.NextFleetId * 29u) % 72u);
        StationRecord? home = null;
        AsteroidFieldRecord? chosenField = null;
        WorldVector2 pos = default;
        for (int bi = 0; bi < bases.Count && home == null; bi++)
        {
            StationRecord candidateHome = bases[(startBase + bi) % bases.Count];
            var orderedFields = new List<(AsteroidFieldRecord Field, float DistSq, bool Occupied)>(world.AsteroidFields.Count);
            for (int fi = 0; fi < world.AsteroidFields.Count; fi++)
            {
                AsteroidFieldRecord candidate = world.AsteroidFields[fi];
                orderedFields.Add((candidate, candidate.Position.DistanceSquaredTo(candidateHome.Position), occupiedFields.Contains(candidate.Id)));
            }
            orderedFields.Sort((a, b) =>
            {
                int c = a.Occupied.CompareTo(b.Occupied);
                if (c != 0) return c;
                int d = a.DistSq.CompareTo(b.DistSq);
                return d != 0 ? d : a.Field.Id.CompareTo(b.Field.Id);
            });
            for (int fi = 0; fi < orderedFields.Count; fi++)
            {
                AsteroidFieldRecord field = orderedFields[fi].Field;
                if (StrategyInitializer.TryFindPirateFleetPosition(field, world, maxR, out WorldVector2 candidatePos, stepOffset, state.Stations,
                        p => IsClearOfPirateFleets(p, piratePositions) && !IsNearestFieldOccupied(world, p, occupiedFields)))
                {
                    home = candidateHome;
                    chosenField = field;
                    pos = candidatePos;
                    break;
                }
            }
        }
        if (home == null || chosenField == null)
        {
            return false;
        }
        int fleetId = state.NextFleetId++;
        var rng = new SplitMix64((ulong)state.Seed ^ (ulong)tick ^ (ulong)(uint)fleetId);
        var fleet = new FleetRecord
        {
            Id = fleetId,
            FactionId = FactionModel.Pirates,
            Kind = FleetKind.Pirate,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = home.Id,
            State = FleetState.Patrol
        };
        int count = 4 + rng.NextInt(0, 5);
        int shipId = state.NextShipId;
        for (int s = 0; s < count; s++)
        {
            ShipClass cls = s % 2 == 0 && count >= 6 ? ShipClass.Medium : ShipClass.Small;
            fleet.Ships.Add(StrategyInitializer.NewShip(ref shipId, state.Seed, rng, FactionModel.Pirates, ShipRole.Combat, cls, pos));
        }
        state.NextShipId = shipId;
        fleet.Ships.Sort((a, b) => a.Id.CompareTo(b.Id));
        state.Fleets.Add(fleet);
        state.Fleets.Sort((a, b) => a.Id.CompareTo(b.Id));
        return true;
    }

    private static AsteroidFieldRecord? NearestField(WorldModel world, WorldVector2 pos)
    {
        AsteroidFieldRecord? nearest = null;
        float best = float.MaxValue;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord candidate = world.AsteroidFields[i];
            float dist = candidate.Position.DistanceSquaredTo(pos);
            if (nearest == null || dist < best || (dist == best && candidate.Id < nearest.Id))
            {
                nearest = candidate;
                best = dist;
            }
        }
        return nearest;
    }

    private static bool IsNearestFieldOccupied(WorldModel world, WorldVector2 pos, HashSet<int> occupiedFields)
    {
        AsteroidFieldRecord? nearest = NearestField(world, pos);
        return nearest != null && occupiedFields.Contains(nearest.Id);
    }

    private static bool IsClearOfPirateFleets(WorldVector2 pos, List<WorldVector2> existing)
    {
        float minSq = PirateFleetSpacingMeters * PirateFleetSpacingMeters;
        for (int i = 0; i < existing.Count; i++)
        {
            if (existing[i].DistanceSquaredTo(pos) < minSq)
            {
                return false;
            }
        }
        return true;
    }
}
