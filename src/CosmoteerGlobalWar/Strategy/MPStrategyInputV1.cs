using System;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Halfling.Network;
using Halfling.Serialization;

namespace GlobalWar;

/// <summary>
/// Stage 5 skeleton of the coop strategic contract (StrategyProtocol snapshot/delta/ack/reject).
/// The input type is registered and allowed in AllowMPInput, but sending/applying is implemented in
/// stage 13 (full 2-4 player sync); in stage 5 the strategic layer itself is disabled in multiplayer.
/// </summary>
[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GWStratV1")]
internal sealed class MPStrategyInputV1 : MPInput
{
    private const int MaxPayloadLength = 2_000_000;

    [Serialize]
    public string MessageType { get; private set; } = "snapshot";

    [Serialize]
    public long Seq { get; private set; }

    [Serialize]
    public string Payload { get; private set; } = "";

    private MPStrategyInputV1()
    {
    }

    internal MPStrategyInputV1(string messageType, long seq, string payload)
    {
        MessageType = messageType;
        Seq = seq;
        Payload = payload;
    }

    public override void Execute(GameRoot game, int playerIndex, MessengerID playerID, bool force = false)
    {
        // H6-6: validate the sender and message type before the stage 13 contract stays a no-op.
        if (playerIndex < 0)
        {
            ModEntry.LogOnce("STRAT net rejected reason=invalid-player-index");
            return;
        }
        if (playerID == default)
        {
            ModEntry.LogOnce("STRAT net rejected reason=invalid-sender");
            return;
        }
        // T08: the claimed player index must belong to the messenger sender.
        if (!game.TryGetHumanPlayerIndex(playerID, out int resolved) || resolved != playerIndex)
        {
            ModEntry.LogOnce("STRAT net rejected reason=sender-mismatch playerIndex=" + playerIndex + " sender=" + playerID);
            return;
        }
        if (Seq < 0)
        {
            ModEntry.LogOnce("STRAT net rejected reason=negative-seq seq=" + Seq.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        if (!IsAllowedMessageType(MessageType))
        {
            ModEntry.LogOnce("STRAT net rejected reason=unknown-message-type type=" + (MessageType ?? "null"));
            return;
        }
        if (Payload == null)
        {
            ModEntry.LogOnce("STRAT net rejected reason=invalid-payload");
            return;
        }
        if (Payload.Length > MaxPayloadLength)
        {
            ModEntry.LogOnce("STRAT net rejected reason=payload-too-large");
            return;
        }
        ModEntry.LogOnce("STRAT mp contract only type=" + MessageType + " seq=" + Seq.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _ = game;
        _ = playerIndex;
        _ = playerID;
        _ = force;
    }

    internal static bool IsAllowedMessageType(string? messageType)
    {
        return string.Equals(messageType, "snapshot", StringComparison.Ordinal)
            || string.Equals(messageType, "delta", StringComparison.Ordinal)
            || string.Equals(messageType, "ack", StringComparison.Ordinal)
            || string.Equals(messageType, "reject", StringComparison.Ordinal);
    }
}
