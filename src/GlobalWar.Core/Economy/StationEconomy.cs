using System;
using System.Collections.Generic;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Strategy;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.1/8.2: Core station economy building blocks. Reuses StrategyConstants limits; all writes to
/// station stock go through AddStock/TakeStock so values stay finite, non-negative and rounded.
/// </summary>
public static class EconomyRules
{
    public const int StockDecimals = 3;
    public const float StockCap = StrategyConstants.StationCap;
    public const float OverflowCap = StrategyConstants.StationCap * 4f;
    public const float PriceSpread = 0.05f;

    /// <summary>8.2 factory recipes (multi-input/output; applied in StrategySim by EconomyCycle).</summary>
    public static readonly IReadOnlyList<ProductionRecipe> Recipes = new[]
    {
        new ProductionRecipe("smelt", new[] { (ResourceKind.Ore, 0.02f) }, new[] { (ResourceKind.Iron, 0.02f) }),
        new ProductionRecipe("supplies", new[] { (ResourceKind.Iron, 0.02f) }, new[] { (ResourceKind.Supplies, 0.01f) }),
        new ProductionRecipe("ammo", new[] { (ResourceKind.Supplies, 0.01f), (ResourceKind.Copper, 0.005f) }, new[] { (ResourceKind.Ammo, 0.01f) }),
        new ProductionRecipe("fuel", new[] { (ResourceKind.Supplies, 0.01f), (ResourceKind.Carbon, 0.005f) }, new[] { (ResourceKind.Fuel, 0.01f) })
    };

    public static float Round3(float value)
    {
        if (!float.IsFinite(value)) return 0f;
        return MathF.Round(value, StockDecimals, MidpointRounding.AwayFromZero);
    }

    public static float Round2(float value)
    {
        if (!float.IsFinite(value)) return 0f;
        return MathF.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Adds a non-negative flow amount (Round3); NaN/negative/overflow never lowers or corrupts the counter.</summary>
    public static float SafeAdd(float current, float amount)
    {
        if (!float.IsFinite(current) || current < 0f) current = 0f;
        if (!float.IsFinite(amount) || amount <= 0f) return Round3(current);
        float next = Round3(current + amount);
        if (!float.IsFinite(next) || next < current) return current;
        return next;
    }

    private static float Current(SortedDictionary<string, float> stock, string resource)
    {
        if (stock.TryGetValue(resource, out float value) && float.IsFinite(value) && value > 0f) return value;
        return 0f;
    }

    /// <summary>8.2: creates missing Stats containers/keys (12 catalog ids) without touching existing values.</summary>
    public static void EnsureEconomy(EconomyState economy)
    {
        if (economy == null) throw new ArgumentNullException(nameof(economy));
        economy.Stats ??= new SortedDictionary<string, ResourceFlow>(StringComparer.Ordinal);
        for (int i = 0; i < ResourceCatalog.Ids.Count; i++)
        {
            string id = ResourceCatalog.Ids[i];
            if (!economy.Stats.ContainsKey(id) || economy.Stats[id] == null) economy.Stats[id] = new ResourceFlow();
        }
        economy.ShipyardBuiltByFaction ??= new SortedDictionary<int, int>();
        economy.TradeRevenue ??= new SortedDictionary<int, float>();
        economy.TradeCost ??= new SortedDictionary<int, float>();
        economy.ShipyardSpend ??= new SortedDictionary<int, float>();
        // 8.3 (schema v6, defaults keep old v6 saves readable): convoy orders container/id counter.
        economy.ConvoyOrders ??= new List<ConvoyOrderRecord>();
        if (economy.NextConvoyOrderId <= 0)
        {
            int max = 0;
            for (int i = 0; i < economy.ConvoyOrders.Count; i++)
            {
                ConvoyOrderRecord? o = economy.ConvoyOrders[i];
                if (o != null && o.Id > max) max = o.Id;
            }
            // iceman-04 major: clamp like ship orders so max == int.MaxValue never overflows to int.MinValue.
            economy.NextConvoyOrderId = max >= int.MaxValue ? int.MaxValue : max + 1;
        }
    }

    public static void RecordProduced(EconomyState? economy, string resource, float amount)
    {
        if (economy?.Stats == null || amount <= 0f || !float.IsFinite(amount) || !ResourceCatalog.IsKnown(resource)) return;
        if (!economy.Stats.TryGetValue(resource, out ResourceFlow? flow) || flow == null)
        {
            flow = new ResourceFlow();
            economy.Stats[resource] = flow;
        }
        flow.AddProduced(amount);
    }

    public static void RecordConsumed(EconomyState? economy, string resource, float amount)
    {
        if (economy?.Stats == null || amount <= 0f || !float.IsFinite(amount) || !ResourceCatalog.IsKnown(resource)) return;
        if (!economy.Stats.TryGetValue(resource, out ResourceFlow? flow) || flow == null)
        {
            flow = new ResourceFlow();
            economy.Stats[resource] = flow;
        }
        flow.AddConsumed(amount);
    }

    public static void RecordTransported(EconomyState? economy, string resource, float amount)
    {
        if (economy?.Stats == null || amount <= 0f || !float.IsFinite(amount) || !ResourceCatalog.IsKnown(resource)) return;
        if (!economy.Stats.TryGetValue(resource, out ResourceFlow? flow) || flow == null)
        {
            flow = new ResourceFlow();
            economy.Stats[resource] = flow;
        }
        flow.AddTransported(amount);
    }

    public static void RecordLost(EconomyState? economy, string resource, float amount)
    {
        if (economy?.Stats == null || amount <= 0f || !float.IsFinite(amount) || !ResourceCatalog.IsKnown(resource)) return;
        if (!economy.Stats.TryGetValue(resource, out ResourceFlow? flow) || flow == null)
        {
            flow = new ResourceFlow();
            economy.Stats[resource] = flow;
        }
        flow.AddLost(amount);
    }

    public static void RecordRecycled(EconomyState? economy, string resource, float amount)
    {
        if (economy?.Stats == null || amount <= 0f || !float.IsFinite(amount) || !ResourceCatalog.IsKnown(resource)) return;
        if (!economy.Stats.TryGetValue(resource, out ResourceFlow? flow) || flow == null)
        {
            flow = new ResourceFlow();
            economy.Stats[resource] = flow;
        }
        flow.AddRecycled(amount);
    }

    /// <summary>Adds to the station stock; never drops an already over-cap value; NaN/negative amount adds 0.</summary>
    public static float AddStock(StationRecord station, string resource, float amount, float cap)
    {
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (!ResourceCatalog.IsKnown(resource)) return 0f;
        station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        float cur = Current(station.Inventory, resource);
        if (!float.IsFinite(amount) || amount <= 0f)
        {
            station.Inventory[resource] = Round3(cur);
            return 0f;
        }
        float safeCap = float.IsFinite(cap) && cap > 0f ? cap : StockCap;
        float effectiveCap = MathF.Max(safeCap, cur);
        float next = Round3(MathF.Min(effectiveCap, cur + amount));
        if (next < cur) next = Round3(cur);
        station.Inventory[resource] = next;
        return Round3(next - cur);
    }

    /// <summary>Takes up to amount from the station stock and returns what was actually taken.</summary>
    public static float TakeStock(StationRecord station, string resource, float amount)
    {
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (!ResourceCatalog.IsKnown(resource)) return 0f;
        station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        float cur = Current(station.Inventory, resource);
        if (!float.IsFinite(amount) || amount <= 0f)
        {
            station.Inventory[resource] = Round3(cur);
            return 0f;
        }
        float req = Round3(amount);
        float take = MathF.Min(cur, req);
        float left = Round3(cur - take);
        if (left < 0f) left = 0f;
        station.Inventory[resource] = left;
        return take;
    }

    /// <summary>
    /// 8.2 station base production: every catalog resource except ore. supplies/ammo/fuel at
    /// StationProductionPerTick (0.02/s), the other 8 materials at half rate (0.01/s); cap max(StationCap, current).
    /// Returns the amount actually added per resource (for the produced counter).
    /// </summary>
    public static SortedDictionary<string, float> ApplyStationProduction(StationRecord station, long tick)
    {
        if (station == null) throw new ArgumentNullException(nameof(station));
        var added = new SortedDictionary<string, float>(StringComparer.Ordinal);
        station.LastProductionTick = tick;
        station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        for (int i = 0; i < ResourceCatalog.All.Count; i++)
        {
            string key = ResourceCatalog.All[i].Id;
            if (key == ResourceKind.Ore) continue;
            float add = key is ResourceKind.Supplies or ResourceKind.Ammo or ResourceKind.Fuel
                ? StrategyConstants.StationProductionPerTick
                : StrategyConstants.StationProductionPerTick * 0.5f;
            float cur = Current(station.Inventory, key);
            float cap = MathF.Max(StrategyConstants.StationCap, cur);
            float delta = AddStock(station, key, add, cap);
            if (delta > 0f) added[key] = delta;
        }
        return added;
    }

    /// <summary>
    /// 8.2 multi-input/output factory recipe. Atomic: if any input is short or any output lacks
    /// headroom up to OverflowCap, returns empty and changes nothing. Inputs and outputs scale with
    /// ticks * tuning.FactoryRateFactor. Records consumed/produced in state.Economy when provided.
    /// Returns the actually added outputs.
    /// </summary>
    public static SortedDictionary<string, float> ApplyRecipe(StrategyState? state, StationRecord station, ProductionRecipe recipe, int ticks, StrategyTuning? tuning = null)
    {
        var produced = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (recipe == null) throw new ArgumentNullException(nameof(recipe));
        if (ticks <= 0 || recipe.Inputs == null || recipe.Outputs == null || recipe.Inputs.Length == 0 || recipe.Outputs.Length == 0) return produced;
        float factor = tuning != null ? tuning.FactoryRateFactor : 1f;
        if (!float.IsFinite(factor) || factor <= 0f) factor = 1f;
        float scale = ticks * factor;
        if (!float.IsFinite(scale) || scale <= 0f) return produced;
        SortedDictionary<string, float> inv = station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);

        for (int i = 0; i < recipe.Inputs.Length; i++)
        {
            (string inputId, float perTick) = recipe.Inputs[i];
            if (!ResourceCatalog.IsKnown(inputId) || !float.IsFinite(perTick) || perTick <= 0f) return produced;
            float need = perTick * scale;
            if (!float.IsFinite(need) || Current(inv, inputId) + 0.0001f < need) return produced;
        }
        for (int i = 0; i < recipe.Outputs.Length; i++)
        {
            (string outputId, float perTick) = recipe.Outputs[i];
            if (!ResourceCatalog.IsKnown(outputId) || !float.IsFinite(perTick) || perTick <= 0f) return produced;
            float outAmount = perTick * scale;
            float roundOut = Round3(outAmount);
            if (!float.IsFinite(roundOut) || roundOut <= 0f) return produced;
            float curOut = Current(inv, outputId);
            float outCap = MathF.Max(OverflowCap, curOut);
            if (Round3(outCap - curOut) + 0.0001f < roundOut) return produced;
        }

        for (int i = 0; i < recipe.Inputs.Length; i++)
        {
            (string inputId, float perTick) = recipe.Inputs[i];
            float taken = TakeStock(station, inputId, perTick * scale);
            RecordConsumed(state?.Economy, inputId, taken);
        }
        for (int i = 0; i < recipe.Outputs.Length; i++)
        {
            (string outputId, float perTick) = recipe.Outputs[i];
            float added = AddStock(station, outputId, perTick * scale, OverflowCap);
            if (added > 0f)
            {
                produced[outputId] = added;
                RecordProduced(state?.Economy, outputId, added);
            }
        }
        return produced;
    }

    /// <summary>
    /// Paid repair at a station: 1 tick = 1 s, +RepairPerTick HealthFraction, costs RepairSupplyPerTick
    /// of station supplies. Returns the applied HealthFraction delta (0 when no supplies/dead/full/NaN).
    /// </summary>
    public static float RepairStep(StationRecord station, ShipRecord ship, StrategyTuning tuning)
    {
        if (station == null || ship == null) return 0f;
        if (station.DestroyedAtTick > 0 || !float.IsFinite(station.Health) || station.Health <= 0f) return 0f;
        if (!float.IsFinite(ship.HealthFraction) || ship.HealthFraction >= 1f) return 0f;
        float cost = tuning != null ? tuning.RepairSupplyPerTick : 0.01f;
        if (!float.IsFinite(cost) || cost < 0f) cost = 0f;
        if (cost > 0f)
        {
            float supplies = Current(station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal), ResourceKind.Supplies);
            if (supplies < cost) return 0f;
            TakeStock(station, ResourceKind.Supplies, cost);
        }
        float before = ship.HealthFraction < 0f ? 0f : ship.HealthFraction;
        if (!float.IsFinite(before)) return 0f;
        float after = MathF.Min(1f, before + StrategyConstants.RepairPerTick);
        if (!float.IsFinite(after)) return 0f;
        ship.HealthFraction = after;
        return after - before;
    }

    /// <summary>Ticks needed to repair the missing HealthFraction at RepairPerTick (ceil, >= 1).</summary>
    public static int RepairTicks(float healthFraction)
    {
        if (!float.IsFinite(healthFraction) || healthFraction >= 1f) return 0;
        float missing = 1f - MathF.Max(0f, healthFraction);
        return Math.Max(1, (int)MathF.Ceiling(missing / StrategyConstants.RepairPerTick - 0.0001f));
    }

    /// <summary>Resource cost of a ship including all 11 non-ore catalog resources (abstract shipyard).</summary>
    public static ShipCost GetShipCost(ShipClass shipClass, ShipRole role, StrategyTuning tuning)
    {
        tuning ??= new StrategyTuning();
        var cost = new ShipCost();
        float scale;
        long baseTicks;
        switch (shipClass)
        {
            case ShipClass.Small:
            case ShipClass.Civilian:
                scale = 1f;
                baseTicks = tuning.ShipyardBuildTicksSmall;
                break;
            case ShipClass.Medium:
                scale = 4f;
                baseTicks = tuning.ShipyardBuildTicksMedium;
                break;
            case ShipClass.Large:
                scale = 10f;
                baseTicks = tuning.ShipyardBuildTicksLarge;
                break;
            default:
                scale = 1f;
                baseTicks = tuning.ShipyardBuildTicksSmall;
                break;
        }
        float roleFactor = RoleCostFactor(role);
        float f = scale * roleFactor;
        cost.Resources[ResourceKind.Iron] = Round3(20f * f);
        cost.Resources[ResourceKind.Copper] = Round3(10f * f);
        cost.Resources[ResourceKind.Carbon] = Round3(5f * f);
        cost.Resources[ResourceKind.Gold] = Round3(2f * f);
        cost.Resources[ResourceKind.Tritanium] = Round3(1f * f);
        cost.Resources[ResourceKind.Sulfur] = Round3(1f * f);
        cost.Resources[ResourceKind.Uranium] = Round3(1f * f);
        cost.Resources[ResourceKind.Hyperium] = Round3(0.5f * f);
        cost.Resources[ResourceKind.Ammo] = Round3(2f * f);
        cost.Resources[ResourceKind.Fuel] = Round3(2f * f);
        cost.Resources[ResourceKind.Supplies] = Round3(5f * f);
        long ticks = (long)MathF.Round(baseTicks * roleFactor, MidpointRounding.AwayFromZero);
        cost.BuildTicks = Math.Max(1L, ticks);
        return cost;
    }

    private static float RoleCostFactor(ShipRole role)
    {
        switch (role)
        {
            case ShipRole.Combat: return 1f;
            case ShipRole.Escort: return 0.7f;
            case ShipRole.Transport: return 0.6f;
            case ShipRole.Miner: return 0.5f;
            default: return 1f;
        }
    }

    /// <summary>
    /// Abstract shipyard order: staffs an order at a living station if its stock covers the ship cost
    /// (atomic: nothing is deducted on failure). Returns false with a reason in error.
    /// </summary>
    public static bool TryPlaceOrder(StrategyState state, StationRecord station, string blueprintId, ShipRole role, ShipClass shipClass, long tick, StrategyTuning tuning, out string error)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        error = "";
        if (station == null)
        {
            error = "station is null";
            return false;
        }
        if (station.DestroyedAtTick > 0)
        {
            error = "station is destroyed";
            return false;
        }
        if (string.IsNullOrWhiteSpace(blueprintId))
        {
            error = "blueprintId is empty";
            return false;
        }
        if (!Enum.IsDefined(typeof(ShipRole), role) || !Enum.IsDefined(typeof(ShipClass), shipClass))
        {
            error = "invalid role or class";
            return false;
        }
        if (tick < 0) tick = 0;
        ShipCost cost = GetShipCost(shipClass, role, tuning);
        foreach (KeyValuePair<string, float> kv in cost.Resources)
        {
            float have = Current(station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal), kv.Key);
            if (have + 0.0001f < kv.Value)
            {
                error = "insufficient " + kv.Key;
                return false;
            }
        }
        state.Economy ??= new EconomyState();
        state.Economy.ShipOrders ??= new List<ShipOrderRecord>();
        if (state.Economy.NextOrderId <= 0)
        {
            int maxId = 0;
            for (int i = 0; i < state.Economy.ShipOrders.Count; i++)
            {
                if (state.Economy.ShipOrders[i] != null && state.Economy.ShipOrders[i].Id > maxId) maxId = state.Economy.ShipOrders[i].Id;
            }
            state.Economy.NextOrderId = maxId >= int.MaxValue ? int.MaxValue : maxId + 1;
        }
        if (state.Economy.NextOrderId == int.MaxValue)
        {
            error = "order id overflow";
            return false;
        }
        foreach (KeyValuePair<string, float> kv in cost.Resources)
        {
            float taken = TakeStock(station, kv.Key, kv.Value);
            EconomyRules.RecordConsumed(state.Economy, kv.Key, taken);
        }
        long readyTick = tick > long.MaxValue - cost.BuildTicks ? long.MaxValue : tick + cost.BuildTicks;
        var order = new ShipOrderRecord
        {
            Id = state.Economy.NextOrderId++,
            StationId = station.Id,
            FactionId = station.FactionId,
            BlueprintId = blueprintId,
            Role = role,
            Class = shipClass,
            StartTick = tick,
            ReadyTick = readyTick
        };
        int insertAt = state.Economy.ShipOrders.Count;
        while (insertAt > 0 && state.Economy.ShipOrders[insertAt - 1] != null && state.Economy.ShipOrders[insertAt - 1].Id > order.Id) insertAt--;
        state.Economy.ShipOrders.Insert(insertAt, order);
        return true;
    }

    /// <summary>Removes and returns orders whose ReadyTick &lt;= tick, ordered by Id.</summary>
    public static List<ShipOrderRecord> AdvanceShipOrders(StrategyState state, long tick)
    {
        var done = new List<ShipOrderRecord>();
        if (state == null) return done;
        EconomyState? economy = state.Economy;
        if (economy?.ShipOrders == null || economy.ShipOrders.Count == 0) return done;
        for (int i = 0; i < economy.ShipOrders.Count;)
        {
            ShipOrderRecord order = economy.ShipOrders[i];
            if (order == null)
            {
                economy.ShipOrders.RemoveAt(i);
                continue;
            }
            if (order.ReadyTick <= tick)
            {
                done.Add(order);
                economy.ShipOrders.RemoveAt(i);
                continue;
            }
            i++;
        }
        done.Sort((a, b) => a.Id.CompareTo(b.Id));
        return done;
    }

    /// <summary>
    /// 8.1/8.2 recycling abstraction: recovers SalvageFraction of a ship's material cost into the
    /// station stock. Returns the recovered resources.
    /// </summary>
    public static SortedDictionary<string, float> SalvageShip(ShipRecord? ship, StationRecord station, StrategyTuning tuning)
    {
        var recovered = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (ship == null || station == null) return recovered;
        SortedDictionary<string, float> shares = SalvageShares(ship, tuning);
        foreach (KeyValuePair<string, float> kv in shares)
        {
            float added = AddStock(station, kv.Key, kv.Value, OverflowCap);
            if (added > 0f) recovered[kv.Key] = added;
        }
        return recovered;
    }

    /// <summary>
    /// 8.7: raw salvageable shares of a lost ship (SalvageFraction of its material cost, rounded),
    /// without crediting any station. RecordShipLosses stores them in a WreckRecord; WreckRules.Tick
    /// later credits the nearest living station (or loses them on expiry).
    /// </summary>
    public static SortedDictionary<string, float> SalvageShares(ShipRecord? ship, StrategyTuning? tuning)
    {
        var shares = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (ship == null || !Enum.IsDefined(typeof(ShipRole), ship.Role) || !Enum.IsDefined(typeof(ShipClass), ship.Class)) return shares;
        tuning ??= new StrategyTuning();
        float fraction = float.IsFinite(tuning.SalvageFraction) ? Math.Clamp(tuning.SalvageFraction, 0f, 1f) : 0.4f;
        if (fraction <= 0f) return shares;
        ShipCost cost = GetShipCost(ship.Class, ship.Role, tuning);
        foreach (KeyValuePair<string, float> kv in cost.Resources)
        {
            float amount = Round3(kv.Value * fraction);
            if (amount > 0f && ResourceCatalog.IsKnown(kv.Key)) shares[kv.Key] = amount;
        }
        return shares;
    }
}
