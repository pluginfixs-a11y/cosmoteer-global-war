using System;
using GlobalWar.Core.Strategy;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>Core coverage for the war map event summary formatter (all 6 event kinds + malformed summary).</summary>
public class StrategyEventTextTests
{
    private static string FormatInline(StrategyEvent ev)
    {
        return StrategyEventText.Format(ev, kind => kind switch
        {
            StrategyEventKind.BattleResolved => "{0}|{1}|{2}|{3}",
            StrategyEventKind.RealBattleResolved => "{0}|{1}|{2}|{3}",
            StrategyEventKind.BattlePendingReal => "{0}|{1}|{2}",
            _ => "{0}|{1}"
        }, faction => "F" + faction);
    }

    [Fact]
    public void Format_BattleResolved_UsesWinnerFactionAndLosses()
    {
        var ev = new StrategyEvent { Kind = StrategyEventKind.BattleResolved, FactionA = 0, FactionB = 1, Tick = 1264, Summary = "winner=2 lostA=3 lostB=1 rawA=10 rawB=4" };
        Assert.Equal("F2|3|1|1264", FormatInline(ev));
    }

    [Fact]
    public void Format_BattleResolved_MalformedSummaryUsesPlaceholdersAndNeutral()
    {
        var ev = new StrategyEvent { Kind = StrategyEventKind.BattleResolved, Tick = 42, Summary = "" };
        Assert.Equal("F-1|?|?|42", FormatInline(ev));
        var negative = new StrategyEvent { Kind = StrategyEventKind.BattleResolved, Tick = 7, Summary = "winner= lostA=-1 lostB=x" };
        Assert.Equal("F-1|?|?|7", FormatInline(negative));
    }

    [Fact]
    public void Format_RealBattleResolved_UsesWinnerFactionAndLosses()
    {
        var ev = new StrategyEvent { Kind = StrategyEventKind.RealBattleResolved, Tick = 500, Summary = "real-battle tick=500 winner=1 lostA=2 lostB=4" };
        Assert.Equal("F1|2|4|500", FormatInline(ev));
        Assert.Equal("RealBattleResolved", StrategyEventText.KindSuffix(ev));
    }

    [Fact]
    public void Format_BattlePendingReal_HasBothFactionsAndTick()
    {
        var ev = new StrategyEvent { Kind = StrategyEventKind.BattlePendingReal, FactionA = 0, FactionB = 2, Tick = 55 };
        Assert.Equal("F0|F2|55", FormatInline(ev));
    }

    [Theory]
    [InlineData(StrategyEventKind.FleetDestroyed, "FleetDestroyed")]
    [InlineData(StrategyEventKind.ConvoyRaided, "ConvoyRaided")]
    [InlineData(StrategyEventKind.ShipLost, "ShipLost")]
    [InlineData(StrategyEventKind.StationResupplied, "StationResupplied")]
    [InlineData(StrategyEventKind.TunnelActivated, "TunnelActivated")]
    [InlineData(StrategyEventKind.TunnelDeactivated, "TunnelDeactivated")]
    public void Format_SingleFactionKinds_UseFactionAAndTick(StrategyEventKind kind, string expectedSuffix)
    {
        var ev = new StrategyEvent { Kind = kind, FactionA = 1, FactionB = -1, Tick = 300 };
        Assert.Equal("F1|300", FormatInline(ev));
        Assert.Equal(expectedSuffix, StrategyEventText.KindSuffix(ev));
    }

    [Fact]
    public void ParseSummaryInt_HandlesMissingNegativeAndNonNumeric()
    {
        Assert.Equal(2, StrategyEventText.ParseSummaryInt("winner=2 lostA=3", "winner"));
        Assert.Equal(-1, StrategyEventText.ParseSummaryInt("lostA=-1", "lostA"));
        Assert.Equal(-1, StrategyEventText.ParseSummaryInt("loss=2", "lost"));
        Assert.Equal(-1, StrategyEventText.ParseSummaryInt(null, "winner"));
        Assert.Equal(-1, StrategyEventText.ParseSummaryInt("lossA=2", "lostA"));
    }
}
