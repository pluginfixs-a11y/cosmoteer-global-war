using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GlobalWar;

/// <summary>
/// T06/T09/T10: pure (game-free) rules for the G1 boost MP payload: tuning signature and a strict
/// payload parser (length/count/format limits, deduplicated ids). Linked into GlobalWar.Tests.
/// </summary>
public static class BoostNetRules
{
    public const int MaxPayloadLength = 4096;
    public const int MaxIds = 256;
    /// <summary>
    /// T05-fix: CreativeGameModeManager.GetInitHumanPlayerIndex returns -4 for every human player
    /// (SP and MP); vanilla CommandManager.IsCommandableBy(-4) accepts any ship. The boost input path
    /// must accept this sentinel only for CreativeGameModeManager, while -5 (unknown sender) stays rejected.
    /// </summary>
    public const int CreativePlayerIndex = -4;
    private const int SignatureLength = 16;

    /// <summary>
    /// T05-fix: may a sender toggle boost on a ship? Non-Creative players only own ships whose
    /// Metadata.PlayerIndex matches; Creative gives every human the sentinel -4 while ships carry
    /// PlayerIndex 0 (PlaceShipState/NewShipState) and vanilla CommandManager.IsCommandableBy(-4)
    /// accepts any ship, so in Creative the commandable check alone decides.
    /// </summary>
    public static bool IsShipAuthorizedForBoost(int playerIndex, int shipOwnerPlayerIndex, bool commandableBySender, bool creativeMode)
    {
        return IsShipOwnedByLocal(creativeMode, playerIndex, shipOwnerPlayerIndex, commandableBySender);
    }

    /// <summary>
    /// T05: may the local player toggle boost on this ship? In Career/GlobalWar the ship owner index
    /// must equal the local index; in Creative (sentinel -4) any commandable ship is allowed (vanilla
    /// CommandManager.IsCommandableBy(-4) == true).
    /// </summary>
    public static bool IsShipOwnedByLocal(bool creativeSentinel, int localPlayerIndex, int shipOwnerPlayerIndex, bool commandableByLocal)
    {
        if (!commandableByLocal)
        {
            return false;
        }
        if (creativeSentinel)
        {
            return true;
        }
        return localPlayerIndex >= 0 && shipOwnerPlayerIndex == localPlayerIndex;
    }

    /// <summary>
    /// T05: may the local player enqueue a boost request? Replays never send; negative local indexes
    /// are only valid for the Creative sentinel (-4), not for observers in other modes.
    /// </summary>
    public static bool CanSendBoostRequest(bool isViewingReplay, int localPlayerIndex, bool creativeSentinel)
    {
        if (isViewingReplay)
        {
            return false;
        }
        return localPlayerIndex >= 0 || creativeSentinel;
    }

    /// <summary>
    /// T08: may a boost MPInput from this source index be accepted? Single player (BaseSPManager) passes
    /// the local index as-is (0 in Career/GW, sentinel -4 in Creative). In multiplayer the sender must be
    /// a known human player id whose resolved index equals sourcePlayerIndex; the Creative sentinel -4
    /// is accepted only for CreativeGameModeManager, so -5 (unknown sender) is always rejected.
    /// </summary>
    public static bool IsInputSourceAllowed(int sourcePlayerIndex, bool isMultiplayer, bool hasResolvedSender, int resolvedSenderIndex, bool creativeSentinel)
    {
        if (!isMultiplayer)
        {
            return true;
        }
        if (creativeSentinel)
        {
            return sourcePlayerIndex == CreativePlayerIndex && hasResolvedSender && resolvedSenderIndex == CreativePlayerIndex;
        }
        return sourcePlayerIndex >= 0 && hasResolvedSender && resolvedSenderIndex == sourcePlayerIndex;
    }

    /// <summary>FNV-1a 64-bit over every BoostTuning field except Hotkey (a client hotkey may differ).</summary>
    public static string Signature(BoostTuning? tuning)
    {
        BoostTuning t = tuning ?? new BoostTuning();
        ulong hash = 14695981039346656037UL;
        void Mix(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                hash ^= text[i];
                hash *= 1099511628211UL;
            }
            hash ^= (byte)'|';
            hash *= 1099511628211UL;
        }
        void MixDouble(double value)
        {
            // Normalize negative zero so -0.0 and 0.0 share a signature.
            double v = value == 0.0 ? 0.0 : value;
            Mix(v.ToString("R", CultureInfo.InvariantCulture));
        }
        MixDouble(t.ChargeSeconds);
        MixDouble(t.BaseMultiplier);
        MixDouble(t.BonusPerSuperEngine);
        MixDouble(t.MaxMultiplier);
        MixDouble(t.SmallShipMassTonnes);
        MixDouble(t.HugeShipMassTonnes);
        MixDouble(t.HugeShipSizeScale);
        MixDouble(t.ChargeMaxSpeedFactor);
        MixDouble(t.ActiveTurnRateFactor);
        MixDouble(t.RecoverySeconds);
        MixDouble(t.RecoverySmallScale);
        MixDouble(t.RecoveryHugeScale);
        Mix(t.AiBoostEnabled ? "1" : "0");
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    public static string BuildPayload(string signature, IEnumerable<uint>? ids)
    {
        var list = new List<uint>();
        var seen = new HashSet<uint>();
        if (ids != null)
        {
            foreach (uint id in ids)
            {
                if (list.Count >= MaxIds)
                {
                    break;
                }
                if (seen.Add(id))
                {
                    list.Add(id);
                }
            }
        }
        var sb = new StringBuilder(32 + list.Count * 8);
        sb.Append("{\"sig\":\"").Append(signature ?? "").Append("\",\"ids\":[");
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append(list[i].ToString(CultureInfo.InvariantCulture));
        }
        sb.Append("]}");
        return sb.ToString();
    }

    public static bool TryParsePayload(string? payload, out string signature, out uint[] ids)
    {
        signature = "";
        ids = Array.Empty<uint>();
        if (string.IsNullOrEmpty(payload) || payload.Length > MaxPayloadLength)
        {
            return false;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            if (!root.TryGetProperty("sig", out JsonElement sigEl) || sigEl.ValueKind != JsonValueKind.String)
            {
                return false;
            }
            string? sigText = sigEl.GetString();
            if (sigText == null || sigText.Length != SignatureLength || !IsLowerHex(sigText))
            {
                return false;
            }
            if (!root.TryGetProperty("ids", out JsonElement idsEl) || idsEl.ValueKind != JsonValueKind.Array)
            {
                return false;
            }
            int rawCount = idsEl.GetArrayLength();
            if (rawCount <= 0 || rawCount > MaxIds)
            {
                return false;
            }
            var seen = new HashSet<uint>();
            var list = new List<uint>(rawCount);
            foreach (JsonElement item in idsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetUInt32(out uint id))
                {
                    return false;
                }
                if (seen.Add(id))
                {
                    list.Add(id);
                }
            }
            if (list.Count == 0)
            {
                return false;
            }
            signature = sigText;
            ids = list.ToArray();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsLowerHex(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }
}
