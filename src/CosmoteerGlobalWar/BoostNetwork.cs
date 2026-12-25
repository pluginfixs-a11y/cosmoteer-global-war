using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Ships;
using Halfling.Network;
using Halfling.Serialization;

namespace GlobalWar;

[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GWBoostV1")]
internal sealed class MPBoostInput : MPInput
{
    [Serialize]
    public string Payload { get; private set; } = "";

    private MPBoostInput()
    {
    }

    internal MPBoostInput(string payload)
    {
        Payload = payload;
    }

    public override void Execute(GameRoot game, int playerIndex, MessengerID playerID, bool force = false)
    {
        if (Payload.Length > 20000)
        {
            return;
        }
        if (!game.TryGetHumanPlayerIndex(playerID, out int resolved) || resolved != playerIndex || playerIndex < 0)
        {
            ModEntry.Log("BOOST net rejected: playerIndex=" + playerIndex + " resolved=" + resolved + " sender=" + playerID);
            return;
        }
        uint[]? ids;
        try
        {
            ids = JsonSerializer.Deserialize<uint[]>(Payload);
        }
        catch (JsonException)
        {
            return;
        }
        if (ids == null || ids.Length == 0 || ids.Length > 256)
        {
            return;
        }
        double now = (double)game.Sim.LogicalTime;
        foreach (uint rawId in ids)
        {
            Ship? ship = game.Sim.Ships[new ObjectID(rawId)];
            if (ship == null)
            {
                continue;
            }
            bool authorized = force || (ship.Metadata.PlayerIndex == playerIndex && ship.Commands.IsCommandableBy(playerIndex));
            if (!authorized)
            {
                ModEntry.Log("BOOST net unauthorized ship=" + rawId + " owner=" + ship.Metadata.PlayerIndex + " player=" + playerIndex);
                continue;
            }
            BoostManager.HandleToggle(ship, now);
        }
    }
}

internal static class BoostNetwork
{
    public static void RequestToggle(GameRoot game, IEnumerable<Ship> ships)
    {
        if (game == null || game.NetManager == null || game.NetManager.IsViewingReplay || game.LocalPlayerIndex < 0)
        {
            return;
        }
        uint[] ids = ships.Select(s => (uint)s.UniqueID._id).Distinct().Take(256).ToArray();
        if (ids.Length == 0)
        {
            return;
        }
        string payload = JsonSerializer.Serialize(ids);
        game.NetManager.EnqueueInput(new MPBoostInput(payload));
    }
}
