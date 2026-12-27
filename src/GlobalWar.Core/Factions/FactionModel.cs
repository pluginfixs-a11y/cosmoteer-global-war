using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Factions;

public enum FactionKind
{
    Coalition = 0,
    Pirates = 1,
    Traders = 2,
    MiningCompanies = 3,
    Mercenaries = 4,
    Neutral = 5
}

public sealed class FactionDefinition
{
    public int Id { get; init; }
    public FactionKind Kind { get; init; }
    public string NameKey { get; init; } = "";
    public int MilitaryPlayerIndex { get; init; }
    public int CivilianPlayerIndex { get; init; }
    public string BlueprintFaction { get; init; } = "monolith";
}

public enum ReputationTier
{
    Hostile = 0,
    Untrusted = 1,
    Friendly = 2,
    Allied = 3
}

public enum PlayerActionKind
{
    BattleAid = 0,
    DestroyedEnemyStation = 1,
    CapturedEnemyStation = 2,
    AttackedFaction = 3
}

/// <summary>
/// Team-wide player reputation toward strategic factions (owner decision O-5: shared by the co-op team).
/// Keys are faction ids 0..5, values are clamped to [-100, 100].
/// </summary>
public sealed class FactionState
{
    public SortedDictionary<int, float> Reputation { get; set; } = new SortedDictionary<int, float>();

    public static FactionState CreateInitial()
    {
        var state = new FactionState();
        foreach (FactionDefinition def in FactionModel.All)
        {
            state.Reputation[def.Id] = 0f;
        }
        return state;
    }
}

/// <summary>
/// Strategic factions, their vanilla player-index mapping, static hostility matrix and player reputation rules.
/// Factions: 0 coalition A (player side), 1 coalition B, 2 pirates, 3 traders, 4 mining companies, 5 mercenaries, -1 neutral.
/// Diplomacy/peace is not part of the design (Q25): the matrix below only changes through capitulation in WarSystem.
/// </summary>
public static class FactionModel
{
    public const int CoalitionA = 0;
    public const int CoalitionB = 1;
    public const int Pirates = 2;
    public const int Traders = 3;
    public const int MiningCompanies = 4;
    public const int Mercenaries = 5;
    public const int Neutral = -1;

    public const int ImperiumMilitary = 300;
    public const int ImperiumCivilian = 301;
    public const int CabalMilitary = 200;
    public const int CabalCivilian = 201;
    public const int MonolithMilitary = 100;
    public const int MonolithCivilian = 101;
    public const int FringeMilitary = 400;
    public const int FringeCivilian = 401;
    public const int IoMilitary = 500;
    public const int IoCivilian = 501;
    public const int Barbarian = -2;

    public const float ReputationMin = -100f;
    public const float ReputationMax = 100f;
    public const float HostileThreshold = -50f;
    public const float FriendlyThreshold = 25f;
    public const float AlliedThreshold = 75f;

    public const float BattleAidDelta = 5f;
    public const float DestroyedStationAidDelta = 10f;
    public const float CapturedStationAidDelta = 15f;
    public const float EnemyOfEnemyDelta = 5f;
    public const float DestroyedStationEnemyPenalty = 15f;
    public const float CapturedStationEnemyPenalty = 20f;
    public const float AttackPenalty = 25f;

    public static readonly IReadOnlyList<FactionDefinition> All = new[]
    {
        new FactionDefinition { Id = CoalitionA, Kind = FactionKind.Coalition, NameKey = "WarMap/Faction0", MilitaryPlayerIndex = ImperiumMilitary, CivilianPlayerIndex = ImperiumCivilian, BlueprintFaction = "imperium" },
        new FactionDefinition { Id = CoalitionB, Kind = FactionKind.Coalition, NameKey = "WarMap/Faction1", MilitaryPlayerIndex = CabalMilitary, CivilianPlayerIndex = CabalCivilian, BlueprintFaction = "cabal" },
        new FactionDefinition { Id = Pirates, Kind = FactionKind.Pirates, NameKey = "WarMap/Faction2", MilitaryPlayerIndex = Barbarian, CivilianPlayerIndex = Barbarian, BlueprintFaction = "fringe" },
        new FactionDefinition { Id = Traders, Kind = FactionKind.Traders, NameKey = "WarMap/Faction3", MilitaryPlayerIndex = MonolithCivilian, CivilianPlayerIndex = MonolithCivilian, BlueprintFaction = "monolith" },
        new FactionDefinition { Id = MiningCompanies, Kind = FactionKind.MiningCompanies, NameKey = "WarMap/Faction4", MilitaryPlayerIndex = IoMilitary, CivilianPlayerIndex = IoCivilian, BlueprintFaction = "monolith" },
        new FactionDefinition { Id = Mercenaries, Kind = FactionKind.Mercenaries, NameKey = "WarMap/Faction5", MilitaryPlayerIndex = FringeMilitary, CivilianPlayerIndex = FringeCivilian, BlueprintFaction = "fringe" }
    };

    private static readonly Dictionary<int, FactionDefinition> ById = BuildById();

    private static Dictionary<int, FactionDefinition> BuildById()
    {
        var map = new Dictionary<int, FactionDefinition>();
        foreach (FactionDefinition def in All)
        {
            map[def.Id] = def;
        }
        return map;
    }

    public static bool TryGet(int factionId, out FactionDefinition definition)
    {
        return ById.TryGetValue(factionId, out definition!);
    }

    public static FactionDefinition Definition(int factionId)
    {
        if (!ById.TryGetValue(factionId, out FactionDefinition? definition))
        {
            throw new ArgumentOutOfRangeException(nameof(factionId), "Unknown faction id: " + factionId);
        }
        return definition;
    }

    /// <summary>Known record factions are 0..5; -1 (Neutral) is a valid marker for ownership/events.</summary>
    public static bool IsKnown(int factionId)
    {
        return ById.ContainsKey(factionId);
    }

    public static bool IsKnownOrNeutral(int factionId)
    {
        return factionId == Neutral || ById.ContainsKey(factionId);
    }

    public static FactionKind KindOf(int factionId)
    {
        return ById.TryGetValue(factionId, out FactionDefinition? definition) ? definition.Kind : FactionKind.Neutral;
    }

    public static int PlayerIndexFor(int factionId, bool civilian)
    {
        if (!ById.TryGetValue(factionId, out FactionDefinition? definition))
        {
            return -1;
        }
        return civilian ? definition.CivilianPlayerIndex : definition.MilitaryPlayerIndex;
    }

    public static string BlueprintFactionFor(int factionId)
    {
        return ById.TryGetValue(factionId, out FactionDefinition? definition) ? definition.BlueprintFaction : "monolith";
    }

    public static int TeamForFaction(int factionId)
    {
        return factionId switch
        {
            CoalitionA => 0,
            CoalitionB => 1,
            Pirates => 2,
            Traders => 3,
            MiningCompanies => 4,
            Mercenaries => 5,
            _ => Neutral
        };
    }

    /// <summary>Team used by the mod's AreEnemies/AreAllies override (vanilla player indexes).</summary>
    public static int TeamForPlayerIndex(int playerIndex)
    {
        return playerIndex switch
        {
            0 => 0,
            ImperiumMilitary or ImperiumCivilian => 0,
            CabalMilitary or CabalCivilian => 1,
            Barbarian => 2,
            MonolithMilitary or MonolithCivilian => 3,
            IoMilitary or IoCivilian => 4,
            FringeMilitary or FringeCivilian => 5,
            _ => playerIndex
        };
    }

    /// <summary>Static hostility matrix (Q25: no diplomacy/peace).</summary>
    public static bool BaseHostile(int factionA, int factionB)
    {
        if (factionA == factionB)
        {
            return false;
        }
        if (factionA == Pirates || factionB == Pirates)
        {
            return true;
        }
        return (factionA == CoalitionA && factionB == CoalitionB) || (factionA == CoalitionB && factionB == CoalitionA);
    }

    public static bool AreEnemiesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        if (playerIndexA == -3 || playerIndexB == -3)
        {
            return false;
        }
        if (playerIndexA == -4 || playerIndexB == -4)
        {
            return false;
        }
        if (playerIndexA == playerIndexB)
        {
            return false;
        }
        if (playerIndexA == Barbarian || playerIndexB == Barbarian)
        {
            return true;
        }
        if (playerIndexA < 0 || playerIndexB < 0)
        {
            return false;
        }
        int teamA = TeamForPlayerIndex(playerIndexA);
        int teamB = TeamForPlayerIndex(playerIndexB);
        if (teamA == 3 || teamB == 3 || teamA == 4 || teamB == 4 || teamA == 5 || teamB == 5)
        {
            // Traders, mining companies and mercenaries are neutral and never enemies of anyone
            // (except pirates, already handled by the Barbarian branch above).
            return false;
        }
        return (teamA == 0 && teamB == 1) || (teamA == 1 && teamB == 0);
    }

    public static bool AreAlliesByPlayerIndex(int playerIndexA, int playerIndexB)
    {
        if (playerIndexA == -4 || playerIndexB == -4)
        {
            return true;
        }
        if (playerIndexA < 0 || playerIndexB < 0)
        {
            return false;
        }
        int teamA = TeamForPlayerIndex(playerIndexA);
        if (teamA == 3 || teamA == 4 || teamA == 5)
        {
            return TeamForPlayerIndex(playerIndexB) == teamA;
        }
        return teamA == TeamForPlayerIndex(playerIndexB) && teamA != 2;
    }

    public static ReputationTier TierFor(float reputation)
    {
        if (reputation <= HostileThreshold)
        {
            return ReputationTier.Hostile;
        }
        if (reputation < FriendlyThreshold)
        {
            return ReputationTier.Untrusted;
        }
        if (reputation < AlliedThreshold)
        {
            return ReputationTier.Friendly;
        }
        return ReputationTier.Allied;
    }

    public static float GetReputation(FactionState state, int factionId)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (!ById.ContainsKey(factionId)) throw new ArgumentOutOfRangeException(nameof(factionId), "Unknown faction id: " + factionId);
        return state.Reputation.TryGetValue(factionId, out float value) ? value : 0f;
    }

    public static float AddReputation(FactionState state, int factionId, float delta)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (!ById.ContainsKey(factionId)) throw new ArgumentOutOfRangeException(nameof(factionId), "Unknown faction id: " + factionId);
        if (float.IsNaN(delta) || float.IsInfinity(delta))
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "Reputation delta must be finite");
        }
        state.Reputation.TryGetValue(factionId, out float current);
        float next = Math.Clamp(current + delta, ReputationMin, ReputationMax);
        state.Reputation[factionId] = next;
        return next;
    }

    /// <summary>
    /// Applies a player action to the shared team reputation (O-9: battles and station capture help a faction,
    /// attacks hurt it). Enemies of the helped/hurt faction get the mirrored change. Unknown factions throw.
    /// </summary>
    public static void ApplyPlayerAction(FactionState state, PlayerActionKind action, int factionId)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (!ById.ContainsKey(factionId)) throw new ArgumentOutOfRangeException(nameof(factionId), "Unknown faction id: " + factionId);
        float own;
        float enemy;
        switch (action)
        {
            case PlayerActionKind.BattleAid:
                own = BattleAidDelta;
                enemy = -EnemyOfEnemyDelta;
                break;
            case PlayerActionKind.DestroyedEnemyStation:
                own = DestroyedStationAidDelta;
                enemy = -DestroyedStationEnemyPenalty;
                break;
            case PlayerActionKind.CapturedEnemyStation:
                own = CapturedStationAidDelta;
                enemy = -CapturedStationEnemyPenalty;
                break;
            case PlayerActionKind.AttackedFaction:
                own = -AttackPenalty;
                enemy = EnemyOfEnemyDelta;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), "Unknown player action: " + action);
        }
        AddReputation(state, factionId, own);
        foreach (FactionDefinition def in All)
        {
            if (BaseHostile(factionId, def.Id))
            {
                AddReputation(state, def.Id, enemy);
            }
        }
    }
}
