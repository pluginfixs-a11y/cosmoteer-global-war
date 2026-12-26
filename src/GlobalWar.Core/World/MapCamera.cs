using System;

namespace GlobalWar.Core.World;

/// <summary>
/// Pure 2D camera for the strategic war map. Maps world meters to viewport-local UI coordinates
/// (origin at the top-left of the map viewport, Y down, matching the game world where +Y is down
/// the screen) and back. No game types are referenced.
/// </summary>
public sealed class MapCamera
{
    public const float MinZoom = 0.6f;
    public const float MaxZoom = 12f;
    public const float ZoomStepFactor = 1.15f;

    public float CenterX { get; private set; }
    public float CenterY { get; private set; }
    public float ViewportWidth { get; private set; }
    public float ViewportHeight { get; private set; }
    public float WorldRadius { get; private set; }
    public float Zoom { get; private set; } = 1f;

    /// <summary>
    /// Scale in UI pixels per world meter at Zoom == 1, chosen so the world circle fits the viewport.
    /// </summary>
    public float BaseScalePixelsPerMeter => MathF.Min(ViewportWidth, ViewportHeight) / (2f * WorldRadius);

    /// <summary>
    /// Current scale in UI pixels per world meter (BaseScale * Zoom).
    /// </summary>
    public float ScalePixelsPerMeter => BaseScalePixelsPerMeter * Zoom;

    public MapCamera(float worldRadius, float viewportWidth, float viewportHeight)
    {
        Fit(worldRadius, viewportWidth, viewportHeight);
    }

    /// <summary>
    /// Resets the camera to the whole-world view centered on the world origin (Zoom = 1).
    /// </summary>
    public void Fit(float worldRadius, float width, float height)
    {
        RequirePositiveFinite(worldRadius, nameof(worldRadius));
        RequirePositiveFinite(width, nameof(width));
        RequirePositiveFinite(height, nameof(height));
        WorldRadius = worldRadius;
        ViewportWidth = width;
        ViewportHeight = height;
        Zoom = 1f;
        CenterX = 0f;
        CenterY = 0f;
    }

    /// <summary>
    /// Updates the viewport size (window resize) keeping world center, zoom and world radius.
    /// </summary>
    public void Resize(float width, float height)
    {
        RequirePositiveFinite(width, nameof(width));
        RequirePositiveFinite(height, nameof(height));
        ViewportWidth = width;
        ViewportHeight = height;
    }

    public WorldVector2 Center => new WorldVector2(CenterX, CenterY);

    public WorldVector2 ViewportCenter => new WorldVector2(ViewportWidth * 0.5f, ViewportHeight * 0.5f);

    /// <summary>
    /// Converts world meters to viewport-local UI coordinates (Y down, same orientation as the game
    /// world: +X right, +Y down the screen).
    /// </summary>
    public WorldVector2 WorldToScreen(WorldVector2 world)
    {
        RequireFinite(world.X, nameof(world));
        RequireFinite(world.Y, nameof(world));
        float scale = ScalePixelsPerMeter;
        return new WorldVector2(
            ViewportWidth * 0.5f + (world.X - CenterX) * scale,
            ViewportHeight * 0.5f + (world.Y - CenterY) * scale);
    }

    /// <summary>
    /// Converts viewport-local UI coordinates (Y down) back to world meters.
    /// </summary>
    public WorldVector2 ScreenToWorld(WorldVector2 screen)
    {
        RequireFinite(screen.X, nameof(screen));
        RequireFinite(screen.Y, nameof(screen));
        float scale = ScalePixelsPerMeter;
        return new WorldVector2(
            CenterX + (screen.X - ViewportWidth * 0.5f) / scale,
            CenterY + (screen.Y - ViewportHeight * 0.5f) / scale);
    }

    /// <summary>
    /// Zooms by the given number of steps (positive zooms in) keeping the world point under the
    /// cursor fixed at the same viewport-local position. Zoom is clamped to MinZoom..MaxZoom.
    /// </summary>
    public void ZoomAt(WorldVector2 cursor, float steps)
    {
        RequireFinite(cursor.X, nameof(cursor));
        RequireFinite(cursor.Y, nameof(cursor));
        RequireFinite(steps, nameof(steps));
        if (steps == 0f)
        {
            return;
        }
        float targetZoom = Math.Clamp(Zoom * MathF.Pow(ZoomStepFactor, steps), MinZoom, MaxZoom);
        if (targetZoom == Zoom)
        {
            return;
        }
        WorldVector2 anchor = ScreenToWorld(cursor);
        Zoom = targetZoom;
        float scale = ScalePixelsPerMeter;
        CenterX = anchor.X - (cursor.X - ViewportWidth * 0.5f) / scale;
        CenterY = anchor.Y - (cursor.Y - ViewportHeight * 0.5f) / scale;
    }

    /// <summary>
    /// Sets an absolute zoom multiplier (clamped to MinZoom..MaxZoom) keeping the center fixed.
    /// </summary>
    public void SetZoom(float zoom)
    {
        RequireFinite(zoom, nameof(zoom));
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
    }

    /// <summary>
    /// Pans the map by a screen-space drag delta in UI pixels (positive dx drags content right,
    /// positive dy drags content down).
    /// </summary>
    public void PanByScreen(float dx, float dy)
    {
        RequireFinite(dx, nameof(dx));
        RequireFinite(dy, nameof(dy));
        float scale = ScalePixelsPerMeter;
        CenterX -= dx / scale;
        CenterY -= dy / scale;
    }

    /// <summary>
    /// Centers the camera on a world-space point.
    /// </summary>
    public void CenterOn(WorldVector2 worldPos)
    {
        RequireFinite(worldPos.X, nameof(worldPos));
        RequireFinite(worldPos.Y, nameof(worldPos));
        CenterX = worldPos.X;
        CenterY = worldPos.Y;
    }

    internal static void RequireFinite(float value, string paramName)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(paramName, "Value must be finite.");
        }
    }

    internal static void RequirePositiveFinite(float value, string paramName)
    {
        if (!(value > 0f) || float.IsNaN(value) || float.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(paramName, "Value must be a finite positive number.");
        }
    }
}
