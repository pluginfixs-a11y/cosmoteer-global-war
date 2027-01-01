using System;
using System.Collections.Generic;
using GlobalWar;
using GlobalWar.Core.Company;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// Iteration 036 (money-leak bug 01.01.2027): the Main wallet is moved only by vanilla trade and
/// the player's company bridge; the NPC Coalition A economy counters (TradeRevenue/TradeCost/
/// ShipyardSpend) must never reach PlayerState.Money.
/// </summary>
public class WalletMoneyTests
{
    private const ulong Seed = 123456789UL;
    private const float Radius = 425_000f;
    private static readonly Lazy<WorldModel> World = new Lazy<WorldModel>(() => WorldGenerator.Generate(Seed, Radius));

    [Fact]
    public void MirrorMainWallet_ClampsNegativeAndMirrorsProfile()
    {
        Assert.Equal(100000, PlayerMoneyRules.MirrorMainWallet(100000, out int profile));
        Assert.Equal(100000, profile);
        Assert.Equal(0, PlayerMoneyRules.MirrorMainWallet(-5, out profile));
        Assert.Equal(0, profile);
        Assert.Equal(7617, PlayerMoneyRules.MirrorMainWallet(7617, out profile));
        Assert.Equal(7617, profile);
    }

    [Fact]
    public void SettleCompanyToPlayer_IsTheWalletBridge()
    {
        // Company earned +1500: the wallet follows the company delta once against the baseline.
        int player = CompanyMoneyRules.SettleCompanyToPlayer(100000, 100000, 101500, out int companyAfter);
        Assert.Equal(101500, player);
        Assert.Equal(101500, companyAfter);
        // Company spent 2000: the wallet drops by the delta and never below zero.
        Assert.Equal(98000, CompanyMoneyRules.SettleCompanyToPlayer(100000, 100000, 98000, out _));
        Assert.Equal(0, CompanyMoneyRules.SettleCompanyToPlayer(500, 1000, 0, out _));
        // No company delta: wallet untouched.
        Assert.Equal(100000, CompanyMoneyRules.SettleCompanyToPlayer(100000, 100000, 100000, out _));
    }

    [Fact]
    public void NpcEconomyFlows_MoveTradeCounters_ButNeverTheCompanyWalletOrPlayerBridge()
    {
        GlobalWarSaveState save = GlobalWarStateRules.CreateNew(Seed, GlobalWarDifficulty.NormalPlus, Radius, GlobalWarPlayMode.Main);
        StrategyState state = save.Strategy!;
        foreach (StationRecord station in state.Stations)
        {
            foreach (string key in ResourceCatalog.Ids) station.Inventory[key] = 5000f;
        }
        var ctx = new StrategyTickContext { World = World.Value };
        int walletBefore = state.Company!.Money;
        Assert.True(walletBefore > 0);
        float flowBefore = FlowTotal(state);
        for (int i = 0; i < 600; i++)
        {
            StrategySim.Tick(state, ctx);
        }
        float flowAfter = FlowTotal(state);
        // The NPC coalition economy did run and moved TradeCost/TradeRevenue/ShipyardSpend...
        Assert.True(flowAfter != flowBefore, "NPC economy flows did not move in 600 ticks");
        // ...but the player's company wallet stayed untouched (it only changes on player commands /
        // player company convoys), so the Main wallet settlement against the unchanged baseline is a no-op.
        Assert.Equal(walletBefore, state.Company.Money);
        Assert.Equal(100000, CompanyMoneyRules.SettleCompanyToPlayer(100000, walletBefore, state.Company.Money, out _));
    }

    private static float FlowTotal(StrategyState state)
    {
        float total = 0f;
        foreach (int faction in new[] { FactionModel.CoalitionA, FactionModel.CoalitionB })
        {
            if (state.Economy!.TradeRevenue != null && state.Economy.TradeRevenue.TryGetValue(faction, out float rev)) total += rev;
            if (state.Economy.TradeCost != null && state.Economy.TradeCost.TryGetValue(faction, out float cost)) total += cost;
            if (state.Economy.ShipyardSpend != null && state.Economy.ShipyardSpend.TryGetValue(faction, out float spend)) total += spend;
        }
        return total;
    }
}
