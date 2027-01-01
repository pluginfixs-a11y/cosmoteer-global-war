using System;
using System.Collections.Generic;
using System.Linq;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Modes.Creative;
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
        // T05-fix: Creative gives every human (SP and MP) the sentinel index -4 (GetInitHumanPlayerIndex);
        // other negative indexes (-5 = unknown sender from GetHumanPlayerIndex(allowUnknown:true)) fail.
        bool creativeSentinel = playerIndex == BoostNetRules.CreativePlayerIndex && game.Mode is CreativeGameModeManager;
        if ((playerIndex < 0 && !creativeSentinel) || !game.TryGetHumanPlayerIndex(playerID, out int resolved) || resolved != playerIndex)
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
            // 036 (iceman-b9 major): a late/duplicate MP input may name a destroyed/disposed ship;
            // never touch it (no state creation for a ship that left the sim).
            if (ship.IsDisposed || !ship.ExistsInSim(game.Sim))
            {
                ModEntry.LogOnce("BOOST net skipped reason=ship gone ship=" + rawId);
                continue;
            }
            // T05-fix: Creative ships carry PlayerIndex 0 (LocalPlayerIndex = -4), so the owner-index
            // equality must not be required for the Creative sentinel; IsCommandableBy(-4) is true.
            bool authorized = force || BoostNetRules.IsShipAuthorizedForBoost(playerIndex, ship.Metadata.PlayerIndex, ship.Commands.IsCommandableBy(playerIndex), creativeSentinel);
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
        // T05-fix: Creative uses LocalPlayerIndex = -4 for the local human in SP and MP, so only block
        // negative indexes outside Creative (e.g. an observer in a non-Creative multiplayer game).
        bool creativeSentinel = game != null && game.LocalPlayerIndex == BoostNetRules.CreativePlayerIndex
            && game.Mode is CreativeGameModeManager && game.NetManager != null
            && game.TryGetHumanPlayerIndex(game.NetManager.LocalPlayerID, out int self)
            && self == BoostNetRules.CreativePlayerIndex;
        if (game == null || game.NetManager == null
            || !BoostNetRules.CanSendBoostRequest(game.NetManager.IsViewingReplay, game.LocalPlayerIndex, creativeSentinel))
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
