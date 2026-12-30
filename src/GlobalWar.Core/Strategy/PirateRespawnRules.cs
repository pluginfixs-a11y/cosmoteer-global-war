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
/// </summary>
public static class PirateRespawnRules
{
    public const long RespawnIntervalTicks = 1800;
    public const int MaxPirateFleets = StrategyInitializer.PirateFleets;

    public static bool Tick(StrategyState state, WorldModel world, long tick)
    {
        if (state == null || world == null || tick <= 0 || tick % RespawnIntervalTicks != 0)
        {
            return false;
        }
        int pirateFleets = 0;
        for (int i = 0; i < state.Fleets.Count; i++)
        {
            FleetRecord existing = state.Fleets[i];
            if (existing.FactionId == FactionModel.Pirates && existing.Ships.Count > 0)
            {
                pirateFleets++;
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
        int baseIndex = (int)((uint)state.NextFleetId % (uint)bases.Count);
        StationRecord home = bases[baseIndex];
        AsteroidFieldRecord? field = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord candidate = world.AsteroidFields[i];
            float dist = candidate.Position.DistanceSquaredTo(home.Position);
            if (field == null || dist < bestDist || (dist == bestDist && candidate.Id < field.Id))
            {
                field = candidate;
                bestDist = dist;
            }
        }
        if (field == null)
        {
            return false;
        }
        float maxR = world.RadiusMeters * StrategyInitializer.MaxPositionFraction;
        // Deterministic shift by NextFleetId: several respawns from the same base/field spread around the
        // ring instead of stacking on the first free point.
        int stepOffset = (int)(((uint)state.NextFleetId * 29u) % 72u);
        if (!StrategyInitializer.TryFindPirateFleetPosition(field, world, maxR, out WorldVector2 pos, stepOffset))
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
}
