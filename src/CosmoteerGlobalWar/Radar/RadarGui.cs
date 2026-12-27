using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Simulation;
using GlobalWar.Core.Radar;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.Gui;
using Halfling.Gui.Components;
using Halfling.Gui.Components.Graphics;
using Halfling.Graphics;
using Halfling.Graphics.Text;

namespace GlobalWar;

/// <summary>Radar panel (next to vanilla minimap), zoom-out tactical overlay, RWR arcs and contact card.</summary>
internal static class RadarGui
{
    private sealed class Installed
    {
        public RadarRuntime Runtime = null!;
        public LayoutBox? Overlay;
        public LayoutBox? Panel;
    }

    private static readonly Dictionary<GameGui, Installed> InstalledByGui = new Dictionary<GameGui, Installed>();
    private static readonly Dictionary<string, List<Rect>> SilhouetteCache = new Dictionary<string, List<Rect>>(StringComparer.Ordinal);

    private static readonly Color PanelFill = new Color(0.03f, 0.06f, 0.10f, 0.82f);
    private static readonly Color PanelBorder = new Color(0.28f, 0.50f, 0.68f, 0.65f);
    private static readonly Color WhiteColor = new Color(0.92f, 0.95f, 0.98f, 1f);
    private static readonly Color EnemyColor = new Color(0.95f, 0.25f, 0.22f, 1f);
    private static readonly Color NeutralColor = new Color(0.95f, 0.80f, 0.25f, 1f);
    private static readonly Color AllyColor = new Color(0.35f, 0.80f, 0.45f, 1f);
    private static readonly Color SilhouetteColor = new Color(0.25f, 0.95f, 0.45f, 0.95f);
    private static readonly Color LabelBackdrop = new Color(0f, 0f, 0f, 0.55f);

    private const float OverlayLineWidth = 1.2f;
    private const int OverlayFontSize = 12;
    private const int PanelFontSize = 10;

    public static void Install(GameRoot game, RadarRuntime runtime)
    {
        if (game == null || game.Gui == null || game.Gui.RootWidget == null)
        {
            ModEntry.Log("RADAR gui install skipped (no GameGui)");
            return;
        }
        if (InstalledByGui.ContainsKey(game.Gui))
        {
            return;
        }
        try
        {
            // A new GameGui means a new game/load: drop stale widget caches of the old GUI/runtime.
            InstalledByGui.Clear();
            SilhouetteCache.Clear();
            var overlay = new LayoutBox
            {
                NineSlice = { Flags = NineSliceFlags.None },
                AnchorRect = AnchorPresets.Fill,
                Left = 0f,
                Top = 0f,
                Right = 0f,
                Bottom = 0f,
                SelfInputActive = false,
                InputBlockMode = InputBlockMode.Never
            };
            overlay.Components.Add(new WidgetDelegatedRenderer((gfx, pixelRect, uiScreenRect, scale) => DrawOverlay(gfx, pixelRect, uiScreenRect, scale, game, runtime), overlay));
            game.Gui.RootWidget.AddChild(overlay);

            var panel = new LayoutBox
            {
                NineSlice = { Flags = NineSliceFlags.None },
                AnchorRect = AnchorPresets.BottomRight,
                Left = -184f,
                Top = -366f,
                Right = -10f,
                Bottom = -192f,
                SelfInputActive = false,
                InputBlockMode = InputBlockMode.Never
            };
            panel.Components.Add(new WidgetDelegatedRenderer((gfx, pixelRect, uiScreenRect, scale) => DrawPanel(gfx, pixelRect, uiScreenRect, scale, game, runtime), panel));
            game.Gui.RootWidget.AddChild(panel);

            InstalledByGui[game.Gui] = new Installed { Runtime = runtime, Overlay = overlay, Panel = panel };
            ModEntry.Log("RADAR gui installed panel=(-184,-366,174,174) overlay=fill");
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR gui install error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static void TickInput(GameRoot game, RadarRuntime runtime)
    {
        if (game == null || game.Gui == null || game.Sim == null || runtime == null || !runtime.Enabled || runtime.BestShip == null)
        {
            return;
        }
        try
        {
            if (!Inputs.General.UIClick.WasPressed || game.Gui.Reacted)
            {
                return;
            }
            Vector2 mouse = game.Gui.UIMouseLocation;
            if (InstalledByGui.TryGetValue(game.Gui, out Installed? inst) && inst.Panel != null && inst.Panel.ScreenRect.Contains(mouse))
            {
                return;
            }
            if (game.Gui.Minimap != null && game.Gui.Minimap.ScreenRect.Contains(mouse))
            {
                return;
            }
            List<RadarContact> contacts = VisibleContacts(runtime.Observer);
            string? hit = null;
            float bestDistSq = 20f * 20f;
            for (int i = 0; i < contacts.Count; i++)
            {
                RadarContact c = contacts[i];
                if (!TryContactOverlayPos(game, runtime, c, out Vector2 pos, out _))
                {
                    continue;
                }
                float dx = pos.X - mouse.X;
                float dy = pos.Y - mouse.Y;
                float d = dx * dx + dy * dy;
                if (d <= bestDistSq)
                {
                    bestDistSq = d;
                    hit = c.TargetKey;
                }
            }
            runtime.SelectedContactKey = hit;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR input error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string T(string key)
    {
        try
        {
            return Strings.GetText(key);
        }
        catch
        {
            return key;
        }
    }

    private static List<RadarContact> VisibleContacts(RadarObserver observer)
    {
        var list = new List<RadarContact>();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            if (!RadarView.IsVisibleOnPanel(c)) continue;
            list.Add(c);
        }
        return list;
    }

    private static Color ColorForIdentity(RadarIdentity identity, float alpha)
    {
        Color c = identity switch
        {
            RadarIdentity.Enemy => EnemyColor,
            RadarIdentity.Neutral => NeutralColor,
            RadarIdentity.Ally => AllyColor,
            _ => WhiteColor
        };
        return new Color(c.R, c.G, c.B, c.A * alpha);
    }

    private static Color ColorForRwr(RwrState state, float alpha)
    {
        Color c = state switch
        {
            RwrState.Detected => NeutralColor,
            RwrState.Locking => EnemyColor,
            RwrState.Locked => EnemyColor,
            _ => WhiteColor
        };
        return new Color(c.R, c.G, c.B, alpha);
    }

    // ---------------------------------------------------------------- panel

    private static void DrawPanel(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale, GameRoot game, RadarRuntime runtime)
    {
        if (!runtime.Enabled || runtime.Observer == null || !runtime.Observer.HasBestShip || game.Sim == null)
        {
            return;
        }
        try
        {
            RadarObserver observer = runtime.Observer;
            RadarTuning tuning = runtime.Tuning;
            double time = game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
            float width = uiScreenRect.Width;
            float height = uiScreenRect.Height;
            if (width < 20f || height < 20f) return;

            using (gfx.PushClipperIntersect(pixelRect))
            {
                gfx.SetToMaterial(null);
                DrawPanelBackdrop(gfx, uiScreenRect, PanelFill, PanelBorder);
                float cx = uiScreenRect.X + width * 0.5f;
                float cy = uiScreenRect.Y + height * 0.5f + 4f;
                float radius = MathF.Min(width, height) * 0.40f;

                // Grey 360 circle.
                DrawCircleOutlineImmediate(gfx, new Vector2(cx, cy), radius, 1.2f, new Color(0.72f, 0.76f, 0.80f, 0.85f), 48);

                // Contacts (revealed after beam pass; colors white/red/yellow; only distance label).
                // Panel is ship-relative: the silhouette is always nose-up, so world bearings are offset
                // by own heading and by -90 deg (world angle -90 is up in the Y-down screen frame).
                float displayRange = MathF.Max(1000f, observer.BestRangeMeters);
                float ownHeadingDeg = RadarGeometry.NormalizeDegrees(observer.BestHeadingRadians * (180f / MathF.PI)) + 90f;
                string kmUnit = T("GlobalWar/Radar/UnitKm");
                var contacts = VisibleContacts(observer);
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    if (!c.Revealed) continue;
                    float alpha = RadarView.ContactAlpha(c, tuning);
                    Color color = ColorForIdentity(c.Identity, alpha);
                    if (c.State == ContactState.BearingOnly)
                    {
                        float bearing = RadarGeometry.NormalizeDegrees(c.BearingDegrees - ownHeadingDeg + RadarView.ContactJitterDegrees(c, tuning, time));
                        float rad = bearing * (MathF.PI / 180f);
                        Vector2 edge = new Vector2(cx + MathF.Cos(rad) * radius, cy + MathF.Sin(rad) * radius);
                        Vector2 inner = new Vector2(cx + MathF.Cos(rad) * (radius - 9f), cy + MathF.Sin(rad) * (radius - 9f));
                        DrawLineImmediate(gfx, inner, edge, 2.0f, color);
                    }
                    else
                    {
                        (float px, float py) = RadarView.PanelPosition(c, displayRange, cx, cy, radius - 4f, tuning, time, ownHeadingDeg);
                        DrawDiscImmediate(gfx, new Vector2(px, py), 3.2f, color);
                        string dist = RadarView.FormatDistance(c.RangeMeters, kmUnit);
                        Font.Default.DrawText(gfx, dist, new Vector2(px + 5f, py - 6f), color, LabelBackdrop, PanelFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                    }
                }

                // Best radar ship silhouette (real contour as union of part rects, nose up).
                DrawSilhouette(gfx, runtime, new Vector2(cx, cy), 44f, time);

                // Sweep bar (clockwise, 1.5 s per 90 deg = 6 s per revolution, constant), in the same
                // ship-relative frame as the contacts and driven by simulation time (pauses with the game).
                float sweep = RadarSystem.SweepDegreesAt(time, tuning) - ownHeadingDeg;
                float sweepRad = sweep * (MathF.PI / 180f);
                Vector2 center = new Vector2(cx, cy);
                Vector2 sweepEnd = new Vector2(cx + MathF.Cos(sweepRad) * radius, cy + MathF.Sin(sweepRad) * radius);
                DrawLineImmediate(gfx, center, sweepEnd, 1.6f, new Color(0.90f, 0.93f, 0.96f, 0.85f));

                // Mode / passive indicator (small, vanilla style).
                string modeText = T(runtime.BestMode switch
                {
                    RadarMode.Hemisphere => "GlobalWar/Radar/ModeHemisphere",
                    RadarMode.Sphere => "GlobalWar/Radar/ModeSphere",
                    _ => "GlobalWar/Radar/ModeCone"
                });
                if (!observer.BestActive)
                {
                    modeText = T("GlobalWar/Radar/Passive");
                }
                else if (!runtime.BestHasRadar)
                {
                    // N=0 is the cabin: fixed 360-degree 5 km radar, no RWR emission.
                    modeText = T("GlobalWar/Radar/ModeSphere");
                }
                Font.Default.DrawText(gfx, modeText, new Vector2(uiScreenRect.X + 7f, uiScreenRect.Y + 5f), new Color(0.78f, 0.84f, 0.90f, 0.85f), LabelBackdrop, PanelFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR panel error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void DrawPanelBackdrop(GraphicsManager gfx, Rect uiScreenRect, Color fill, Color border)
    {
        Quad bg = new Quad(Rect.FromEdges(uiScreenRect.Left, uiScreenRect.Top, uiScreenRect.Right, uiScreenRect.Bottom), fill);
        gfx.Draw(in bg);
        DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Top), new Vector2(uiScreenRect.Right, uiScreenRect.Top), 1f, border);
        DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Bottom), new Vector2(uiScreenRect.Right, uiScreenRect.Bottom), 1f, border);
        DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Top), new Vector2(uiScreenRect.Left, uiScreenRect.Bottom), 1f, border);
        DrawLineImmediate(gfx, new Vector2(uiScreenRect.Right, uiScreenRect.Top), new Vector2(uiScreenRect.Right, uiScreenRect.Bottom), 1f, border);
    }

    private static void DrawSilhouette(GraphicsManager gfx, RadarRuntime runtime, Vector2 center, float maxSize, double time)
    {
        Ship? ship = runtime.BestShip;
        if (ship == null || ship.Parts == null || ship.Parts.Count == 0)
        {
            return;
        }
        string key = runtime.BestShipKey;
        if (!SilhouetteCache.TryGetValue(key, out List<Rect>? rects) || rects == null)
        {
            rects = BuildSilhouetteRects(ship);
            if (SilhouetteCache.Count > 32) SilhouetteCache.Clear();
            SilhouetteCache[key] = rects;
        }
        if (rects.Count == 0) return;
        // Ship-local cells use the same Y-down frame as the UI; the nose points at FlightDirection.
        // Rotate the blueprint so the nose points up on the panel.
        float flight;
        try
        {
            flight = (float)ship.FlightDirection;
        }
        catch
        {
            flight = -(MathF.PI / 2f);
        }
        float delta = -(MathF.PI / 2f) - flight;
        float cos = MathF.Cos(delta);
        float sin = MathF.Sin(delta);
        float absCos = MathF.Abs(cos);
        float absSin = MathF.Abs(sin);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        var prepared = new List<(float Cx, float Cy, float W, float H)>(rects.Count);
        for (int i = 0; i < rects.Count; i++)
        {
            Rect r = rects[i];
            float cx = r.X + r.Width * 0.5f;
            float cy = r.Y + r.Height * 0.5f;
            float rx = cx * cos - cy * sin;
            float ry = cx * sin + cy * cos;
            prepared.Add((rx, ry, r.Width, r.Height));
            float ex = (absCos * r.Width + absSin * r.Height) * 0.5f;
            float ey = (absSin * r.Width + absCos * r.Height) * 0.5f;
            if (rx - ex < minX) minX = rx - ex;
            if (ry - ey < minY) minY = ry - ey;
            if (rx + ex > maxX) maxX = rx + ex;
            if (ry + ey > maxY) maxY = ry + ey;
        }
        float w = MathF.Max(1f, maxX - minX);
        float h = MathF.Max(1f, maxY - minY);
        float scale = maxSize / MathF.Max(w, h);
        float ox = center.X - (minX + maxX) * 0.5f * scale;
        float oy = center.Y - (minY + maxY) * 0.5f * scale;
        Color color = SilhouetteColor;
        for (int i = 0; i < prepared.Count; i++)
        {
            (float pcx, float pcy, float pw, float ph) = prepared[i];
            float px = ox + pcx * scale;
            float py = oy + pcy * scale;
            float hw = pw * scale * 0.5f;
            float hh = ph * scale * 0.5f;
            Quad q = new Quad(Rect.FromEdges(px - hw, py - hh, px + hw, py + hh), delta, color);
            gfx.Draw(in q);
        }
        // Small nose tick (ship faces up in the panel like the vanilla HUD silhouette).
        DrawLineImmediate(gfx, new Vector2(center.X, oy - 4f), new Vector2(center.X, oy - 1f), 1.6f, color);
    }

    private static List<Rect> BuildSilhouetteRects(Ship ship)
    {
        var rects = new List<Rect>();
        try
        {
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                Part part = ship.Parts[i];
                if (part == null || part.IsDestroyed) continue;
                IntRect r = part.Rect;
                if (r.Width <= 0 || r.Height <= 0) continue;
                // Part.Rect is in ship blueprint cells (X right, Y down, same frame as the UI).
                rects.Add(new Rect(r.X, r.Y, r.Width, r.Height));
            }
        }
        catch
        {
            return rects;
        }
        return rects;
    }

    // ---------------------------------------------------------------- overlay

    private static void DrawOverlay(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale, GameRoot game, RadarRuntime runtime)
    {
        if (!runtime.Enabled || runtime.Observer == null || !runtime.Observer.HasBestShip || runtime.BestShip == null || game.Sim == null)
        {
            return;
        }
        try
        {
            SimRoot sim = game.Sim;
            RadarObserver observer = runtime.Observer;
            RadarTuning tuning = runtime.Tuning;
            double time = App.Clock.Time;
            // RWR arcs in the vanilla minimap are always shown, independent of camera zoom. Draw them
            // before any text in this widget pass (font text changes the graphics state for raw quads).
            if (game.Gui != null && game.Gui.Minimap != null)
            {
                DrawMinimapRwr(gfx, game.Gui.Minimap, game.Gui.Minimap.ScreenRect, observer, tuning, time);
            }
            // Owner correction 26.12.2026 23:50: the tactical overlay appears only when the camera is
            // zoomed out and fades out completely when the camera is close to the ship.
            float viewWidth = ViewWidthMeters(game);
            float fade = Math.Clamp((viewWidth - tuning.OverlayFadeStartViewMeters) / MathF.Max(1f, tuning.OverlayFadeEndViewMeters - tuning.OverlayFadeStartViewMeters), 0f, 1f);
            if (fade <= 0.001f)
            {
                return;
            }
            using (gfx.PushClipperIntersect(pixelRect))
            {
                gfx.SetToMaterial(null);
                if (!TryWorldToUi(game, observer.BestPosition.X, observer.BestPosition.Y, out Vector2 shipUi))
                {
                    return;
                }
                float radiusUi = WorldLengthToUi(game, observer.BestPosition.X, observer.BestPosition.Y, MathF.Max(1000f, observer.BestRangeMeters));
                if (radiusUi < 4f) return;

                // FOV circle/sector: real scale, thin, ~80% transparent, faded by zoom.
                float alpha = Math.Clamp(tuning.OverlayAlpha, 0.05f, 0.5f) * fade;
                Color fovColor = new Color(0.92f, 0.95f, 0.98f, alpha);
                RadarMode mode = observer.BestMode;
                float headingDeg = RadarGeometry.NormalizeDegrees(observer.BestHeadingRadians * (180f / MathF.PI));
                DrawFov(gfx, game, observer, mode, headingDeg, radiusUi, fovColor, tuning, time);

                // RWR arcs around the ship (white/yellow/red; only enemy radars; bearing only; fade with overlay).
                // Must be drawn before any text in this widget pass.
                DrawRwrAround(gfx, shipUi, observer, tuning, time, 0f, fade);

                // Contacts + labels (labels only when zoomed out).
                bool labels = RadarView.LabelsVisible(viewWidth, observer.BestRangeMeters, tuning);
                string kmUnit = T("GlobalWar/Radar/UnitKm");
                string mpsUnit = T("GlobalWar/Radar/UnitMps");
                var contacts = VisibleContacts(observer);
                RadarContact? selected = null;
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    if (c.Revealed && runtime.SelectedContactKey == c.TargetKey) selected = c;
                }
                Vector2 selPos = Vector2.Zero;
                bool cardOk = selected != null && TryContactOverlayPos(game, runtime, selected, out selPos, out _);
                bool showCard = cardOk && fade > 0.5f;
                if (showCard)
                {
                    DrawContactCard(gfx, uiScreenRect, selected!, selPos, tuning, kmUnit, mpsUnit);
                }
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    if (!c.Revealed) continue;
                    if (!TryContactOverlayPos(game, runtime, c, out Vector2 pos, out bool onScreen)) continue;
                    float cAlpha = RadarView.ContactAlpha(c, tuning) * fade;
                    Color color = ColorForIdentity(c.Identity, cAlpha);
                    if (c.State == ContactState.BearingOnly)
                    {
                        float bearing = c.BearingDegrees + RadarView.ContactJitterDegrees(c, tuning, time);
                        float rad = bearing * (MathF.PI / 180f);
                        Vector2 end = new Vector2(shipUi.X + MathF.Cos(rad) * radiusUi, shipUi.Y + MathF.Sin(rad) * radiusUi);
                        DrawLineImmediate(gfx, shipUi, end, 1.0f, ColorForIdentity(c.Identity, tuning.BearingLineAlpha * fade));
                        continue;
                    }
                    if (c.Identity == RadarIdentity.Enemy)
                    {
                        DrawLineImmediate(gfx, shipUi, pos, 1.0f, new Color(EnemyColor.R, EnemyColor.G, EnemyColor.B, 0.45f * fade));
                    }
                    DrawDiscImmediate(gfx, pos, 4.0f, color);
                    if (labels && !(showCard && selected != null && c.TargetKey == selected.TargetKey))
                    {
                        string dist = RadarView.FormatDistance(c.RangeMeters, kmUnit);
                        string speed = T("GlobalWar/Radar/SpeedLine").Replace("{0}", RadarView.FormatSpeed(c.SpeedMetersPerSecond, mpsUnit));
                        Font.Default.DrawText(gfx, dist, new Vector2(pos.X + 7f, pos.Y - 14f), color, LabelBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                        Font.Default.DrawText(gfx, speed, new Vector2(pos.X + 7f, pos.Y - 1f), color, LabelBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                        if (!onScreen)
                        {
                            // Clamped contact arrow is implicit via the dot at the screen edge.
                        }
                    }
                }

            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR overlay error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void DrawFov(GraphicsManager gfx, GameRoot game, RadarObserver observer, RadarMode mode, float headingDeg, float radiusUi, Color color, RadarTuning tuning, double time)
    {
        Vector2 shipUi = Vector2.Zero;
        if (!TryWorldToUi(game, observer.BestPosition.X, observer.BestPosition.Y, out shipUi))
        {
            return;
        }
        float half = RadarGeometry.HalfWidthDegrees(mode);
        if (mode == RadarMode.Sphere)
        {
            DrawCircleOutlineImmediate(gfx, shipUi, radiusUi, OverlayLineWidth, color, 72);
        }
        else
        {
            DrawSector(gfx, game, observer.BestPosition, headingDeg - half, headingDeg + half, radiusUi, OverlayLineWidth, color);
        }
        // Moving sweep lines inside the sector (kinetic detail from answer 24).
        float sweepDeg = RadarSystem.SweepDegreesAt(time, tuning);
        float diff = RadarGeometry.AngleDiffDegrees(sweepDeg, headingDeg);
        bool inSector = mode == RadarMode.Sphere || MathF.Abs(diff) <= half;
        if (inSector)
        {
            DrawWorldRay(gfx, game, observer.BestPosition, sweepDeg, radiusUi, 1.0f, new Color(color.R, color.G, color.B, Math.Min(0.5f, color.A * 2.2f)));
            float second = RadarGeometry.NormalizeDegrees(sweepDeg - 14f);
            float diff2 = RadarGeometry.AngleDiffDegrees(second, headingDeg);
            if (mode == RadarMode.Sphere || MathF.Abs(diff2) <= half)
            {
                DrawWorldRay(gfx, game, observer.BestPosition, second, radiusUi, 0.8f, new Color(color.R, color.G, color.B, color.A * 0.7f));
            }
        }
    }

    private static void DrawSector(GraphicsManager gfx, GameRoot game, WorldVector2 center, float startDeg, float endDeg, float radiusUi, float thickness, Color color)
    {
        if (!TryWorldToUi(game, center.X, center.Y, out Vector2 shipUi))
        {
            return;
        }
        int steps = 24;
        Vector2 prev = Vector2.Zero;
        bool hasPrev = false;
        for (int i = 0; i <= steps; i++)
        {
            float a = (startDeg + (endDeg - startDeg) * i / steps) * (MathF.PI / 180f);
            Vector2 world = new Vector2(center.X + MathF.Cos(a) * RangeFromUi(game, center, radiusUi), center.Y + MathF.Sin(a) * RangeFromUi(game, center, radiusUi));
            if (!TryWorldToUi(game, world.X, world.Y, out Vector2 ui)) continue;
            if (hasPrev)
            {
                DrawLineImmediate(gfx, prev, ui, thickness, color);
            }
            prev = ui;
            hasPrev = true;
        }
        float range = RangeFromUi(game, center, radiusUi);
        Vector2 e1 = new Vector2(center.X + MathF.Cos(startDeg * MathF.PI / 180f) * range, center.Y + MathF.Sin(startDeg * MathF.PI / 180f) * range);
        Vector2 e2 = new Vector2(center.X + MathF.Cos(endDeg * MathF.PI / 180f) * range, center.Y + MathF.Sin(endDeg * MathF.PI / 180f) * range);
        if (TryWorldToUi(game, e1.X, e1.Y, out Vector2 ui1)) DrawLineImmediate(gfx, shipUi, ui1, thickness, color);
        if (TryWorldToUi(game, e2.X, e2.Y, out Vector2 ui2)) DrawLineImmediate(gfx, shipUi, ui2, thickness, color);
    }

    private static float RangeFromUi(GameRoot game, WorldVector2 center, float radiusUi)
    {
        // Convert a UI radius back to world meters using the world->UI scale at the ship.
        SimRoot sim = game.Sim;
        if (!TryWorldToUi(game, center.X, center.Y, out Vector2 a)) return 30_000f;
        if (!TryWorldToUi(game, center.X + 1000f, center.Y, out Vector2 b)) return 30_000f;
        float perKm = (b - a).Length;
        if (perKm < 1e-4f) return 30_000f;
        return radiusUi / perKm * 1000f;
    }

    private static void DrawWorldRay(GraphicsManager gfx, GameRoot game, WorldVector2 center, float bearingDeg, float radiusUi, float thickness, Color color)
    {
        if (!TryWorldToUi(game, center.X, center.Y, out Vector2 shipUi)) return;
        float range = RangeFromUi(game, center, radiusUi);
        float a = bearingDeg * (MathF.PI / 180f);
        WorldVector2 end = new WorldVector2(center.X + MathF.Cos(a) * range, center.Y + MathF.Sin(a) * range);
        if (!TryWorldToUi(game, end.X, end.Y, out Vector2 uiEnd)) return;
        DrawLineImmediate(gfx, shipUi, uiEnd, thickness, color);
    }

    private static void DrawMinimapRwr(GraphicsManager gfx, Minimap minimap, Rect mm, RadarObserver observer, RadarTuning tuning, double time)
    {
        if (observer.Rwr.Count == 0) return;
        if (mm.Width <= 10f || mm.Height <= 10f) return;
        gfx.SetToMaterial(null);
        float rotation = 0f;
        Vector2 center = new Vector2(mm.X + mm.Width * 0.5f, mm.Y + mm.Height * 0.5f);
        try
        {
            if (MinimapWorldRectField != null && MinimapWorldRectField.GetValue(minimap) is RotRect wr)
            {
                rotation = (float)wr.Rotation;
                Vector2 ship = new Vector2(observer.BestPosition.X, observer.BestPosition.Y);
                Vector2 rel = ship.RotateAround(wr.Location, -rotation);
                float w = MathF.Max(1f, wr.Width);
                float h = MathF.Max(1f, wr.Height);
                float fx = (rel.X - wr.X) / w;
                float fy = (rel.Y - wr.Y) / h;
                center = new Vector2(mm.X + fx * mm.Width, mm.Y + fy * mm.Height);
            }
        }
        catch
        {
            rotation = 0f;
        }
        float radius = MathF.Min(mm.Width, mm.Height) * 0.10f;
        float margin = radius + 8f;
        center = new Vector2(
            Math.Clamp(center.X, mm.X + margin, mm.Right - margin),
            Math.Clamp(center.Y, mm.Y + margin, mm.Bottom - margin));
        DrawRwrAround(gfx, center, observer, tuning, time, radius, 1f, -rotation * (180f / MathF.PI));
    }

    private static readonly System.Reflection.FieldInfo? MinimapWorldRectField =
        typeof(Minimap).GetField("_minimapWorldRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    private static void DrawRwrAround(GraphicsManager gfx, Vector2 center, RadarObserver observer, RadarTuning tuning, double time, float radiusOverride = 0f, float fade = 1f, float bearingOffsetDeg = 0f)
    {
        if (observer.Rwr.Count == 0) return;
        float radius = radiusOverride > 0f ? radiusOverride : 78f;
        for (int i = 0; i < observer.Rwr.Count; i++)
        {
            RadarRwrBurst b = observer.Rwr[i];
            bool blinking = b.State == RwrState.Locking && Math.Sin(time * Math.PI * 2.0 * 2.0) < 0.0;
            if (blinking) continue;
            float alpha = Math.Clamp(tuning.RwrMinAlpha, 0.75f, 1f) * fade;
            Color color = ColorForRwr(b.State, alpha);
            float bRad = (b.BearingDegrees + bearingOffsetDeg) * (MathF.PI / 180f);
            DrawArc(gfx, center, radius, bRad - 12f * MathF.PI / 180f, bRad + 12f * MathF.PI / 180f, 2.2f, color);
            DrawArc(gfx, center, radius + 6f, bRad - 8f * MathF.PI / 180f, bRad + 8f * MathF.PI / 180f, 1.6f, color);
        }
    }

    private static void DrawArc(GraphicsManager gfx, Vector2 center, float radius, float startRad, float endRad, float thickness, Color color)
    {
        const int steps = 8;
        Vector2 prev = new Vector2(center.X + MathF.Cos(startRad) * radius, center.Y + MathF.Sin(startRad) * radius);
        for (int i = 1; i <= steps; i++)
        {
            float a = startRad + (endRad - startRad) * i / steps;
            Vector2 next = new Vector2(center.X + MathF.Cos(a) * radius, center.Y + MathF.Sin(a) * radius);
            DrawLineImmediate(gfx, prev, next, thickness, color);
            prev = next;
        }
    }

    private static bool TryContactOverlayPos(GameRoot game, RadarRuntime runtime, RadarContact contact, out Vector2 ui, out bool onScreen)
    {
        ui = Vector2.Zero;
        onScreen = false;
        RadarObserver observer = runtime.Observer;
        if (observer == null || !observer.HasBestShip) return false;
        double time = App.Clock.Time;
        float bearing = contact.BearingDegrees + RadarView.ContactJitterDegrees(contact, runtime.Tuning, time);
        float rad = bearing * (MathF.PI / 180f);
        float range = contact.RangeMeters;
        WorldVector2 world = new WorldVector2(
            observer.BestPosition.X + MathF.Cos(rad) * range,
            observer.BestPosition.Y + MathF.Sin(rad) * range);
        if (!TryWorldToUi(game, world.X, world.Y, out Vector2 raw)) return false;
        Rect view = ViewUiRect(game);
        float margin = 18f;
        float x = Math.Clamp(raw.X, view.X + margin, view.X + view.Width - margin);
        float y = Math.Clamp(raw.Y, view.Y + margin + 20f, view.Y + view.Height - margin);
        onScreen = MathF.Abs(raw.X - x) < 0.5f && MathF.Abs(raw.Y - y) < 0.5f;
        ui = new Vector2(x, y);
        return true;
    }

    private static void DrawContactCard(GraphicsManager gfx, Rect uiScreenRect, RadarContact contact, Vector2 anchor, RadarTuning tuning, string kmUnit, string mpsUnit)
    {
        string title;
        string? titleKey = RadarView.CardTitleKey(contact);
        if (titleKey != null && titleKey.StartsWith("GlobalWar/", StringComparison.Ordinal))
        {
            title = T(titleKey);
        }
        else
        {
            title = titleKey ?? "";
        }
        var rows = new List<(string Label, string Value)>();
        rows.Add((T("GlobalWar/Radar/Distance"), RadarView.FormatDistance(contact.RangeMeters, kmUnit)));
        rows.Add((T("GlobalWar/Radar/Speed"), RadarView.FormatSpeed(contact.SpeedMetersPerSecond, mpsUnit)));
        string faction = contact.Classified
            ? T(contact.Identity switch
            {
                RadarIdentity.Enemy => "GlobalWar/Radar/FactionEnemy",
                RadarIdentity.Neutral => "GlobalWar/Radar/FactionNeutral",
                RadarIdentity.Ally => "GlobalWar/Radar/FactionAlly",
                _ => "GlobalWar/Radar/FactionUnknown"
            })
            : T("GlobalWar/Radar/FactionUnknown");
        rows.Add((T("GlobalWar/Radar/Faction"), faction));
        if (contact.Classified)
        {
            string cls = string.IsNullOrEmpty(contact.ClassLabel) ? "-" : contact.ClassLabel;
            if (cls == "Ship") cls = T("GlobalWar/Radar/ClassShip");
            if (contact.PartCountEstimate > 0)
            {
                cls = cls + " (" + contact.PartCountEstimate.ToString(CultureInfo.InvariantCulture) + ")";
            }
            rows.Add((T("GlobalWar/Radar/Class"), cls));
            rows.Add((T("GlobalWar/Radar/Status"), contact.State == ContactState.Tracked ? T("GlobalWar/Radar/StatusTracked") : T("GlobalWar/Radar/StatusBearing")));
        }
        else
        {
            rows.Add((T("GlobalWar/Radar/Status"), contact.State == ContactState.Tracked ? T("GlobalWar/Radar/StatusTracked") : T("GlobalWar/Radar/StatusBearing")));
        }
        if (rows.Count > 5) rows.RemoveRange(5, rows.Count - 5);

        const float cardW = 214f;
        float cardH = 24f + rows.Count * 13f + 6f;
        float x = anchor.X + 14f;
        float y = anchor.Y - cardH * 0.5f;
        if (x + cardW > uiScreenRect.Right - 6f) x = anchor.X - cardW - 14f;
        if (x < uiScreenRect.X + 6f) x = uiScreenRect.X + 6f;
        if (y + cardH > uiScreenRect.Bottom - 6f) y = uiScreenRect.Bottom - 6f - cardH;
        if (y < uiScreenRect.Y + 6f) y = uiScreenRect.Y + 6f;
        var cardRect = Rect.FromEdges(x, y, x + cardW, y + cardH);
        DrawFilledRectImmediate(gfx, cardRect.Left, cardRect.Top, cardRect.Right, cardRect.Bottom, new Color(0.03f, 0.05f, 0.08f, 0.86f));
        DrawLineImmediate(gfx, new Vector2(x, y), new Vector2(x + cardW, y), 1f, PanelBorder);
        DrawLineImmediate(gfx, new Vector2(x, y + cardH), new Vector2(x + cardW, y + cardH), 1f, PanelBorder);
        DrawLineImmediate(gfx, new Vector2(x, y), new Vector2(x, y + cardH), 1f, PanelBorder);
        DrawLineImmediate(gfx, new Vector2(x + cardW, y), new Vector2(x + cardW, y + cardH), 1f, PanelBorder);
        Color textColor = new Color(0.90f, 0.93f, 0.96f, 0.95f);
        Color labelColor = new Color(0.62f, 0.70f, 0.78f, 0.95f);
        Color titleColor = ColorForIdentity(contact.Classified ? contact.Identity : RadarIdentity.Unknown, 1f);
        Font.Default.DrawText(gfx, title, new Vector2(x + 7f, y + 6f), titleColor, LabelBackdrop, 12, 1f, FontStyle.Regular, 0f, orthographic: false);
        for (int i = 0; i < rows.Count; i++)
        {
            float ry = y + 24f + i * 13f;
            Font.Default.DrawText(gfx, rows[i].Label, new Vector2(x + 7f, ry), labelColor, LabelBackdrop, 11, 1f, FontStyle.Regular, 0f, orthographic: false);
            Font.Default.DrawText(gfx, rows[i].Value, new Vector2(x + 82f, ry), textColor, LabelBackdrop, 11, 1f, FontStyle.Regular, 0f, orthographic: false);
        }
    }

    // ---------------------------------------------------------------- transforms

    private static bool TryWorldToUi(GameRoot game, float worldX, float worldY, out Vector2 ui)
    {
        ui = Vector2.Zero;
        if (game?.Sim?.Viewport == null || game.Gui == null) return false;
        Vector2 pixel = game.Sim.Viewport.TransformScreenPointFromWorld(new Vector2(worldX, worldY));
        ui = game.Gui.TransformToUI(pixel);
        return true;
    }

    private static float WorldLengthToUi(GameRoot game, float worldX, float worldY, float meters)
    {
        if (!TryWorldToUi(game, worldX, worldY, out Vector2 a)) return 0f;
        if (!TryWorldToUi(game, worldX + meters, worldY, out Vector2 b)) return 0f;
        return (b - a).Length;
    }

    private static float ViewWidthMeters(GameRoot game)
    {
        try
        {
            SimRoot sim = game.Sim;
            if (sim?.Viewport == null) return 0f;
            IntRect vp = sim.Viewport.GetViewportRect();
            Vector2 a = sim.Viewport.TransformScreenPointToWorld(new Vector2(vp.X, vp.Y));
            Vector2 b = sim.Viewport.TransformScreenPointToWorld(new Vector2(vp.X + vp.Width, vp.Y));
            return (b - a).Length;
        }
        catch
        {
            return 0f;
        }
    }

    private static Rect ViewUiRect(GameRoot game)
    {
        try
        {
            if (game?.Sim?.Viewport != null)
            {
                IntRect vp = game.Sim.Viewport.GetViewportRect();
                Vector2 tl = game.Gui.TransformToUI(new Vector2(vp.X, vp.Y));
                Vector2 br = game.Gui.TransformToUI(new Vector2(vp.X + vp.Width, vp.Y + vp.Height));
                return Rect.FromEdges(tl.X, tl.Y, br.X, br.Y);
            }
        }
        catch
        {
        }
        return Rect.FromEdges(0f, 0f, 1920f, 1080f);
    }

    // ---------------------------------------------------------------- primitives

    private static void DrawFilledRectImmediate(GraphicsManager gfx, float x0, float y0, float x1, float y1, Color color)
    {
        var v1 = new Vert(new Vector3(x0, y0, 0f), color);
        var v2 = new Vert(new Vector3(x1, y0, 0f), color);
        var v3 = new Vert(new Vector3(x1, y1, 0f), color);
        var v4 = new Vert(new Vector3(x0, y1, 0f), color);
        Quad quad = new Quad(v1, v2, v3, v4);
        gfx.Draw(in quad);
    }

    private static void DrawLineImmediate(GraphicsManager gfx, Vector2 a, Vector2 b, float thickness, Color color)
    {
        Vector2 d = b - a;
        float len = d.Length;
        if (len < 0.001f) return;
        Vector2 n = new Vector2(-d.Y / len, d.X / len) * (thickness * 0.5f);
        var v1 = new Vert(new Vector3(a.X + n.X, a.Y + n.Y, 0f), color);
        var v2 = new Vert(new Vector3(a.X - n.X, a.Y - n.Y, 0f), color);
        var v3 = new Vert(new Vector3(b.X + n.X, b.Y + n.Y, 0f), color);
        var v4 = new Vert(new Vector3(b.X - n.X, b.Y - n.Y, 0f), color);
        Quad quad = new Quad(v1, v2, v3, v4);
        gfx.Draw(in quad);
    }

    private static void DrawDiscImmediate(GraphicsManager gfx, Vector2 center, float radius, Color color)
    {
        int segments = 10;
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            var va = new Vert(new Vector3(center.X, center.Y, 0f), color);
            var vb = new Vert(new Vector3(prev.X, prev.Y, 0f), color);
            var vc = new Vert(new Vector3(next.X, next.Y, 0f), color);
            Quad quad = new Quad(va, va, vb, vc);
            gfx.Draw(in quad);
            prev = next;
        }
    }

    private static void DrawCircleOutlineImmediate(GraphicsManager gfx, Vector2 center, float radius, float thickness, Color color, int segments)
    {
        if (radius < 1f) return;
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            DrawLineImmediate(gfx, prev, next, thickness, color);
            prev = next;
        }
    }
}
