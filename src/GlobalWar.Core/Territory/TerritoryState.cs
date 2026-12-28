using System;
using System.Collections.Generic;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Territory;

/// <summary>
/// Stage 6c territory rules: per-sector control (ControlA/ControlB 0..100), owner by threshold,
/// battle/station/player-action control shifts, resettlement of 100% sectors (Q177), and events/news.
/// Owner decision O-7/О-9 thresholds live in StrategyTuning; default owner threshold is 60%.
/// </summary>
public static class TerritoryState
{
    public const float FullControlEpsilon = 0.01f;

    public static void Initialize(StrategyState state, WorldModel world)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (world == null) throw new ArgumentNullException(nameof(world));
        var worldSectors = new Dictionary<long, HexSectorState>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState ws = world.Sectors[i];
            worldSectors[Key(ws.Q, ws.R)] = ws;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        for (int i = 0; i < state.Sectors.Count; i++)
        {
            SectorState sector = state.Sectors[i];
            if (worldSectors.TryGetValue(Key(sector.Q, sector.R), out HexSectorState? ws))
            {
                ws.ControlByFaction.TryGetValue(FactionModel.CoalitionA, out float a);
                ws.ControlByFaction.TryGetValue(FactionModel.CoalitionB, out float b);
                sector.ControlA = Math.Clamp(a * 100f, 0f, 100f);
                sector.ControlB = Math.Clamp(b * 100f, 0f, 100f);
                // Keep invariants (sum <= 100, owner = ComputeOwner) even for inconsistent world data.
                ClampPair(sector);
                sector.OwnerFactionId = ComputeOwner(sector, tuning.OwnerControlThreshold);
            }
            sector.FullControlTicks = 0;
            sector.OwnerSinceTick = 0;
        }
    }

    private static long Key(int q, int r)
    {
        return ((long)q << 32) ^ (uint)r;
    }

    /// <summary>A front/contested sector: no owner, but both coalitions have presence (control > 0).</summary>
    public static bool IsFront(SectorState sector)
    {
        return sector.OwnerFactionId == FactionModel.Neutral && sector.ControlA > 0f && sector.ControlB > 0f;
    }

    public static SectorState? FindSector(StrategyState state, WorldModel world, WorldVector2 pos)
    {
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        HexCoord hex = HexSectors.WorldToHex(pos, hexRadius);
        for (int i = 0; i < state.Sectors.Count; i++)
        {
            SectorState sector = state.Sectors[i];
            if (sector.Q == hex.Q && sector.R == hex.R)
            {
                return sector;
            }
        }
        return null;
    }

    private static WorldVector2 SectorCenter(WorldModel world, SectorState sector)
    {
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        return HexSectors.HexToWorldCenter(new HexCoord(sector.Q, sector.R), hexRadius);
    }

    private static float GetControl(SectorState sector, int factionId)
    {
        if (factionId == FactionModel.CoalitionA) return sector.ControlA;
        if (factionId == FactionModel.CoalitionB) return sector.ControlB;
        return 0f;
    }

    private static void SetControl(SectorState sector, int factionId, float value)
    {
        float clamped = Math.Clamp(value, 0f, 100f);
        if (factionId == FactionModel.CoalitionA) sector.ControlA = clamped;
        else if (factionId == FactionModel.CoalitionB) sector.ControlB = clamped;
    }

    private static void AddControl(SectorState sector, int factionId, float delta)
    {
        if (factionId != FactionModel.CoalitionA && factionId != FactionModel.CoalitionB)
        {
            return;
        }
        if (delta > 0f)
        {
            // Never push the pair sum above 100: positives only use the free room left by both coalitions.
            float room = 100f - sector.ControlA - sector.ControlB;
            if (room < 0f) room = 0f;
            delta = MathF.Min(delta, room);
        }
        SetControl(sector, factionId, GetControl(sector, factionId) + delta);
    }

    /// <summary>Transfers control between the two coalitions; taken amount never exceeds loser's control.</summary>
    private static void TransferControl(SectorState sector, int winner, int loser, float shift)
    {
        if (winner != FactionModel.CoalitionA && winner != FactionModel.CoalitionB)
        {
            return;
        }
        if (loser == FactionModel.CoalitionA || loser == FactionModel.CoalitionB)
        {
            float loserControl = GetControl(sector, loser);
            float taken = MathF.Min(shift, loserControl);
            AddControl(sector, loser, -taken);
            AddControl(sector, winner, taken);
        }
        else
        {
            // Win against pirates/traders: small uncontested gain.
            AddControl(sector, winner, shift * 0.5f);
        }
    }

    /// <summary>Keeps the two coalition shares within [0, 100] together (normalizes to 100 when sum exceeds it).</summary>
    private static void ClampPair(SectorState sector)
    {
        sector.ControlA = Math.Clamp(sector.ControlA, 0f, 100f);
        sector.ControlB = Math.Clamp(sector.ControlB, 0f, 100f);
        float sum = sector.ControlA + sector.ControlB;
        if (sum > 100f && sum > 0f)
        {
            float scale = 100f / sum;
            sector.ControlA *= scale;
            sector.ControlB *= scale;
        }
    }

    /// <summary>Pure owner rule: coalition with control >= threshold and strictly above the other, else neutral -1.</summary>
    public static int ComputeOwner(SectorState sector, float threshold)
    {
        if (sector.ControlA >= threshold && sector.ControlA > sector.ControlB)
        {
            return FactionModel.CoalitionA;
        }
        if (sector.ControlB >= threshold && sector.ControlB > sector.ControlA)
        {
            return FactionModel.CoalitionB;
        }
        return FactionModel.Neutral;
    }

    public static void RefreshOwner(StrategyState state, WorldModel world, SectorState sector, long tick)
    {
        ClampPair(sector);
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        int newOwner = ComputeOwner(sector, tuning.OwnerControlThreshold);
        int oldOwner = sector.OwnerFactionId;
        if (newOwner != oldOwner)
        {
            sector.OwnerFactionId = newOwner;
            sector.OwnerSinceTick = tick;
            WorldVector2 center = SectorCenter(world, sector);
            string summary = "sector " + sector.Q + "," + sector.R + " owner " + oldOwner + "->" + newOwner + " tick=" + tick;
            StrategySim.AddEventAt(state, tick, StrategyEventKind.SectorCaptured, newOwner, oldOwner, center, summary);
            WarSystem.AddNewsAt(state, tick, WarNewsKind.SectorCaptured, newOwner, oldOwner, center, summary);
            WarState war = state.War ??= new WarState();
            war.Stats ??= new WarStats();
            war.Stats.SectorCaptures++;
        }
    }

    /// <summary>Battle resolution in a sector: coalition winner takes control from a coalition loser; pirates only raid.</summary>
    public static void OnBattle(StrategyState state, WorldModel world, WorldVector2 pos, long tick, int winnerFaction, int loserFaction)
    {
        SectorState? sector = FindSector(state, world, pos);
        if (sector == null)
        {
            return;
        }
        sector.BattleCount++;
        sector.LastBattleTick = tick;
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        if (winnerFaction == FactionModel.CoalitionA || winnerFaction == FactionModel.CoalitionB)
        {
            TransferControl(sector, winnerFaction, loserFaction, tuning.BattleControlShift);
        }
        else if (winnerFaction == FactionModel.Pirates && (loserFaction == FactionModel.CoalitionA || loserFaction == FactionModel.CoalitionB))
        {
            AddControl(sector, loserFaction, -tuning.PirateRaidControlShift);
        }
        RefreshOwner(state, world, sector, tick);
    }

    public static void OnStationCaptured(StrategyState state, WorldModel world, StationRecord station, int oldOwner, int newOwner, long tick)
    {
        SectorState? sector = FindSector(state, world, station.Position);
        if (sector == null)
        {
            return;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        float shift = tuning.StationCaptureControlShift;
        if (oldOwner == FactionModel.CoalitionA || oldOwner == FactionModel.CoalitionB)
        {
            AddControl(sector, oldOwner, -MathF.Min(shift, GetControl(sector, oldOwner)));
        }
        if (newOwner == FactionModel.CoalitionA || newOwner == FactionModel.CoalitionB)
        {
            AddControl(sector, newOwner, shift);
        }
        RefreshOwner(state, world, sector, tick);
    }

    public static void OnStationDestroyed(StrategyState state, WorldModel world, StationRecord station, int byFaction, long tick)
    {
        SectorState? sector = FindSector(state, world, station.Position);
        if (sector == null)
        {
            return;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        int owner = station.FactionId;
        if (owner == FactionModel.CoalitionA || owner == FactionModel.CoalitionB)
        {
            AddControl(sector, owner, -tuning.PirateRaidControlShift);
        }
        if (byFaction == FactionModel.CoalitionA || byFaction == FactionModel.CoalitionB)
        {
            AddControl(sector, byFaction, tuning.PirateRaidControlShift);
        }
        RefreshOwner(state, world, sector, tick);
    }

    /// <summary>Player territorial action (O-9): battles and station capture help a faction.</summary>
    public static void OnPlayerAction(StrategyState state, WorldModel world, PlayerActionKind action, int factionId, WorldVector2 pos, long tick)
    {
        SectorState? sector = FindSector(state, world, pos);
        if (sector == null)
        {
            return;
        }
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        switch (action)
        {
            case PlayerActionKind.CapturedEnemyStation:
                // Enemy loses first so the friendly gain fits into the freed room (pair sum <= 100).
                ApplyToEnemies(sector, factionId, -tuning.StationCaptureControlShift);
                AddControl(sector, factionId, tuning.StationCaptureControlShift);
                break;
            case PlayerActionKind.DestroyedEnemyStation:
                ApplyToEnemies(sector, factionId, -tuning.BattleControlShift);
                AddControl(sector, factionId, tuning.BattleControlShift);
                break;
            case PlayerActionKind.BattleAid:
                ApplyToEnemies(sector, factionId, -tuning.PlayerBattleAidControlShift);
                AddControl(sector, factionId, tuning.PlayerBattleAidControlShift);
                break;
            case PlayerActionKind.AttackedFaction:
                AddControl(sector, factionId, -tuning.BattleControlShift);
                break;
        }
        RefreshOwner(state, world, sector, tick);
    }

    private static void ApplyToEnemies(SectorState sector, int factionId, float delta)
    {
        // Sector control belongs to the two coalitions only: helping a coalition shifts its rival,
        // helping/attacking pirates/traders/miners/mercenaries does not move coalition control.
        if (factionId == FactionModel.CoalitionA) AddControl(sector, FactionModel.CoalitionB, delta);
        else if (factionId == FactionModel.CoalitionB) AddControl(sector, FactionModel.CoalitionA, delta);
    }

    /// <summary>
    /// Per-tick territory rule: no sector stays 100% under one faction longer than N ticks (Q177).
    /// At N the owner keeps 75% and the other coalition gets 25% (resettlement), owner unchanged.
    /// </summary>
    public static void Tick(StrategyState state, WorldModel world, long tick)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        StrategyTuning tuning = state.Tuning ?? new StrategyTuning();
        WarState war = state.War ??= new WarState();
        war.Stats ??= new WarStats();
        // Deterministic order by (Q, R): resettlement events/news must not depend on list order.
        var ordered = new List<SectorState>(state.Sectors);
        ordered.Sort((a, b) => a.Q != b.Q ? a.Q.CompareTo(b.Q) : a.R.CompareTo(b.R));
        for (int i = 0; i < ordered.Count; i++)
        {
            SectorState sector = ordered[i];
            int owner = sector.OwnerFactionId;
            bool coalitionOwner = owner == FactionModel.CoalitionA || owner == FactionModel.CoalitionB;
            float own = coalitionOwner ? GetControl(sector, owner) : 0f;
            float other = owner == FactionModel.CoalitionA ? sector.ControlB : owner == FactionModel.CoalitionB ? sector.ControlA : 0f;
            if (coalitionOwner && own >= 100f - FullControlEpsilon && other <= FullControlEpsilon)
            {
                sector.FullControlTicks++;
                if (sector.FullControlTicks > war.Stats.MaxFullControlTicks)
                {
                    war.Stats.MaxFullControlTicks = sector.FullControlTicks;
                }
                if (sector.FullControlTicks >= tuning.FullControlResettleTicks)
                {
                    int minority = 1 - owner;
                    float share = MathF.Min(tuning.ResettlementMinorShare, own - tuning.OwnerControlThreshold);
                    if (!(share > 0f))
                    {
                        // Zero/NaN resettlement share: nothing moves, so no fake SectorResettled event
                        // and no resettle counter spam; the full-control streak resets.
                        sector.FullControlTicks = 0;
                    }
                    else
                    {
                        AddControl(sector, owner, -share);
                        // A capitulated coalition does not get sectors back for free (O-8 sandbox):
                        // the owner simply drops below 100%, no combat happens.
                        bool minorityCapitulated = WarSystem.IsCapitulated(state, minority);
                        if (!minorityCapitulated)
                        {
                            AddControl(sector, minority, share);
                        }
                        sector.FullControlTicks = 0;
                        // Keep owner/control consistent at extreme tuning (threshold 75, or threshold <=50 with share 50):
                        // RefreshOwner runs before the event so the summary and FactionA name the actual owner.
                        RefreshOwner(state, world, sector, tick);
                        int ownerAfter = sector.OwnerFactionId;
                        WorldVector2 center = SectorCenter(world, sector);
                        string summary = "sector-resettled " + sector.Q + "," + sector.R + " owner=" + ownerAfter + " minority=" + minority + " tick=" + tick;
                        int shareFaction = minorityCapitulated ? FactionModel.Neutral : minority;
                        StrategySim.AddEventAt(state, tick, StrategyEventKind.SectorResettled, ownerAfter, shareFaction, center, summary);
                        WarSystem.AddNewsAt(state, tick, WarNewsKind.SectorResettled, ownerAfter, shareFaction, center, summary);
                        war.Stats.SectorResettles++;
                    }
                }
            }
            else
            {
                sector.FullControlTicks = 0;
            }
        }
    }
}
