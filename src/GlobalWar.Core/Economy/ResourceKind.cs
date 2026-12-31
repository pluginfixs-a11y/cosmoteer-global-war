using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Economy;

/// <summary>Q68 cargo categories: A industrial resources, B station goods, C military supplies, D all together.</summary>
public enum ResourceCategory
{
    RawOre = 0,
    Material = 1,
    Goods = 2,
    Military = 3
}

public sealed record ResourceDef(string Id, ResourceCategory Category, float BasePrice);

/// <summary>8.1: canonical resource ids (they match the existing station/convoy/ship stock keys).</summary>
public static class ResourceKind
{
    public const string Ore = "ore";
    public const string Iron = "iron";
    public const string Copper = "copper";
    public const string Carbon = "carbon";
    public const string Gold = "gold";
    public const string Tritanium = "tritanium";
    public const string Sulfur = "sulfur";
    public const string Uranium = "uranium";
    public const string Hyperium = "hyperium";
    public const string Supplies = "supplies";
    public const string Ammo = "ammo";
    public const string Fuel = "fuel";
}

/// <summary>
/// 8.1 (Q68): the 12 resource ids actually used by the strategy layer: 8 ores/goods from
/// StrategyInitializer.Goods / AsteroidFieldLayout.Ores, supplies/ammo/fuel and the ore carried by
/// mining convoys. No new item ids are introduced in the mod; base prices feed PriceTable (Q75).
/// </summary>
public static class ResourceCatalog
{
    public static readonly IReadOnlyList<ResourceDef> All = new[]
    {
        new ResourceDef(ResourceKind.Ore, ResourceCategory.RawOre, 4f),
        new ResourceDef(ResourceKind.Iron, ResourceCategory.Material, 10f),
        new ResourceDef(ResourceKind.Copper, ResourceCategory.Material, 12f),
        new ResourceDef(ResourceKind.Carbon, ResourceCategory.Material, 8f),
        new ResourceDef(ResourceKind.Gold, ResourceCategory.Material, 25f),
        new ResourceDef(ResourceKind.Tritanium, ResourceCategory.Material, 30f),
        new ResourceDef(ResourceKind.Sulfur, ResourceCategory.Material, 9f),
        new ResourceDef(ResourceKind.Uranium, ResourceCategory.Material, 20f),
        new ResourceDef(ResourceKind.Hyperium, ResourceCategory.Material, 35f),
        new ResourceDef(ResourceKind.Supplies, ResourceCategory.Goods, 6f),
        new ResourceDef(ResourceKind.Ammo, ResourceCategory.Military, 8f),
        new ResourceDef(ResourceKind.Fuel, ResourceCategory.Military, 8f)
    };

    public static readonly IReadOnlyList<string> Ids = BuildIds();

    private static readonly Dictionary<string, ResourceDef> ById = BuildIndex();

    private static IReadOnlyList<string> BuildIds()
    {
        var ids = new string[All.Count];
        for (int i = 0; i < All.Count; i++) ids[i] = All[i].Id;
        return ids;
    }

    private static Dictionary<string, ResourceDef> BuildIndex()
    {
        var index = new Dictionary<string, ResourceDef>(All.Count, StringComparer.Ordinal);
        for (int i = 0; i < All.Count; i++) index[All[i].Id] = All[i];
        return index;
    }

    public static bool IsKnown(string? id)
    {
        return !string.IsNullOrEmpty(id) && ById.ContainsKey(id);
    }

    public static bool TryGet(string? id, out ResourceDef def)
    {
        if (string.IsNullOrEmpty(id))
        {
            def = null!;
            return false;
        }
        return ById.TryGetValue(id, out def!);
    }

    public static float BasePrice(string id)
    {
        return TryGet(id, out ResourceDef def) ? def.BasePrice : 0f;
    }
}
