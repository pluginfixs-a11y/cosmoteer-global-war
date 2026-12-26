using System;
using System.Collections.Generic;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// Maps strategic ship classes to vanilla builtin ship IDs (BuiltinShipRules.ID = ship file name).
/// All ids were checked against Data/builtin_ships/*/builtins_*.rules; the game adapter also
/// verifies every id via BuiltinShips.TryGetShip at startup (log STRAT blueprints).
/// </summary>
public static class BlueprintCatalog
{
    private static readonly Dictionary<string, Dictionary<ShipClass, string[]>> Table = new Dictionary<string, Dictionary<ShipClass, string[]>>(StringComparer.Ordinal)
    {
        ["imperium"] = new Dictionary<ShipClass, string[]>
        {
            [ShipClass.Small] = new[] { "Falconet", "Merlin", "Kestrel" },
            [ShipClass.Medium] = new[] { "Vulture", "Kingfisher" },
            [ShipClass.Large] = new[] { "Griffin", "Zeno" },
            [ShipClass.Civilian] = new[] { "Auklet", "Dovekie" }
        },
        ["cabal"] = new Dictionary<ShipClass, string[]>
        {
            [ShipClass.Small] = new[] { "Glimmer", "Glint", "Lux" },
            [ShipClass.Medium] = new[] { "Flamelicker", "Sainted Pyre" },
            [ShipClass.Large] = new[] { "Vega", "Canopus" },
            [ShipClass.Civilian] = new[] { "Dia", "Missionary" }
        },
        ["fringe"] = new Dictionary<ShipClass, string[]>
        {
            [ShipClass.Small] = new[] { "Bottomfeeder", "Marigold", "Haywire" },
            [ShipClass.Medium] = new[] { "Hardhat", "Wrangler" },
            [ShipClass.Large] = new[] { "Roko's Revenge", "Tenderizer" },
            [ShipClass.Civilian] = new[] { "Courier", "Shamal" }
        },
        ["monolith"] = new Dictionary<ShipClass, string[]>
        {
            [ShipClass.Small] = new[] { "Cartridge", "Byte", "Toothpick" },
            [ShipClass.Medium] = new[] { "Triad", "Gunner" },
            [ShipClass.Large] = new[] { "Enforcer", "Khyber" },
            [ShipClass.Civilian] = new[] { "Package Distributor", "Minor Shipper" }
        }
    };

    private static readonly Dictionary<string, string[]> EscortTable = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["imperium"] = new[] { "Black Knight", "Asio" },
        ["cabal"] = new[] { "Whisp", "Stargazer" },
        ["fringe"] = new[] { "Marauder", "Phalanx II Medium Escort" },
        ["monolith"] = new[] { "Bombardier", "Vindicator" }
    };

    public static IReadOnlyList<string> ForClass(string blueprintFaction, ShipClass shipClass)
    {
        if (!Table.TryGetValue(blueprintFaction, out Dictionary<ShipClass, string[]>? byClass)
            || !byClass.TryGetValue(shipClass, out string[]? ids))
        {
            throw new ArgumentException("Unknown blueprint faction/class: " + blueprintFaction + "/" + shipClass);
        }
        return ids;
    }

    public static IReadOnlyList<string> ForEscort(string blueprintFaction)
    {
        if (!EscortTable.TryGetValue(blueprintFaction, out string[]? ids))
        {
            throw new ArgumentException("Unknown blueprint faction: " + blueprintFaction);
        }
        return ids;
    }

    public static string Pick(string blueprintFaction, ShipClass shipClass, ulong seed)
    {
        IReadOnlyList<string> ids = ForClass(blueprintFaction, shipClass);
        return ids[(int)(seed % (ulong)ids.Count)];
    }

    public static string PickEscort(string blueprintFaction, ulong seed)
    {
        IReadOnlyList<string> ids = ForEscort(blueprintFaction);
        return ids[(int)(seed % (ulong)ids.Count)];
    }

    public static string PickForRole(int factionId, ShipRole role, ulong seed)
    {
        string bx = StrategyFactions.BlueprintFactionFor(factionId);
        return role switch
        {
            ShipRole.Escort => PickEscort(bx, seed),
            ShipRole.Transport or ShipRole.Miner => Pick(bx, ShipClass.Civilian, seed),
            _ => Pick(bx, ShipClass.Small, seed)
        };
    }

    public static IReadOnlyList<string> AllIds()
    {
        var result = new List<string>();
        foreach (string faction in new[] { "imperium", "cabal", "fringe", "monolith" })
        {
            foreach (ShipClass c in new[] { ShipClass.Small, ShipClass.Medium, ShipClass.Large, ShipClass.Civilian })
            {
                result.AddRange(ForClass(faction, c));
            }
            result.AddRange(ForEscort(faction));
        }
        return result;
    }
}
