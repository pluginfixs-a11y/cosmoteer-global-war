using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace GlobalWar.Tests;

public class BoostNetRulesTests
{
    [Fact]
    public void Signature_Stable_IgnoresHotkey_ChangesWithTuning()
    {
        var a = new BoostTuning();
        var b = new BoostTuning { Hotkey = "L" };
        Assert.Equal(BoostNetRules.Signature(a), BoostNetRules.Signature(b));
        Assert.Equal(16, BoostNetRules.Signature(a).Length);
        Assert.Equal(BoostNetRules.Signature(null), BoostNetRules.Signature(new BoostTuning()));

        var changed = new BoostTuning { BaseMultiplier = 6.0 };
        Assert.NotEqual(BoostNetRules.Signature(a), BoostNetRules.Signature(changed));

        var ai = new BoostTuning { AiBoostEnabled = false };
        Assert.NotEqual(BoostNetRules.Signature(a), BoostNetRules.Signature(ai));

        var zero = new BoostTuning { BonusPerSuperEngine = 0.0 };
        var negZero = new BoostTuning { BonusPerSuperEngine = -0.0 };
        Assert.Equal(BoostNetRules.Signature(zero), BoostNetRules.Signature(negZero));
    }

    [Fact]
    public void Payload_Roundtrip_DeduplicatesAndCapsIds()
    {
        string sig = BoostNetRules.Signature(new BoostTuning());
        string payload = BoostNetRules.BuildPayload(sig, new uint[] { 5, 5, 7, 7, 9 });
        Assert.True(BoostNetRules.TryParsePayload(payload, out string parsedSig, out uint[] ids));
        Assert.Equal(sig, parsedSig);
        Assert.Equal(new uint[] { 5, 7, 9 }, ids);

        uint[] many = Enumerable.Range(1, 300).Select(i => (uint)i).ToArray();
        string capped = BoostNetRules.BuildPayload(sig, many);
        Assert.True(BoostNetRules.TryParsePayload(capped, out _, out uint[] parsedMany));
        Assert.Equal(BoostNetRules.MaxIds, parsedMany.Length);

        Assert.True(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[3,3,4]}", out _, out uint[] manual));
        Assert.Equal(new uint[] { 3, 4 }, manual);
    }

    [Fact]
    public void Payload_RejectsBrokenShapesLimitsAndBadValues()
    {
        string sig = BoostNetRules.Signature(new BoostTuning());
        Assert.False(BoostNetRules.TryParsePayload(null, out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("not json", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("[]", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"ids\":[1]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig.ToUpperInvariant() + "\",\"ids\":[1]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"short\",\"ids\":[1]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[-1]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[1.5]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[\"1\"]}", out _, out _));
        Assert.False(BoostNetRules.TryParsePayload("{\"sig\":\"" + sig + "\",\"ids\":[99999999999]}", out _, out _));
        string tooMany = "{\"sig\":\"" + sig + "\",\"ids\":[" + string.Join(",", Enumerable.Range(1, BoostNetRules.MaxIds + 1)) + "]}";
        Assert.False(BoostNetRules.TryParsePayload(tooMany, out _, out _));
        string tooLong = "{\"sig\":\"" + sig + "\",\"ids\":[1],\"pad\":\"" + new string('x', BoostNetRules.MaxPayloadLength) + "\"}";
        Assert.False(BoostNetRules.TryParsePayload(tooLong, out _, out _));
    }

    [Fact]
    public void Authorization_CreativeSentinel_AcceptsAnyCommandableShip_RejectsUncommandableAndWrongOwner()
    {
        // Creative: local human index is -4, ships carry PlayerIndex 0, IsCommandableBy(-4) is true.
        Assert.True(BoostNetRules.IsShipAuthorizedForBoost(BoostNetRules.CreativePlayerIndex, 0, commandableBySender: true, creativeMode: true));
        Assert.False(BoostNetRules.IsShipAuthorizedForBoost(BoostNetRules.CreativePlayerIndex, 0, commandableBySender: false, creativeMode: true));
        // The -4 sentinel is only valid in Creative; outside it must be rejected.
        Assert.False(BoostNetRules.IsShipAuthorizedForBoost(BoostNetRules.CreativePlayerIndex, 0, commandableBySender: true, creativeMode: false));
        // Career/GW: owner index must match and sender must be non-negative.
        Assert.True(BoostNetRules.IsShipAuthorizedForBoost(1, 1, commandableBySender: true, creativeMode: false));
        Assert.False(BoostNetRules.IsShipAuthorizedForBoost(1, 2, commandableBySender: true, creativeMode: false));
        Assert.False(BoostNetRules.IsShipAuthorizedForBoost(0, -4, commandableBySender: true, creativeMode: false));
        Assert.False(BoostNetRules.IsShipAuthorizedForBoost(-5, -4, commandableBySender: true, creativeMode: false));
    }

    [Fact]
    public void Ownership_LocalPlayer_RequiresOwnerMatchAndCommandable_ExceptCreativeSentinel()
    {
        Assert.True(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: false, localPlayerIndex: 1, shipOwnerPlayerIndex: 1, commandableByLocal: true));
        Assert.False(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: false, localPlayerIndex: 1, shipOwnerPlayerIndex: 2, commandableByLocal: true));
        Assert.False(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: false, localPlayerIndex: 1, shipOwnerPlayerIndex: 1, commandableByLocal: false));
        Assert.False(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: false, localPlayerIndex: -1, shipOwnerPlayerIndex: 0, commandableByLocal: true));
        Assert.True(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: true, localPlayerIndex: BoostNetRules.CreativePlayerIndex, shipOwnerPlayerIndex: 0, commandableByLocal: true));
        Assert.False(BoostNetRules.IsShipOwnedByLocal(creativeSentinel: true, localPlayerIndex: BoostNetRules.CreativePlayerIndex, shipOwnerPlayerIndex: 0, commandableByLocal: false));
    }

    [Fact]
    public void RequestToggle_Guard_ReplayAndLocalIndex_WithCreativeSentinel()
    {
        Assert.True(BoostNetRules.CanSendBoostRequest(isViewingReplay: false, localPlayerIndex: 0, creativeSentinel: false));
        Assert.True(BoostNetRules.CanSendBoostRequest(isViewingReplay: false, localPlayerIndex: BoostNetRules.CreativePlayerIndex, creativeSentinel: true));
        Assert.False(BoostNetRules.CanSendBoostRequest(isViewingReplay: false, localPlayerIndex: BoostNetRules.CreativePlayerIndex, creativeSentinel: false));
        Assert.False(BoostNetRules.CanSendBoostRequest(isViewingReplay: false, localPlayerIndex: -1, creativeSentinel: false));
        Assert.False(BoostNetRules.CanSendBoostRequest(isViewingReplay: true, localPlayerIndex: 0, creativeSentinel: true));
    }

    [Fact]
    public void InputSource_SinglePlayer_AllowsAnyLocalIndex()
    {
        Assert.True(BoostNetRules.IsInputSourceAllowed(0, isMultiplayer: false, hasResolvedSender: false, resolvedSenderIndex: -1, creativeSentinel: false));
        Assert.True(BoostNetRules.IsInputSourceAllowed(BoostNetRules.CreativePlayerIndex, isMultiplayer: false, hasResolvedSender: true, resolvedSenderIndex: BoostNetRules.CreativePlayerIndex, creativeSentinel: true));
    }

    [Fact]
    public void InputSource_MultiplayerCareer_RequiresKnownMatchingNonNegativeSender()
    {
        Assert.True(BoostNetRules.IsInputSourceAllowed(1, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: 1, creativeSentinel: false));
        Assert.True(BoostNetRules.IsInputSourceAllowed(0, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: 0, creativeSentinel: false));
        Assert.False(BoostNetRules.IsInputSourceAllowed(1, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: 2, creativeSentinel: false));
        Assert.False(BoostNetRules.IsInputSourceAllowed(1, isMultiplayer: true, hasResolvedSender: false, resolvedSenderIndex: -1, creativeSentinel: false));
        Assert.False(BoostNetRules.IsInputSourceAllowed(-5, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: -5, creativeSentinel: false));
        Assert.False(BoostNetRules.IsInputSourceAllowed(BoostNetRules.CreativePlayerIndex, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: BoostNetRules.CreativePlayerIndex, creativeSentinel: false));
    }

    [Fact]
    public void InputSource_MultiplayerCreative_SentinelOnlyForKnownCreativeHuman()
    {
        Assert.True(BoostNetRules.IsInputSourceAllowed(BoostNetRules.CreativePlayerIndex, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: BoostNetRules.CreativePlayerIndex, creativeSentinel: true));
        Assert.False(BoostNetRules.IsInputSourceAllowed(BoostNetRules.CreativePlayerIndex, isMultiplayer: true, hasResolvedSender: false, resolvedSenderIndex: -1, creativeSentinel: true));
        Assert.False(BoostNetRules.IsInputSourceAllowed(-5, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: -5, creativeSentinel: true));
        Assert.False(BoostNetRules.IsInputSourceAllowed(BoostNetRules.CreativePlayerIndex, isMultiplayer: true, hasResolvedSender: true, resolvedSenderIndex: 0, creativeSentinel: true));
    }

    [Fact]
    public void BuildPayload_EmptyIds_ProducesUnparseablePayload()
    {
        string payload = BoostNetRules.BuildPayload(BoostNetRules.Signature(new BoostTuning()), Array.Empty<uint>());
        Assert.False(BoostNetRules.TryParsePayload(payload, out _, out _));
        var empty = new List<uint>();
        string payload2 = BoostNetRules.BuildPayload(BoostNetRules.Signature(new BoostTuning()), empty);
        Assert.False(BoostNetRules.TryParsePayload(payload2, out _, out _));
    }
}
