using System;
using System.Collections.Generic;
using GlobalWar.Core.Strategy;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.1: Core station economy building blocks. Reuses StrategyConstants limits and the existing
/// ProduceStation/repair formulas; all writes to station stock go through AddStock/TakeStock so
/// values stay finite, non-negative and rounded deterministically.
/// </summary>
public static class EconomyRules
{
    public const int StockDecimals = 3;
    public const float StockCap = StrategyConstants.StationCap;
    public const float OverflowCap = StrategyConstants.StationCap * 4f;
    public const float PriceSpread = 0.05f;

    /// <summary>Q75 factory recipes (8.2 integrates them into the tick; 8.1 defines and tests them).</summary>
    public static readonly IReadOnlyList<ProductionRecipe> Recipes = new[]
    {
        new ProductionRecipe("ore-to-iron", ResourceKind.Ore, 1.0f, ResourceKind.Iron, 1.0f),
        new ProductionRecipe("iron-to-supplies", ResourceKind.Iron, 0.01f, ResourceKind.Supplies, 0.005f),
        new ProductionRecipe("supplies-to-ammo", ResourceKind.Supplies, 0.01f, ResourceKind.Ammo, 0.005f)
    };

    public static float Round3(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }
        return MathF.Round(value, StockDecimals, MidpointRounding.AwayFromZero);
    }

    private static float Current(SortedDictionary<string, float> stock, string resource)
    {
        if (stock.TryGetValue(resource, out float value) && float.IsFinite(value) && value > 0f)
        {
            return value;
        }
        return 0f;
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
    /// Existing ProduceStation logic (StrategySim.ProduceStation): supplies/ammo/fuel at
    /// StationProductionPerTick, the other StationStock keys at half rate, cap max(StationCap, current).
    /// </summary>
    public static void ApplyStationProduction(StationRecord station, long tick)
    {
        if (station == null) throw new ArgumentNullException(nameof(station));
        station.LastProductionTick = tick;
        for (int i = 0; i < StrategyInitializer.StationStock.Length; i++)
        {
            string key = StrategyInitializer.StationStock[i];
            float add = key is ResourceKind.Supplies or ResourceKind.Ammo or ResourceKind.Fuel
                ? StrategyConstants.StationProductionPerTick
                : StrategyConstants.StationProductionPerTick * 0.5f;
            float cur = Current(station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal), key);
            float cap = MathF.Max(StrategyConstants.StationCap, cur);
            AddStock(station, key, add, cap);
        }
    }

    /// <summary>
    /// Applies a factory recipe for the given ticks. Atomic: returns 0 and consumes nothing when the
    /// input stock cannot cover inputPerTick * ticks. Returns the rounded output produced.
    /// </summary>
    public static float ApplyRecipe(StationRecord station, ProductionRecipe recipe, int ticks)
    {
        if (station == null) throw new ArgumentNullException(nameof(station));
        if (recipe == null) throw new ArgumentNullException(nameof(recipe));
        if (ticks <= 0) return 0f;
        if (!ResourceCatalog.IsKnown(recipe.Input) || !ResourceCatalog.IsKnown(recipe.Output)) return 0f;
        float inputNeed = recipe.InputPerTick * ticks;
        float output = recipe.OutputPerTick * ticks;
        if (!float.IsFinite(inputNeed) || inputNeed <= 0f || !float.IsFinite(output) || output <= 0f) return 0f;
        SortedDictionary<string, float> inv = station.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        float have = Current(inv, recipe.Input);
        if (have + 0.0001f < inputNeed) return 0f;
        // Atomic output check: if the output stock cannot take the whole output (overflow cap), do nothing.
        float curOut = Current(inv, recipe.Output);
        float outCap = MathF.Max(OverflowCap, curOut);
        float outputRounded = Round3(output);
        if (Round3(outCap - curOut) + 0.0001f < outputRounded) return 0f;
        float taken = TakeStock(station, recipe.Input, inputNeed);
        if (taken + 0.0001f < inputNeed)
        {
            AddStock(station, recipe.Input, taken, OverflowCap);
            return 0f;
        }
        float added = AddStock(station, recipe.Output, output, OverflowCap);
        if (added <= 0f) AddStock(station, recipe.Input, taken, OverflowCap);
        return added;
    }

    /// <summary>
    /// Paid repair at a station: 1 tick = 1 s, +RepairPerTick HealthFraction, costs RepairSupplyPerTick
    /// of station supplies. Returns the applied HealthFraction delta (0 when no supplies/dead/full).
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

    /// <summary>Resource cost of a ship (abstract shipyard, no physical part until 11b).</summary>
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
        cost.Resources[ResourceKind.Iron] = Round3(20f * scale * roleFactor);
        cost.Resources[ResourceKind.Copper] = Round3(10f * scale * roleFactor);
        cost.Resources[ResourceKind.Carbon] = Round3(5f * scale * roleFactor);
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
            TakeStock(station, kv.Key, kv.Value);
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
    /// 8.1 recycling abstraction: recovers SalvageFraction of a ship's material cost into the station
    /// stock. Called by 8.2 when a ship is lost; returns the recovered resources.
    /// </summary>
    public static SortedDictionary<string, float> SalvageShip(ShipRecord? ship, StationRecord station, StrategyTuning tuning)
    {
        var recovered = new SortedDictionary<string, float>(StringComparer.Ordinal);
        if (ship == null || station == null) return recovered;
        if (!Enum.IsDefined(typeof(ShipRole), ship.Role) || !Enum.IsDefined(typeof(ShipClass), ship.Class)) return recovered;
        tuning ??= new StrategyTuning();
        float fraction = float.IsFinite(tuning.SalvageFraction) ? Math.Clamp(tuning.SalvageFraction, 0f, 1f) : 0.4f;
        if (fraction <= 0f) return recovered;
        ShipCost cost = GetShipCost(ship.Class, ship.Role, tuning);
        foreach (KeyValuePair<string, float> kv in cost.Resources)
        {
            float amount = Round3(kv.Value * fraction);
            if (amount <= 0f) continue;
            float added = AddStock(station, kv.Key, amount, OverflowCap);
            if (added > 0f) recovered[kv.Key] = added;
        }
        return recovered;
    }
}
