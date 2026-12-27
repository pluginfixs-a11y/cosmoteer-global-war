using System;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Radar;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class FactionTests
{
    [Fact]
    public void FactionModel_KnownFactions_MappingTeamsAndHostility()
    {
        Assert.Equal(6, FactionModel.All.Count);
        Assert.Equal(FactionModel.CoalitionA, StrategyFactions.CoalitionA);
        Assert.Equal(FactionModel.CoalitionB, StrategyFactions.CoalitionB);
        Assert.Equal(FactionModel.Pirates, StrategyFactions.Pirates);
        Assert.Equal(FactionModel.Traders, StrategyFactions.Traders);
        Assert.Equal(FactionModel.MiningCompanies, StrategyFactions.MiningCompanies);
        Assert.Equal(FactionModel.Mercenaries, StrategyFactions.Mercenaries);

        Assert.Equal(300, FactionModel.PlayerIndexFor(FactionModel.CoalitionA, civilian: false));
        Assert.Equal(301, FactionModel.PlayerIndexFor(FactionModel.CoalitionA, civilian: true));
        Assert.Equal(200, FactionModel.PlayerIndexFor(FactionModel.CoalitionB, civilian: false));
        Assert.Equal(201, FactionModel.PlayerIndexFor(FactionModel.CoalitionB, civilian: true));
        Assert.Equal(-2, FactionModel.PlayerIndexFor(FactionModel.Pirates, civilian: false));
        Assert.Equal(-2, FactionModel.PlayerIndexFor(FactionModel.Pirates, civilian: true));
        Assert.Equal(101, FactionModel.PlayerIndexFor(FactionModel.Traders, civilian: false));
        Assert.Equal(101, FactionModel.PlayerIndexFor(FactionModel.Traders, civilian: true));
        Assert.Equal(500, FactionModel.PlayerIndexFor(FactionModel.MiningCompanies, civilian: false));
        Assert.Equal(501, FactionModel.PlayerIndexFor(FactionModel.MiningCompanies, civilian: true));
        Assert.Equal(400, FactionModel.PlayerIndexFor(FactionModel.Mercenaries, civilian: false));
        Assert.Equal(401, FactionModel.PlayerIndexFor(FactionModel.Mercenaries, civilian: true));
        Assert.Equal(-1, FactionModel.PlayerIndexFor(FactionModel.Neutral, civilian: false));

        Assert.Equal("imperium", FactionModel.BlueprintFactionFor(FactionModel.CoalitionA));
        Assert.Equal("cabal", FactionModel.BlueprintFactionFor(FactionModel.CoalitionB));
        Assert.Equal("fringe", FactionModel.BlueprintFactionFor(FactionModel.Pirates));
        Assert.Equal("monolith", FactionModel.BlueprintFactionFor(FactionModel.Traders));
        Assert.Equal("monolith", FactionModel.BlueprintFactionFor(FactionModel.MiningCompanies));
        Assert.Equal("fringe", FactionModel.BlueprintFactionFor(FactionModel.Mercenaries));

        Assert.Equal(0, FactionModel.TeamForPlayerIndex(0));
        Assert.Equal(0, FactionModel.TeamForPlayerIndex(300));
        Assert.Equal(0, FactionModel.TeamForPlayerIndex(301));
        Assert.Equal(1, FactionModel.TeamForPlayerIndex(200));
        Assert.Equal(1, FactionModel.TeamForPlayerIndex(201));
        Assert.Equal(2, FactionModel.TeamForPlayerIndex(-2));
        Assert.Equal(3, FactionModel.TeamForPlayerIndex(100));
        Assert.Equal(3, FactionModel.TeamForPlayerIndex(101));
        Assert.Equal(4, FactionModel.TeamForPlayerIndex(500));
        Assert.Equal(4, FactionModel.TeamForPlayerIndex(501));
        Assert.Equal(5, FactionModel.TeamForPlayerIndex(400));
        Assert.Equal(5, FactionModel.TeamForPlayerIndex(401));

        // Legacy pairs stay exactly as the stage 5 test expects.
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(0, 300));
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(300, 301));
        Assert.True(StrategyFactions.AreAlliesByPlayerIndex(200, 201));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(0, 200));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(300, 200));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(-2, 0));
        Assert.True(StrategyFactions.AreEnemiesByPlayerIndex(-2, 101));
        Assert.False(StrategyFactions.AreEnemiesByPlayerIndex(101, 0));
        Assert.False(StrategyFactions.AreEnemiesByPlayerIndex(301, 0));
        Assert.True(StrategyFactions.Hostile(0, 1));
        Assert.True(StrategyFactions.Hostile(2, 3));
        Assert.False(StrategyFactions.Hostile(0, 3));
        Assert.False(StrategyFactions.Hostile(0, 0));

        // New factions: mining companies (io 500/501) and mercenaries (fringe 400/401) are neutral.
        Assert.False(FactionModel.AreEnemiesByPlayerIndex(300, 501));
        Assert.False(FactionModel.AreEnemiesByPlayerIndex(300, 400));
        Assert.False(FactionModel.AreEnemiesByPlayerIndex(500, 400));
        Assert.False(FactionModel.AreEnemiesByPlayerIndex(501, 401));
        Assert.True(FactionModel.AreEnemiesByPlayerIndex(-2, 501));
        Assert.True(FactionModel.AreEnemiesByPlayerIndex(-2, 400));
        Assert.True(FactionModel.AreAlliesByPlayerIndex(500, 501));
        Assert.True(FactionModel.AreAlliesByPlayerIndex(400, 401));
        Assert.False(FactionModel.AreAlliesByPlayerIndex(500, 400));
        Assert.False(FactionModel.AreAlliesByPlayerIndex(-2, -2));
        Assert.False(FactionModel.BaseHostile(0, 4));
        Assert.False(FactionModel.BaseHostile(4, 5));
        Assert.True(FactionModel.BaseHostile(2, 4));
        Assert.True(FactionModel.BaseHostile(2, 5));
        Assert.False(FactionModel.BaseHostile(2, 2));
    }

    [Fact]
    public void Reputation_TiersClampAndInitialState()
    {
        Assert.Equal(ReputationTier.Untrusted, FactionModel.TierFor(0f));
        Assert.Equal(ReputationTier.Hostile, FactionModel.TierFor(-50f));
        Assert.Equal(ReputationTier.Hostile, FactionModel.TierFor(-100f));
        Assert.Equal(ReputationTier.Untrusted, FactionModel.TierFor(-49.9f));
        Assert.Equal(ReputationTier.Untrusted, FactionModel.TierFor(24.9f));
        Assert.Equal(ReputationTier.Friendly, FactionModel.TierFor(25f));
        Assert.Equal(ReputationTier.Friendly, FactionModel.TierFor(74.9f));
        Assert.Equal(ReputationTier.Allied, FactionModel.TierFor(75f));
        Assert.Equal(ReputationTier.Allied, FactionModel.TierFor(100f));

        FactionState state = FactionState.CreateInitial();
        Assert.Equal(6, state.Reputation.Count);
        foreach (FactionDefinition def in FactionModel.All)
        {
            Assert.Equal(0f, state.Reputation[def.Id]);
            Assert.Equal(0f, FactionModel.GetReputation(state, def.Id));
        }
        Assert.Equal(100f, FactionModel.AddReputation(state, 0, 150f));
        Assert.Equal(-100f, FactionModel.AddReputation(state, 1, -150f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FactionModel.AddReputation(state, 99, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FactionModel.AddReputation(state, 0, float.NaN));

        var world = WorldGenerator.Generate(123456789UL, 425_000f);
        StrategyState strategy = StrategyInitializer.Create(123456789UL, 425_000f, world);
        Assert.NotNull(strategy.Factions);
        Assert.Equal(6, strategy.Factions.Reputation.Count);
        foreach (FactionDefinition def in FactionModel.All)
        {
            Assert.Equal(0f, strategy.Factions.Reputation[def.Id]);
        }
    }

    [Fact]
    public void Reputation_PlayerActions()
    {
        FactionState state = FactionState.CreateInitial();
        FactionModel.ApplyPlayerAction(state, PlayerActionKind.BattleAid, FactionModel.CoalitionA);
        Assert.Equal(5f, FactionModel.GetReputation(state, 0));
        Assert.Equal(-5f, FactionModel.GetReputation(state, 1));
        Assert.Equal(-5f, FactionModel.GetReputation(state, 2));
        Assert.Equal(0f, FactionModel.GetReputation(state, 3));
        Assert.Equal(0f, FactionModel.GetReputation(state, 4));
        Assert.Equal(0f, FactionModel.GetReputation(state, 5));

        FactionModel.ApplyPlayerAction(state, PlayerActionKind.DestroyedEnemyStation, FactionModel.CoalitionB);
        Assert.Equal(-10f, FactionModel.GetReputation(state, 0));
        Assert.Equal(5f, FactionModel.GetReputation(state, 1));
        Assert.Equal(-20f, FactionModel.GetReputation(state, 2));

        FactionModel.ApplyPlayerAction(state, PlayerActionKind.CapturedEnemyStation, FactionModel.CoalitionA);
        Assert.Equal(5f, FactionModel.GetReputation(state, 0));
        Assert.Equal(-15f, FactionModel.GetReputation(state, 1));
        Assert.Equal(-40f, FactionModel.GetReputation(state, 2));

        FactionModel.ApplyPlayerAction(state, PlayerActionKind.AttackedFaction, FactionModel.Traders);
        Assert.Equal(-25f, FactionModel.GetReputation(state, 3));
        Assert.Equal(-35f, FactionModel.GetReputation(state, 2)); // pirates are enemies of traders
        Assert.Equal(5f, FactionModel.GetReputation(state, 0)); // unchanged: not an enemy of traders

        Assert.Throws<ArgumentOutOfRangeException>(() => FactionModel.ApplyPlayerAction(state, PlayerActionKind.BattleAid, 99));
    }

    [Fact]
    public void PlayerIndexMapping_NewFactions_DoNotBreakRadarIdentity()
    {
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(0, 1));
        Assert.Equal(RadarIdentity.Neutral, RadarGeometry.IdentityFor(0, 3));
        Assert.Equal(RadarIdentity.Neutral, RadarGeometry.IdentityFor(0, 4));
        Assert.Equal(RadarIdentity.Neutral, RadarGeometry.IdentityFor(0, 5));
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(2, 3));
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(2, 4));
        Assert.Equal(RadarIdentity.Enemy, RadarGeometry.IdentityFor(2, 5));
        Assert.False(RadarGeometry.IsHostile(4, 5));
        Assert.False(RadarGeometry.IsHostile(0, 4));
    }
}
