using System;
using System.Collections.Generic;
using System.Linq;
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
        Payload = payload ?? "";
    }

    public override void Execute(GameRoot game, int playerIndex, MessengerID playerID, bool force = false)
    {
        // T06/T09: validate sender, payload shape and tuning signature before touching any ship.
        if (playerIndex < 0 || !game.TryGetHumanPlayerIndex(playerID, out int resolved) || resolved != playerIndex)
        {
            ModEntry.LogOnce("BOOST net rejected reason=sender playerIndex=" + playerIndex + " sender=" + playerID);
            return;
        }
        if (!BoostNetRules.TryParsePayload(Payload, out string sig, out uint[] ids))
        {
            ModEntry.LogOnce("BOOST net rejected reason=invalid-payload");
            return;
        }
        string localSig = BoostNetRules.Signature(BoostManager.Cfg);
        if (!string.Equals(sig, localSig, StringComparison.Ordinal))
        {
            ModEntry.LogOnce("BOOST net rejected reason=tuning-mismatch remote=" + sig + " local=" + localSig);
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
        uint[] ids = ships.Select(s => (uint)s.UniqueID._id).Distinct().Take(BoostNetRules.MaxIds).ToArray();
        if (ids.Length == 0)
        {
            ModEntry.LogOnce("BOOST net skipped reason=no-ships");
            return;
        }
        // T06: tuning signature travels with the request; peers with a different config reject it.
        string sig = BoostNetRules.Signature(BoostManager.Cfg);
        string payload = BoostNetRules.BuildPayload(sig, ids);
        game.NetManager.EnqueueInput(new MPBoostInput(payload));
    }
}
