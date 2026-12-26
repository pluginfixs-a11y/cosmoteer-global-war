using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlobalWar.Core.Strategy;

public enum StrategyMessageType
{
    Snapshot = 0,
    Delta = 1,
    Ack = 2,
    Reject = 3
}

public enum StrategyEntityKind
{
    Fleet = 0,
    Convoy = 1,
    Station = 2,
    Sector = 3,
    Event = 4
}

public enum StrategyDeltaOpKind
{
    Replace = 0,
    Remove = 1,
    Upsert = 2
}

public enum StrategyRejectReason
{
    StaleSeq = 0,
    UnknownBase = 1,
    InvalidPayload = 2,
    NotHost = 3
}

public sealed class StrategySnapshot
{
    public int ProtocolVersion { get; set; } = 1;
    public long Seq { get; set; }
    public long Tick { get; set; }
    public string StateJson { get; set; } = "";
}

public sealed class StrategyDeltaOp
{
    public StrategyDeltaOpKind Op { get; set; }
    public StrategyEntityKind EntityKind { get; set; }
    public int Id { get; set; }
    public string Json { get; set; } = "";
}

public sealed class StrategyDelta
{
    public long Seq { get; set; }
    public long BaseSeq { get; set; }
    public long Tick { get; set; }
    public List<StrategyDeltaOp> Ops { get; set; } = new List<StrategyDeltaOp>();
}

public sealed class StrategyAck
{
    public long Seq { get; set; }
    public long AppliedTick { get; set; }
}

public sealed class StrategyReject
{
    public long Seq { get; set; }
    public StrategyRejectReason Reason { get; set; }
    public string Detail { get; set; } = "";
}

public static class StrategyProtocol
{
    public const int ProtocolVersion = 1;

    public static string Serialize<T>(T message)
    {
        return JsonSerializer.Serialize(message, StrategyHash.JsonOptions);
    }

    public static T Deserialize<T>(string json)
    {
        T? message = JsonSerializer.Deserialize<T>(json, StrategyHash.JsonOptions);
        if (message == null)
        {
            throw new InvalidOperationException("Strategy protocol message is null");
        }
        return message;
    }
}

/// <summary>
/// Host authority rules for the coop contract (skeleton only in stage 5, full sync in stage 13).
/// The host is the only producer of snapshot/delta and sequence numbers; clients send ack/reject.
/// </summary>
public static class StrategyAuthority
{
    public static bool CanApply(bool localIsHost, StrategyMessageType type, out StrategyRejectReason reason)
    {
        reason = StrategyRejectReason.NotHost;
        if (localIsHost)
        {
            // Host applies only client acknowledgements/rejections of its own messages.
            if (type == StrategyMessageType.Ack || type == StrategyMessageType.Reject)
            {
                return true;
            }
            reason = StrategyRejectReason.NotHost;
            return false;
        }
        // Client applies only host-produced snapshot/delta.
        if (type == StrategyMessageType.Snapshot || type == StrategyMessageType.Delta)
        {
            return true;
        }
        reason = StrategyRejectReason.InvalidPayload;
        return false;
    }

    public static StrategyReject? ValidateDelta(StrategyDelta delta, long lastAckedSeq)
    {
        if (delta == null)
        {
            return new StrategyReject { Seq = -1, Reason = StrategyRejectReason.InvalidPayload, Detail = "delta is null" };
        }
        if (delta.Seq <= lastAckedSeq)
        {
            return new StrategyReject { Seq = delta.Seq, Reason = StrategyRejectReason.StaleSeq, Detail = "seq <= lastAckedSeq" };
        }
        if (delta.BaseSeq != lastAckedSeq)
        {
            return new StrategyReject { Seq = delta.Seq, Reason = StrategyRejectReason.UnknownBase, Detail = "baseSeq != lastAckedSeq" };
        }
        if (delta.Ops == null)
        {
            return new StrategyReject { Seq = delta.Seq, Reason = StrategyRejectReason.InvalidPayload, Detail = "ops is null" };
        }
        for (int i = 0; i < delta.Ops.Count; i++)
        {
            StrategyDeltaOp? op = delta.Ops[i];
            if (op == null)
            {
                return new StrategyReject { Seq = delta.Seq, Reason = StrategyRejectReason.InvalidPayload, Detail = "op is null" };
            }
            if (string.IsNullOrEmpty(op.Json) && op.Op != StrategyDeltaOpKind.Remove)
            {
                return new StrategyReject { Seq = delta.Seq, Reason = StrategyRejectReason.InvalidPayload, Detail = "empty op json" };
            }
        }
        return null;
    }
}
