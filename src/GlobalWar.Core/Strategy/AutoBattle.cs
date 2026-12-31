using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

public sealed class AutoBattleResult
{
    public int Winner { get; set; }
    public int LostA { get; set; }
    public int LostB { get; set; }
    public bool EmptyA { get; set; }
    public bool EmptyB { get; set; }
    public float PowerA { get; set; }
    public float PowerB { get; set; }
    public float RawPowerA { get; set; }
    public float RawPowerB { get; set; }
    public string Summary { get; set; } = "";
    /// <summary>8.2: ships removed by this abstract battle (for salvage/lost accounting; no events).</summary>
    public List<ShipRecord> LostShips { get; } = new List<ShipRecord>();
}

public static class AutoBattle
{
    public const float RetreatThreshold = 0.45f;

    public static float ShipPower(ShipRecord ship)
    {
        return ship.Role switch
        {
            ShipRole.Transport => 0.6f,
            ShipRole.Escort => 2.0f,
            ShipRole.Miner => 0.2f,
            _ => ship.Class switch
            {
                ShipClass.Small => 1.0f,
                ShipClass.Medium => 3.0f,
                ShipClass.Large => 10.0f,
                _ => 0.6f
            }
        };
    }

    public static float RawStrength(List<ShipRecord> ships)
    {
        float total = 0f;
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord ship = ships[i];
            // Corrupted/NaN health or supplies must never poison strengths or battle results.
            float rawHealth = ship.HealthFraction;
            float health = float.IsFinite(rawHealth) ? Math.Clamp(rawHealth, 0f, 1f) : 0f;
            float supply = float.IsFinite(ship.Supplies) && ship.Supplies > 0f ? 1f : 0.5f;
            total += ShipPower(ship) * health * supply;
        }
        return total;
    }

    public static float Jitter(ulong seed, long tick, int idA, int idB)
    {
        ulong mixed = seed ^ (ulong)tick * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)idA * 0xBF58476D1CE4E5B9UL ^ (ulong)(uint)idB * 0x94D049BB133111EBUL ^ 0x4155544F4231UL;
        double u = new SplitMix64(mixed).NextDouble();
        return (float)(0.9 + 0.2 * u);
    }

    public static AutoBattleResult Resolve(
        List<ShipRecord> shipsA,
        int factionA,
        List<ShipRecord> shipsB,
        int factionB,
        ulong seed,
        long tick,
        int idA,
        int idB)
    {
        float rawA = RawStrength(shipsA);
        float rawB = RawStrength(shipsB);
        if (!float.IsFinite(rawA)) rawA = 0f;
        if (!float.IsFinite(rawB)) rawB = 0f;
        float jitter = Jitter(seed, tick, idA, idB);
        float strengthA = rawA * jitter;
        float strengthB = rawB * (2.0f - jitter);
        var result = new AutoBattleResult { RawPowerA = rawA, RawPowerB = rawB, PowerA = strengthA, PowerB = strengthB };

        if (strengthA >= strengthB)
        {
            result.Winner = factionA;
            Apply(shipsA, shipsB, strengthA, strengthB, result, aIsWinner: true);
        }
        else
        {
            result.Winner = factionB;
            Apply(shipsB, shipsA, strengthB, strengthA, result, aIsWinner: false);
        }
        result.Summary = string.Format(
            CultureInfo.InvariantCulture,
            "battle tick={0} winner={1} lostA={2} lostB={3} powerA={4:0.0} powerB={5:0.0}",
            tick, result.Winner, result.LostA, result.LostB, strengthA, strengthB);
        return result;
    }

    private static void Apply(List<ShipRecord> winner, List<ShipRecord> loser, float winnerStrength, float loserStrength, AutoBattleResult result, bool aIsWinner)
    {
        float loserLossFrac = loserStrength <= 0f ? 1f : Math.Clamp(0.55f + 0.2f * winnerStrength / loserStrength, 0.55f, 0.90f);
        float winnerLossFrac = loserStrength <= 0f ? 0f : Math.Clamp(0.35f * loserStrength / winnerStrength, 0.05f, 0.60f);
        if (loser.Count == 0)
        {
            loserLossFrac = 0f;
        }
        int loserLost = loser.Count == 0 ? 0 : Math.Clamp((int)MathF.Round(loserLossFrac * loser.Count), 0, loser.Count);
        int winnerLost = Math.Clamp((int)MathF.Round(winnerLossFrac * winner.Count), 0, winner.Count);

        List<ShipRecord> lostFromWinner = RemoveShips(winner, winnerLost);
        List<ShipRecord> lostFromLoser = RemoveShips(loser, loserLost);
        for (int i = 0; i < lostFromWinner.Count; i++) result.LostShips.Add(lostFromWinner[i]);
        for (int i = 0; i < lostFromLoser.Count; i++) result.LostShips.Add(lostFromLoser[i]);
        result.LostShips.Sort((a, b) => a.Id.CompareTo(b.Id));

        float winnerDamage = 0.15f * winnerLossFrac;
        for (int i = 0; i < winner.Count; i++)
        {
            float hp = float.IsFinite(winner[i].HealthFraction) ? Math.Clamp(winner[i].HealthFraction, 0f, 1f) : 0f;
            winner[i].HealthFraction = MathF.Max(0.05f, hp - winnerDamage);
        }
        float loserDamage = 0.25f * loserLossFrac;
        for (int i = 0; i < loser.Count; i++)
        {
            float hp = float.IsFinite(loser[i].HealthFraction) ? Math.Clamp(loser[i].HealthFraction, 0f, 1f) : 0f;
            loser[i].HealthFraction = MathF.Max(0.05f, hp - loserDamage);
        }

        // 7.6: abstract combat changes HealthFraction and removes ships, so any pre-battle StateBytes
        // snapshot of the survivors is stale: clear it or rematerialization would roll back the
        // auto-battle damage. Remat then uses the blueprint + summary fallback (H1-B1: health/crew).
        InvalidateSnapshots(winner);
        InvalidateSnapshots(loser);

        if (aIsWinner)
        {
            result.LostA = winnerLost;
            result.LostB = loserLost;
            result.EmptyA = winner.Count == 0;
            result.EmptyB = loser.Count == 0;
        }
        else
        {
            result.LostA = loserLost;
            result.LostB = winnerLost;
            result.EmptyA = loser.Count == 0;
            result.EmptyB = winner.Count == 0;
        }
    }

    private static void InvalidateSnapshots(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord ship = ships[i];
            if (ship == null) continue;
            ship.StateBytes = null;
            ship.StateBytesVersion = 0;
        }
    }

    private static List<ShipRecord> RemoveShips(List<ShipRecord> ships, int count)
    {
        var lost = new List<ShipRecord>();
        if (count <= 0 || ships.Count == 0)
        {
            return lost;
        }
        var ordered = new List<ShipRecord>(ships);
        ordered.Sort((a, b) =>
        {
            // Plan §3.4: losses are distributed in descending power order.
            int power = ShipPower(b).CompareTo(ShipPower(a));
            if (power != 0)
            {
                return power;
            }
            int health = a.HealthFraction.CompareTo(b.HealthFraction);
            return health != 0 ? health : a.Id.CompareTo(b.Id);
        });
        var killed = new HashSet<int>();
        for (int i = 0; i < count && i < ordered.Count; i++)
        {
            killed.Add(ordered[i].Id);
            lost.Add(ordered[i]);
        }
        ships.RemoveAll(s => killed.Contains(s.Id));
        return lost;
    }
}
