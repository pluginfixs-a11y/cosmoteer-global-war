using System;
using System.Collections.Generic;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapLabelLayoutTests
{
    private static MapLabelCandidate R(float x, float y, float w, float h, int priority) => new MapLabelCandidate(x, y, w, h, priority);

    [Fact]
    public void Choose_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(MapLabelLayout.Choose(Array.Empty<MapLabelCandidate>()));
        Assert.Throws<ArgumentNullException>(() => MapLabelLayout.Choose(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapLabelLayout.Choose(Array.Empty<MapLabelCandidate>(), -1f));
    }

    [Fact]
    public void Choose_RejectsOverlapWithHigherPriority_PreferringEarlierOnTie()
    {
        var candidates = new List<MapLabelCandidate>
        {
            R(10f, 10f, 50f, 16f, 1),   // low priority field label
            R(20f, 12f, 50f, 16f, 5),   // body label overlapping the field label
            R(100f, 100f, 50f, 16f, 1), // far away field label
        };
        bool[] keep = MapLabelLayout.Choose(candidates, 2f);
        Assert.False(keep[0]);
        Assert.True(keep[1]);
        Assert.True(keep[2]);

        // Equal priority: earlier candidate wins.
        var tie = new List<MapLabelCandidate>
        {
            R(0f, 0f, 40f, 12f, 3),
            R(5f, 0f, 40f, 12f, 3),
        };
        bool[] tieKeep = MapLabelLayout.Choose(tie, 2f);
        Assert.True(tieKeep[0]);
        Assert.False(tieKeep[1]);
    }

    [Fact]
    public void Choose_RespectsGapAndTouchingEdges()
    {
        // Rect A is [0..40] x [0..12]; B starts at x=42 -> with gap 2 they touch exactly (42 >= 40+2), no overlap.
        var touching = new List<MapLabelCandidate>
        {
            R(0f, 0f, 40f, 12f, 5),
            R(42f, 0f, 40f, 12f, 4),
        };
        bool[] keepTouch = MapLabelLayout.Choose(touching, 2f);
        Assert.True(keepTouch[0]);
        Assert.True(keepTouch[1]);

        var tooClose = new List<MapLabelCandidate>
        {
            R(0f, 0f, 40f, 12f, 5),
            R(41f, 0f, 40f, 12f, 4),
        };
        bool[] keepClose = MapLabelLayout.Choose(tooClose, 2f);
        Assert.True(keepClose[0]);
        Assert.False(keepClose[1]);

        bool[] zeroGap = MapLabelLayout.Choose(touching, 0f);
        Assert.True(zeroGap[0]);
        Assert.True(zeroGap[1]);
    }

    [Fact]
    public void Choose_ReservedLabelsWinOverEverything_AndNonFiniteIsSkipped()
    {
        var candidates = new List<MapLabelCandidate>
        {
            R(100f, 100f, 60f, 16f, 0),   // field
            R(100f, 100f, 60f, 16f, 100), // selected object (reserved first)
            R(float.NaN, 0f, 10f, 10f, 200),
            R(0f, 0f, 30f, 12f, 10),
        };
        bool[] keep = MapLabelLayout.Choose(candidates, 2f);
        Assert.False(keep[0]);
        Assert.True(keep[1]);
        Assert.False(keep[2]);
        Assert.True(keep[3]);
    }

    [Fact]
    public void Choose_NoOverlap_KeepsAll()
    {
        var candidates = new List<MapLabelCandidate>
        {
            R(0f, 0f, 20f, 10f, 1),
            R(0f, 20f, 20f, 10f, 2),
            R(30f, 0f, 20f, 10f, 3),
        };
        bool[] keep = MapLabelLayout.Choose(candidates, 2f);
        Assert.All(keep, Assert.True);
    }
}
