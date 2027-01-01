using System;
using System.Collections.Generic;
using System.Globalization;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Company;

/// <summary>
/// 8.4: player trade company rules - allowed stations, convoy assembly (equipment + cargo + trip
/// expenses paid from the company wallet), auto-cargo and the deterministic SimHarness auto-player.
/// </summary>
public static class CompanyRules
{
    public const ulong SaltCompanyConvoy = 0xC0A10UL;
    public const ulong SaltAutoCompany = 0xC0A11UL;

    public static bool IsAllowedFaction(StrategyState? state, int factionId)
    {
        if (factionId == FactionModel.CoalitionA || factionId == FactionModel.Traders
            || factionId == FactionModel.MiningCompanies || factionId == FactionModel.Mercenaries)
        {
            return true;
        }
        if (factionId == FactionModel.CoalitionB)
        {
            return state != null && !WarSystem.IsHostile(state, FactionModel.CoalitionA, FactionModel.CoalitionB);
        }
        return false;
    }

    public static bool IsAllowedStation(StrategyState? state, StationRecord? station)
    {
        return station != null && ConvoyRoutes.IsLiveStation(station) && IsAllowedFaction(state, station.FactionId);
    }

    public static StationRecord? FindStation(StrategyState state, int stationId)
    {
        if (state?.Stations == null) return null;
        for (int i = 0; i < state.Stations.Count; i++)
        {
            StationRecord? s = state.Stations[i];
            if (s != null && s.Id == stationId) return s;
        }
        return null;
    }

    public static ConvoyRecord? FindConvoy(StrategyState state, int convoyId)
    {
        if (state?.Convoys == null) return null;
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord? c = state.Convoys[i];
            if (c != null && c.Id == convoyId) return c;
        }
        return null;
    }

    private static bool BlueprintValid(string blueprintFaction, string blueprintId, ShipRole role, ShipClass shipClass)
    {
        try
        {
            IReadOnlyList<string> ids = role == ShipRole.Escort
                ? BlueprintCatalog.ForEscort(blueprintFaction)
                : BlueprintCatalog.ForClass(blueprintFaction, shipClass);
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], blueprintId, StringComparison.Ordinal)) return true;
            }
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// 8.4: assembles one company trade convoy. Atomic: all validations and cost checks happen
    /// before any mutation (stock, money, counters, convoy list stay untouched on failure).
    /// </summary>
    public static bool TryAssembleConvoy(StrategyState state, WorldModel world, CompanyConvoyRequest req, long tick, StrategyTuning tuning, out int convoyId, out string error)
    {
        convoyId = 0;
        error = "";
        if (state?.Company == null || state.Economy == null || world == null || req == null)
        {
            error = "not-allowed";
            return false;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        StationRecord? from = FindStation(state, req.FromStationId);
        StationRecord? to = FindStation(state, req.ToStationId);
        if (from == null || to == null)
        {
            error = "no-station";
            return false;
        }
        if (!IsAllowedStation(state, from) || !IsAllowedStation(state, to))
        {
            error = "not-allowed";
            return false;
        }
        if (from.Id == to.Id)
        {
            error = "no-endpoints";
            return false;
        }
        int minT = Math.Max(1, t.ConvoyMinTransports);
        int maxT = Math.Max(minT, t.ConvoyMaxTransports);
        int minE = Math.Max(1, t.ConvoyMinEscorts);
        int maxE = Math.Max(minE, t.ConvoyMaxEscorts);
        if (req.Transports < minT || req.Transports > maxT || req.Escorts < minE || req.Escorts > maxE)
        {
            error = "bad-composition";
            return false;
        }
        string blueprintFaction = StrategyFactions.BlueprintFactionFor(FactionModel.CoalitionA);
        string? transportBlueprint = string.IsNullOrEmpty(req.TransportBlueprintId) ? null : req.TransportBlueprintId;
        if (transportBlueprint != null && !BlueprintValid(blueprintFaction, transportBlueprint, ShipRole.Transport, ShipClass.Civilian))
        {
            error = "bad-blueprint";
            return false;
        }
        string? escortBlueprint = string.IsNullOrEmpty(req.EscortBlueprintId) ? null : req.EscortBlueprintId;
        if (escortBlueprint != null && !BlueprintValid(blueprintFaction, escortBlueprint, ShipRole.Escort, ShipClass.Medium))
        {
            error = "bad-blueprint";
            return false;
        }
        var cargo = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (req.Cargo != null && req.Cargo.Count > 0)
        {
            float total = 0f;
            foreach (KeyValuePair<string, float> kv in req.Cargo)
            {
                if (string.IsNullOrEmpty(kv.Key) || !ResourceCatalog.IsKnown(kv.Key))
                {
                    error = "unknown-resource";
                    return false;
                }
                if (!float.IsFinite(kv.Value))
                {
                    error = "bad-cargo";
                    return false;
                }
                float qty = EconomyRules.Round3(kv.Value);
                if (qty <= 0f)
                {
                    error = "bad-cargo";
                    return false;
                }
                cargo[kv.Key] = qty;
                total = EconomyRules.Round3(total + qty);
            }
            float capacity = StrategyConstants.ConvoyHoldPerTransport * req.Transports;
            if (total > capacity + 0.0001f)
            {
                error = "bad-cargo";
                return false;
            }
            foreach (KeyValuePair<string, float> kv in cargo)
            {
                float have = from.Inventory != null && from.Inventory.TryGetValue(kv.Key, out float v) && float.IsFinite(v) && v > 0f ? v : 0f;
                if (have + 0.0001f < kv.Value)
                {
                    error = "no-stock";
                    return false;
                }
            }
        }

        // 8.5 (Q118): a super-engine module is paid once at the station market (SuperEngineSpend),
        // assembling spends one owned part; a missing part rejects before any mutation.
        if (req.SuperEngine && state.Company.SuperEnginesOwned <= 0)
        {
            error = "no-super-engine";
            return false;
        }

        Dictionary<int, SortedDictionary<string, float>> prices = PriceTable.Build(state, world, t);
        ShipCost transportCost = EconomyRules.GetShipCost(ShipClass.Civilian, ShipRole.Transport, t);
        ShipCost escortCost = EconomyRules.GetShipCost(ShipClass.Medium, ShipRole.Escort, t);
        double equipment = 0.0;
        foreach (KeyValuePair<string, float> kv in transportCost.Resources)
        {
            equipment += (double)kv.Value * EconomyCycle.PriceAt(prices, from.Id, kv.Key) * req.Transports;
        }
        foreach (KeyValuePair<string, float> kv in escortCost.Resources)
        {
            equipment += (double)kv.Value * EconomyCycle.PriceAt(prices, from.Id, kv.Key) * req.Escorts;
        }
        double cargoCost = 0.0;
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            cargoCost += (double)kv.Value * PriceTable.BuyPrice(EconomyCycle.PriceAt(prices, from.Id, kv.Key));
        }
        double operating = cargo.Count > 0 ? (double)t.CompanyTripExpensePerShip * (req.Transports + req.Escorts) : 0.0;
        double rawTotal = equipment + cargoCost + operating;
        float totalCost = float.IsFinite((float)rawTotal) ? EconomyRules.Round2((float)rawTotal) : float.MaxValue;
        int paid = totalCost >= (float)PlayerMoneyRules.MaxMoney ? PlayerMoneyRules.MaxMoney : (int)MathF.Ceiling(totalCost - 1e-4f);
        if (paid < 0) paid = 0;
        CompanyState company = state.Company;
        if (paid > company.Money)
        {
            error = "no-money";
            return false;
        }

        // Mutations (all checks passed).
        company.Money -= paid;
        company.Expenses = EconomyRules.Round2(company.Expenses + paid);
        ulong rngSeed = ConvoyRules.Roll(state.Seed, tick, from.Id, 0, SaltCompanyConvoy);
        ConvoyRecord convoy = ConvoyRules.CreateConvoyRecord(
            state, from, ConvoyKind.Trade, new ConvoyComposition(req.Transports, req.Escorts), rngSeed,
            FactionModel.CoalitionA, transportBlueprint, escortBlueprint);
        convoy.IsPlayerCompany = true;
        convoy.ToStationId = to.Id;
        convoy.State = ConvoyState.Loading;
        convoy.StateTicks = 0;
        if (req.SuperEngine)
        {
            company.SuperEnginesOwned--;
            company.SuperEngineConvoysSent++;
            convoy.HasSuperEngine = true;
            state.Economy.SuperEngineConvoysBuilt++;
        }
        foreach (KeyValuePair<string, float> kv in cargo)
        {
            float taken = EconomyRules.TakeStock(from, kv.Key, kv.Value);
            if (taken > 0f)
            {
                convoy.Cargo[kv.Key] = taken;
                EconomyRules.RecordTransported(state.Economy, kv.Key, taken);
            }
        }
        state.Economy.ShipsBuilt += req.Transports + req.Escorts;
        ConvoyRules.InsertConvoySorted(state, convoy);
        company.ConvoysSent++;
        convoyId = convoy.Id;
        return true;
    }

    /// <summary>
    /// 8.4: deterministic auto-cargo choice for a given id: two trade goods (id % 11 and (id+3) % 11),
    /// bounded by the station stock and the convoy hold (40 per transport, per-good cap max(40, hold/2)).
    /// </summary>
    public static SortedDictionary<string, float> AutoCargo(StrategyState state, StationRecord? from, int id, int transports, Dictionary<int, SortedDictionary<string, float>>? prices, StrategyTuning? tuning)
    {
        var result = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (from?.Inventory == null) return result;
        float capacity = StrategyConstants.ConvoyHoldPerTransport * Math.Max(1, transports);
        float perGoodCap = MathF.Max(StrategyConstants.ConvoyHoldPerTransport, capacity * 0.5f);
        string[] goods = StrategyInitializer.TradeGoods;
        string goodA = goods[(int)((uint)id % (uint)goods.Length)];
        string goodB = goods[(int)(((uint)id + 3u) % (uint)goods.Length)];
        float remaining = capacity;
        AddAutoGood(from, goodA, ref remaining, result, perGoodCap);
        if (goodB != goodA) AddAutoGood(from, goodB, ref remaining, result, perGoodCap);
        return result;
    }

    private static void AddAutoGood(StationRecord from, string good, ref float remaining, SortedDictionary<string, float> result, float perGoodCap)
    {
        if (remaining <= 0f)
        {
            return;
        }
        float available = from.Inventory != null && from.Inventory.TryGetValue(good, out float v) && float.IsFinite(v) && v > 0f ? v : 0f;
        float take = EconomyRules.Round3(MathF.Min(MathF.Min(available, remaining), perGoodCap));
        if (take <= 0f)
        {
            return;
        }
        result[good] = take;
        remaining = EconomyRules.Round3(remaining - take);
    }

    public static string StatusSummary(StrategyState? state)
    {
        CompanyState? c = state?.Company;
        if (c == null) return "money=0 income=0 expenses=0 convoys=0";
        int live = 0;
        if (state!.Convoys != null)
        {
            for (int i = 0; i < state.Convoys.Count; i++)
            {
                ConvoyRecord? convoy = state.Convoys[i];
                if (convoy != null && convoy.IsPlayerCompany && convoy.Ships != null && convoy.Ships.Count > 0) live++;
            }
        }
        return string.Format(CultureInfo.InvariantCulture,
            "money={0} income={1:0.##} expenses={2:0.##} sent={3} arrived={4} lost={5} robbed={6} live={7}",
            c.Money, c.Income, c.Expenses, c.ConvoysSent, c.ConvoysArrived, c.ConvoysLost, c.ConvoysRobbed, live);
    }

    /// <summary>
    /// 8.4: deterministic SimHarness auto-player: every CompanyAutoIntervalTicks assembles a company
    /// convoy (empty cargo; bought later in LoadCompanyCargo) while live company convoys are below
    /// CompanyAutoConvoyTarget. Goods/destination are chosen from state.NextConvoyId before assembly.
    /// </summary>
    public static int CompanyAutoTick(StrategyState state, WorldModel world, Dictionary<int, StationRecord> stations, StrategyTickContext ctx, long tick, StrategyTuning tuning)
    {
        if (state?.Company == null || world == null || stations == null || tuning == null) return 0;
        int interval = tuning.CompanyAutoIntervalTicks > 0 ? tuning.CompanyAutoIntervalTicks : 300;
        if (tick % interval != 0) return 0;
        int target = Math.Clamp(tuning.CompanyAutoConvoyTarget, 0, 64);
        if (target <= 0) return 0;
        int live = 0;
        for (int i = 0; i < state.Convoys.Count; i++)
        {
            ConvoyRecord? c = state.Convoys[i];
            if (c != null && c.IsPlayerCompany && c.Ships != null && c.Ships.Count > 0) live++;
        }
        if (live >= target) return 0;
        var froms = new List<StationRecord>();
        var tos = new List<StationRecord>();
        var ordered = new List<StationRecord>();
        foreach (KeyValuePair<int, StationRecord> kv in stations)
        {
            if (kv.Value != null) ordered.Add(kv.Value);
        }
        ordered.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < ordered.Count; i++)
        {
            StationRecord s = ordered[i];
            if (s.FactionId != FactionModel.CoalitionA || !ConvoyRoutes.IsLiveStation(s)) continue;
            if (HasSellableStock(s)) froms.Add(s);
        }
        // BH-01/BH-02: one usable source station is enough; a station only qualifies when the id-based
        // goods AutoCargo picks (the same two goods LoadCompanyCargo buys for convoy.Id == NextConvoyId)
        // actually have stock there - otherwise the assembled convoy would sit in Loading forever.
        if (froms.Count < 1) return 0;
        Dictionary<int, SortedDictionary<string, float>> prices = PriceTable.Build(state, world, tuning);
        var usable = new List<StationRecord>();
        for (int i = 0; i < froms.Count; i++)
        {
            ConvoyComposition candidateComp = ConvoyRules.Compose(state.Seed, tick, froms[i].Id, tuning);
            SortedDictionary<string, float> candidateGoods = AutoCargo(state, froms[i], state.NextConvoyId, candidateComp.Transports, prices, tuning);
            if (candidateGoods.Count > 0) usable.Add(froms[i]);
        }
        if (usable.Count < 1) return 0;
        int pickFrom = (int)(ConvoyRules.Roll(state.Seed, tick, 0, 1, SaltAutoCompany) % (ulong)usable.Count);
        StationRecord from = usable[pickFrom];
        for (int i = 0; i < ordered.Count; i++)
        {
            StationRecord s = ordered[i];
            if (s.Id == from.Id) continue;
            if (IsAllowedStation(state, s)) tos.Add(s);
        }
        if (tos.Count == 0) return 0;
        ConvoyComposition comp = ConvoyRules.Compose(state.Seed, tick, from.Id, tuning);
        SortedDictionary<string, float> goods = AutoCargo(state, from, state.NextConvoyId, comp.Transports, prices, tuning);
        StationRecord? bestTo = null;
        double bestScore = double.NegativeInfinity;
        for (int i = 0; i < tos.Count; i++)
        {
            StationRecord to = tos[i];
            double score = 0.0;
            foreach (KeyValuePair<string, float> kv in goods)
            {
                score += (double)kv.Value * EconomyCycle.PriceAt(prices, to.Id, kv.Key);
            }
            if (bestTo == null || score > bestScore + 1e-6 || (Math.Abs(score - bestScore) <= 1e-6 && to.Id < bestTo.Id))
            {
                bestTo = to;
                bestScore = score;
            }
        }
        // 8.5 (Q125/Q118): buy one super-engine part when the source station sells it (middle/late
        // phase + Friendly reputation) and the wallet keeps a 2000 reserve; the assembled convoy then
        // spends that part. With reputation 0 (50h SimHarness) the purchase is refused.
        if (state.Company.SuperEnginesOwned == 0 && state.Company.Money >= 1000
            && StationMarket.SellsSuperEngine(state, from, tuning, out _))
        {
            float basePrice = tuning.SuperEngineBasePrice;
            if (float.IsFinite(basePrice) && basePrice > 0f && basePrice <= StationMarket.SuperEnginePriceCap)
            {
                float cost = EconomyRules.Round2(basePrice);
                int paid = (int)MathF.Ceiling(cost - 1e-4f);
                if (paid >= 0 && state.Company.Money >= paid + 2000)
                {
                    StationMarket.TryBuySuperEngine(state, from.Id, 1, tuning, out _, out _);
                }
            }
        }
        var req = new CompanyConvoyRequest
        {
            FromStationId = from.Id,
            ToStationId = bestTo!.Id,
            Transports = comp.Transports,
            Escorts = comp.Escorts,
            Cargo = null,
            SuperEngine = state.Company.SuperEnginesOwned > 0
        };
        if (!TryAssembleConvoy(state, world, req, tick, tuning, out int convoyId, out _)) return 0;
        return convoyId;
    }

    private static bool HasSellableStock(StationRecord station)
    {
        if (station.Inventory == null) return false;
        string[] goods = StrategyInitializer.TradeGoods;
        for (int i = 0; i < goods.Length; i++)
        {
            if (station.Inventory.TryGetValue(goods[i], out float v) && float.IsFinite(v) && v > 0f) return true;
        }
        return false;
    }
}
