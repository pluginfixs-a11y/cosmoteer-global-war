using System;
using GlobalWar.Core.World;
using Xunit;

namespace GlobalWar.Tests;

public class MapViewTests
{
    [Fact]
    public void Fit_CentersWorldOrigin_AndFitsViewport()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        Assert.Equal(1f, camera.Zoom);
        Assert.Equal(0f, camera.CenterX);
        Assert.Equal(0f, camera.CenterY);
        Assert.Equal(1000f, camera.ViewportWidth);
        Assert.Equal(800f, camera.ViewportHeight);
        Assert.Equal(425_000f, camera.WorldRadius);
        Assert.Equal(800f / 850_000f, camera.BaseScalePixelsPerMeter, 8);
        WorldVector2 origin = camera.WorldToScreen(new WorldVector2(0f, 0f));
        Assert.Equal(500f, origin.X, 4);
        Assert.Equal(400f, origin.Y, 4);
    }

    [Fact]
    public void WorldToScreen_MatchesGameYAxisDown()
    {
        var camera = new MapCamera(100_000f, 1000f, 1000f);
        WorldVector2 down = camera.WorldToScreen(new WorldVector2(0f, 10_000f));
        Assert.True(down.Y > 500f, "positive world Y must map to larger screen Y (game world +Y is down)");
        WorldVector2 right = camera.WorldToScreen(new WorldVector2(10_000f, 0f));
        Assert.True(right.X > 500f);
        WorldVector2 back = camera.ScreenToWorld(down);
        Assert.Equal(0f, back.X, 3);
        Assert.Equal(10_000f, back.Y, 3);
    }

    [Fact]
    public void ScreenToWorld_RoundTrips()
    {
        var camera = new MapCamera(425_000f, 900f, 700f);
        camera.CenterOn(new WorldVector2(12_345f, -54_321f));
        camera.PanByScreen(37f, -21f);
        camera.SetZoom(3.4f);
        var world = new WorldVector2(75_000f, 90_000f);
        WorldVector2 screen = camera.WorldToScreen(world);
        WorldVector2 back = camera.ScreenToWorld(screen);
        Assert.Equal(world.X, back.X, 1);
        Assert.Equal(world.Y, back.Y, 1);
    }

    [Fact]
    public void ZoomAt_KeepsWorldPointUnderCursorFixed()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        var cursor = new WorldVector2(730f, 210f);
        WorldVector2 worldBefore = camera.ScreenToWorld(cursor);
        for (int i = 0; i < 6; i++)
        {
            camera.ZoomAt(cursor, 1f);
            WorldVector2 worldNow = camera.ScreenToWorld(cursor);
            Assert.Equal(worldBefore.X, worldNow.X, 1);
            Assert.Equal(worldBefore.Y, worldNow.Y, 1);
        }
        Assert.True(camera.Zoom > 1f);
        for (int i = 0; i < 12; i++)
        {
            camera.ZoomAt(cursor, -1f);
            WorldVector2 worldNow = camera.ScreenToWorld(cursor);
            Assert.Equal(worldBefore.X, worldNow.X, 1);
            Assert.Equal(worldBefore.Y, worldNow.Y, 1);
        }
        Assert.True(camera.Zoom < 1f);
    }

    [Fact]
    public void Zoom_ClampsToRange()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        camera.ZoomAt(new WorldVector2(0f, 0f), 1000f);
        Assert.Equal(MapCamera.MaxZoom, camera.Zoom);
        camera.ZoomAt(new WorldVector2(0f, 0f), -1000f);
        Assert.Equal(MapCamera.MinZoom, camera.Zoom);
        camera.SetZoom(999f);
        Assert.Equal(MapCamera.MaxZoom, camera.Zoom);
        camera.SetZoom(-5f);
        Assert.Equal(MapCamera.MinZoom, camera.Zoom);
        camera.SetZoom(0f);
        Assert.Equal(MapCamera.MinZoom, camera.Zoom);
    }

    [Fact]
    public void Zoom_ZeroSteps_DoesNothing()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        camera.CenterOn(new WorldVector2(1000f, 2000f));
        camera.ZoomAt(new WorldVector2(300f, 400f), 0f);
        Assert.Equal(1f, camera.Zoom);
        Assert.Equal(1000f, camera.CenterX);
        Assert.Equal(2000f, camera.CenterY);
    }

    [Fact]
    public void PanByScreen_MovesContentByDelta()
    {
        var camera = new MapCamera(100_000f, 1000f, 1000f);
        var world = new WorldVector2(5_000f, 5_000f);
        WorldVector2 before = camera.WorldToScreen(world);
        camera.PanByScreen(25f, -40f);
        WorldVector2 after = camera.WorldToScreen(world);
        Assert.Equal(before.X + 25f, after.X, 3);
        Assert.Equal(before.Y - 40f, after.Y, 3);
    }

    [Fact]
    public void CenterOn_AndSetZoom_PlaceWorldAtViewportCenter()
    {
        var camera = new MapCamera(600_000f, 1200f, 800f);
        var target = new WorldVector2(-100_000f, 250_000f);
        camera.CenterOn(target);
        camera.SetZoom(2f);
        WorldVector2 screen = camera.WorldToScreen(target);
        Assert.Equal(600f, screen.X, 3);
        Assert.Equal(400f, screen.Y, 3);
        Assert.Equal(2f, camera.Zoom);
    }

    [Fact]
    public void Resize_KeepsCenterZoomAndRadius()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        camera.CenterOn(new WorldVector2(50_000f, -25_000f));
        camera.SetZoom(2.5f);
        float oldBase = camera.BaseScalePixelsPerMeter;
        camera.Resize(1400f, 600f);
        Assert.Equal(1400f, camera.ViewportWidth);
        Assert.Equal(600f, camera.ViewportHeight);
        Assert.Equal(2.5f, camera.Zoom);
        Assert.Equal(50_000f, camera.CenterX);
        Assert.Equal(-25_000f, camera.CenterY);
        Assert.Equal(600f / 850_000f, camera.BaseScalePixelsPerMeter, 8);
        Assert.NotEqual(oldBase, camera.BaseScalePixelsPerMeter);
        WorldVector2 center = camera.WorldToScreen(camera.Center);
        Assert.Equal(700f, center.X, 2);
        Assert.Equal(300f, center.Y, 2);
    }

    [Theory]
    [InlineData(0f, 800f, 425_000f)]
    [InlineData(-1f, 800f, 425_000f)]
    [InlineData(1000f, 0f, 425_000f)]
    [InlineData(1000f, -5f, 425_000f)]
    [InlineData(1000f, 800f, 0f)]
    [InlineData(1000f, 800f, -425_000f)]
    [InlineData(float.NaN, 800f, 425_000f)]
    [InlineData(1000f, float.NaN, 425_000f)]
    [InlineData(1000f, 800f, float.NaN)]
    [InlineData(float.PositiveInfinity, 800f, 425_000f)]
    [InlineData(1000f, float.NegativeInfinity, 425_000f)]
    [InlineData(1000f, 800f, float.PositiveInfinity)]
    public void Fit_RejectsDegenerateInputs(float width, float height, float radius)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MapCamera(radius, width, height));
    }

    [Fact]
    public void Operations_RejectNonFiniteAndDegenerateInputs()
    {
        var camera = new MapCamera(425_000f, 1000f, 800f);
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Resize(0f, 100f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Resize(float.NaN, 100f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.WorldToScreen(new WorldVector2(float.NaN, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.WorldToScreen(new WorldVector2(0f, float.PositiveInfinity)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ScreenToWorld(new WorldVector2(float.NaN, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ScreenToWorld(new WorldVector2(1f, float.NegativeInfinity)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ZoomAt(new WorldVector2(float.NaN, 0f), 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ZoomAt(new WorldVector2(0f, 0f), float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.ZoomAt(new WorldVector2(0f, 0f), float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.SetZoom(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.PanByScreen(float.NaN, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.PanByScreen(0f, float.NegativeInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.CenterOn(new WorldVector2(float.NaN, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.CenterOn(new WorldVector2(0f, float.PositiveInfinity)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Fit(-1f, 100f, 100f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Fit(100f, 0f, 100f));
    }
}
