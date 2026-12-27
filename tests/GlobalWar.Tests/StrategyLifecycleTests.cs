using GlobalWar.Core.Strategy;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>Core coverage for the pure StrategyRuntime lifecycle decisions (007d).</summary>
public class StrategyLifecycleTests
{
    [Theory]
    [InlineData(0, 0, MaterializeAction.Empty)]
    [InlineData(0, -1, MaterializeAction.Empty)]
    [InlineData(0, 5, MaterializeAction.Fresh)]
    [InlineData(5, 5, MaterializeAction.Complete)]
    [InlineData(6, 5, MaterializeAction.Complete)]
    [InlineData(1, 5, MaterializeAction.Partial)]
    [InlineData(4, 5, MaterializeAction.Partial)]
    public void ClassifyMaterialize_CoversAllStates(int live, int total, MaterializeAction expected)
    {
        Assert.Equal(expected, StrategyLifecycleRules.ClassifyMaterialize(live, total));
    }

    [Theory]
    [InlineData("blueprint missing: falconet", true)]
    [InlineData("LoadFullShip returned null", true)]
    [InlineData("decode returned null", true)]
    [InlineData("decode failed: InvalidDataException: bad gzip", true)]
    [InlineData("empty record", true)]
    [InlineData("record missing", false)]
    [InlineData("partial registry", false)]
    [InlineData("transient io", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPermanentMaterializeFailure_MatchesContract(string? reason, bool expected)
    {
        Assert.Equal(expected, StrategyLifecycleRules.IsPermanentMaterializeFailure(reason));
    }

    [Fact]
    public void ShouldRecordFailure_SkipsMissingRecordOnly()
    {
        Assert.False(StrategyLifecycleRules.ShouldRecordFailure("record missing"));
        Assert.True(StrategyLifecycleRules.ShouldRecordFailure("empty record"));
        Assert.True(StrategyLifecycleRules.ShouldRecordFailure("decode returned null"));
        Assert.True(StrategyLifecycleRules.ShouldRecordFailure("partial registry"));
    }

    [Fact]
    public void ClassifyAdopt_JunkIsStripTagAndKeep()
    {
        Assert.Equal(AdoptDecision.StripTagAndKeep,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: true, hasOurTag: true, recordFound: true, mappedSameShip: false, mappedAlive: false, shipAlive: true));
        Assert.Equal(AdoptDecision.StripTagAndKeep,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: true, hasOurTag: true, recordFound: false, mappedSameShip: false, mappedAlive: true, shipAlive: false));
    }

    [Fact]
    public void ClassifyAdopt_NoTagIsSkipped()
    {
        Assert.Equal(AdoptDecision.Skip,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: false, recordFound: true, mappedSameShip: false, mappedAlive: false, shipAlive: true));
    }

    [Fact]
    public void ClassifyAdopt_MappedSameShipIsNotStaleDuplicate()
    {
        Assert.Equal(AdoptDecision.Skip,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: true, recordFound: true, mappedSameShip: true, mappedAlive: true, shipAlive: true));
    }

    [Fact]
    public void ClassifyAdopt_DuplicateOfLiveShipIsCleanedUp()
    {
        Assert.Equal(AdoptDecision.CleanupStale,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: true, recordFound: true, mappedSameShip: false, mappedAlive: true, shipAlive: true));
    }

    [Fact]
    public void ClassifyAdopt_MissingRecordIsStale()
    {
        Assert.Equal(AdoptDecision.CleanupStale,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: true, recordFound: false, mappedSameShip: false, mappedAlive: false, shipAlive: true));
    }

    [Fact]
    public void ClassifyAdopt_DeadMappingIsReplacedAndFreshRecordAdopted()
    {
        Assert.Equal(AdoptDecision.Adopt,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: true, recordFound: true, mappedSameShip: false, mappedAlive: false, shipAlive: true));
    }

    [Fact]
    public void ClassifyAdopt_DeadShipIsSkipped()
    {
        Assert.Equal(AdoptDecision.Skip,
            StrategyLifecycleRules.ClassifyAdopt(isJunk: false, hasOurTag: true, recordFound: true, mappedSameShip: false, mappedAlive: false, shipAlive: false));
    }
}
