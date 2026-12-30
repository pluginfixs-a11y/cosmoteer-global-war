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
using Halfling.Gui.Components.Hierarchy;
using Halfling.Graphics;
using Halfling.Graphics.Text;

namespace GlobalWar;

/// <summary>
/// Radar panel (above the vanilla minimap), zoom-out tactical overlay, RWR arcs and contact card.
/// Rendering is two-phase: ALL raw primitives first, ALL font text last. In this widget pass Font.DrawText
/// switches the graphics material and breaks any raw quad drawn after it.
/// </summary>
internal static class RadarGui
{
    private sealed class Installed
    {
        public LayoutBox? Overlay;
        public LayoutBox? Panel;
        public GameGui? Gui;
        public EventHandler<EventArgs>? AfterFrameInput;
    }

    private static Color FadeColor(Color c, float fade)
    {
        return new Color(c.R, c.G, c.B, c.A * fade);
    }

    private sealed class SilhouetteEntry
    {
        public List<(float Cx, float Cy, float W, float H)> Prepared = new List<(float, float, float, float)>();
        public float Delta;
        public float MinX;
        public float MinY;
        public float MaxX;
        public float MaxY;
        public long Signature;
    }

    private sealed class CardModel
    {
        public string Title = "";
        public List<(string Label, string Value)> Rows = new List<(string, string)>();
        public float Width;
        public float Height;
        // 017: lock button inside the card; coordinates are relative to the card's top-left.
        public Rect ButtonRect;
        public string ButtonLabel = "";
        public bool ButtonVisible;
    }

    private readonly struct ContactDraw
    {
        public ContactDraw(RadarContact contact, Vector2 pos, bool onScreen, bool bearingOnly)
        {
            Contact = contact;
            Pos = pos;
            OnScreen = onScreen;
            BearingOnly = bearingOnly;
        }

        public RadarContact Contact { get; }
        public Vector2 Pos { get; }
        public bool OnScreen { get; }
        public bool BearingOnly { get; }
    }

    private static readonly Dictionary<GameGui, Installed> InstalledByGui = new Dictionary<GameGui, Installed>();
    private static readonly Dictionary<string, SilhouetteEntry> SilhouetteCache = new Dictionary<string, SilhouetteEntry>(StringComparer.Ordinal);
    // Per-frame scratch buffers (GUI passes are single-threaded and never nested; always Clear()'d before use).
    private static readonly List<RadarContact> VisibleScratch = new List<RadarContact>();
    private static readonly List<(Vector2 Pos, float Range, Color Color, bool Selected)> PanelLabelsScratch = new List<(Vector2, float, Color, bool)>();
    private static readonly List<Rect> OccupiedScratch = new List<Rect>();
    private static readonly List<int> OrderScratch = new List<int>();
    private static readonly List<ContactDraw> ItemsScratch = new List<ContactDraw>();
    private static readonly List<Rect> SilhouetteRectsScratch = new List<Rect>();
    private static readonly Dictionary<(string Text, int Size), Vector2> TextMeasureCache = new Dictionary<(string, int), Vector2>();

    private static readonly Color PanelFill = new Color(0.035f, 0.055f, 0.085f, 0.78f);
    private static readonly Color PanelBorder = new Color(0.32f, 0.50f, 0.68f, 0.55f);
    private static readonly Color PanelButtonFill = new Color(0.10f, 0.16f, 0.24f, 0.72f);
    private static readonly Color PanelButtonHover = new Color(0.16f, 0.25f, 0.36f, 0.88f);
    private static readonly Color WhiteColor = new Color(0.94f, 0.96f, 1.0f, 1f);
    private static readonly Color EnemyColor = new Color(1.0f, 0.30f, 0.26f, 1f);
    private static readonly Color NeutralColor = new Color(1.0f, 0.82f, 0.30f, 1f);
    private static readonly Color AllyColor = new Color(0.35f, 0.80f, 0.45f, 1f);
    private static readonly Color WreckColor = new Color(0.62f, 0.66f, 0.72f, 1f);
    private static readonly Color SilhouetteColor = new Color(0.24f, 0.92f, 0.42f, 0.95f);
    private static readonly Color MarkerHalo = new Color(0.01f, 0.02f, 0.03f, 0.88f);
    private static readonly Color LabelBackdrop = new Color(0f, 0f, 0f, 0.58f);
    private static readonly Color CardFill = new Color(0.035f, 0.055f, 0.085f, 0.95f);
    private static readonly Color CardBorder = new Color(0.34f, 0.52f, 0.70f, 0.78f);
    private static readonly Color TextMuted = new Color(0.62f, 0.69f, 0.78f, 1f);
    private static readonly Color TextMain = new Color(0.94f, 0.96f, 1f, 1f);
    private static readonly Color SelectedRing = new Color(1.0f, 0.95f, 0.76f, 0.95f);
    private static readonly Color HoverRing = new Color(0.94f, 0.97f, 1f, 0.62f);
    private static readonly Color LockColor = new Color(1.0f, 0.58f, 0.22f, 0.95f);
    private static readonly Color ClearBackdrop = new Color(0f, 0f, 0f, 0f);
    private const float EdgeArcHalfDegrees = 5f;
    private const float EdgeArcHalfRadians = EdgeArcHalfDegrees * MathF.PI / 180f;

    private const float OverlayLineWidth = 1.1f;
    // Owner 27.12.2026 12:20: with the radar switched off (passive) the overlay circle/sector is dimmer.
    private const float PassiveFovAlphaFactor = 0.45f;
    private const int OverlayFontSize = 12;
    private const int PanelFontSize = 9;
    private const float ContactHitRadius = 24f;
    private const float TitleFontSize = 13f;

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
            // A new GameGui means a new game/load: drop stale widget caches of the old GUI/runtime and
            // detach the old frame-input handler so it cannot keep the old GameRoot alive.
            foreach (KeyValuePair<GameGui, Installed> oldEntry in InstalledByGui)
            {
                Installed old = oldEntry.Value;
                if (old?.Gui != null && old.AfterFrameInput != null)
                {
                    ((IFrameEvents)old.Gui).AfterFrameInput -= old.AfterFrameInput;
                }
            }
            InstalledByGui.Clear();
            SilhouetteCache.Clear();
            TextMeasureCache.Clear();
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
            // Same slide/fade as the vanilla Minimap when the galaxy map opens (MapDisplayFactor).
            panel.Components.Add(WidgetFader.ShowWhenMapHidden(game, controlActiveState: false, controlOpacity: true, new Vector2(0f, 200f)));
            game.Gui.RootWidget.AddChild(panel);

            // T72: the click must be consumed inside Gui.Input (before GameRoot calls Sim.Input(!Gui.Reacted)).
            EventHandler<EventArgs> afterFrameInput = (_, _) => OnAfterFrameInput(game, runtime);
            ((IFrameEvents)game.Gui).AfterFrameInput += afterFrameInput;
            InstalledByGui[game.Gui] = new Installed { Overlay = overlay, Panel = panel, Gui = game.Gui, AfterFrameInput = afterFrameInput };
            ModEntry.Log("RADAR gui installed panel=(-184,-366,174,174) overlay=fill");
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR gui install error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// Radar HUD is shown only in normal flight: not over dialogs/menus/war map, not when the
    /// vanilla minimap is hidden (galaxy map fade), and not while ship editor / paint / crew /
    /// resources toolboxes are open (owner 27.12.2026 11:11).
    /// </summary>
    internal static bool ShouldShowRadar(GameRoot game, RadarRuntime runtime)
    {
        if (game == null || game.Gui == null || game.Sim == null || runtime == null || !runtime.Enabled || runtime.BestShip == null)
        {
            return false;
        }
        bool isTopState = true;
        try
        {
            foreach (object state in (System.Collections.IEnumerable)App.Director.States)
            {
                isTopState = ReferenceEquals(state, game);
                break;
            }
        }
        catch
        {
            isTopState = true;
        }
        if (!isTopState)
        {
            return false;
        }
        Minimap? minimap = game.Gui.Minimap;
        // T44: same 0.01 alpha threshold as the panel fade and the canvas check.
        if (minimap == null || !minimap.SelfActive || minimap.RenderSettings.ColorScale.A <= 0.01f)
        {
            return false;
        }
        try
        {
            ShipGui? shipGui = game.Gui.ShipGui;
            if (shipGui != null && shipGui.HasOpenToolbox)
            {
                return false;
            }
        }
        catch
        {
            // If the game UI layout changes, fail open (radar stays usable).
        }
        return true;
    }

    /// <summary>Syncs radar widget active state with ShouldShowRadar so hidden widgets also skip input.</summary>
    public static void UpdateVisibility(GameRoot game, RadarRuntime runtime)
    {
        if (game?.Gui == null) return;
        bool visible = ShouldShowRadar(game, runtime);
        if (!InstalledByGui.TryGetValue(game.Gui, out Installed? inst) || inst == null) return;
        if (inst.Panel != null)
        {
            inst.Panel.SelfActive = visible && game.Gui.Minimap != null && game.Gui.Minimap.SelfActive;
        }
        if (inst.Overlay != null)
        {
            inst.Overlay.SelfActive = visible;
        }
    }

    private static void OnAfterFrameInput(GameRoot game, RadarRuntime runtime)
    {
        try
        {
            if (!TickInput(game, runtime))
            {
                return;
            }
            // T72: GuiRoot<TRoot>.Reacted is copied into GameGui.Reacted by GameGui.Input (line 813) right
            // after AfterFrameInput; setting it here makes GameRoot.Input pass !Gui.Reacted=false to Sim.Input.
            var guiRoot = (GuiRoot<LayoutBox>)game.Gui;
            guiRoot.Reacted = true;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR input error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Returns true when the click was consumed by the radar panel/contact (world input must not see it).</summary>
    public static bool TickInput(GameRoot game, RadarRuntime runtime)
    {
        if (game == null || game.Gui == null || game.Sim == null || runtime == null || !runtime.Enabled || runtime.BestShip == null)
        {
            return false;
        }
        try
        {
            if (!Inputs.General.UIClick.WasPressed || ((GuiRoot<LayoutBox>)game.Gui).Reacted)
            {
                return false;
            }
            if (!ShouldShowRadar(game, runtime))
            {
                return false;
            }
            Vector2 mouse = game.Gui.UIMouseLocation;
            InstalledByGui.TryGetValue(game.Gui, out Installed? inst);
            if (game.Gui.Minimap != null && game.Gui.Minimap.ScreenRect.Contains(mouse))
            {
                return false;
            }
            RadarObserver observer = runtime.Observer;
            if (observer == null || !observer.HasBestShip)
            {
                return false;
            }
            RadarTuning tuning = runtime.Tuning;
            double time = SimTime(game);
            WorldVector2 ownWorld = LiveOwnPosition(runtime, observer);
            List<RadarContact> contacts = VisibleScratch;
            FillVisibleContacts(observer, contacts, ownWorld, tuning, time);
            RadarContact? selected = FindSelected(contacts, runtime.SelectedContactKey);
            if (selected != null && TryGetContactPos(game, runtime, observer, selected, tuning, time, out Vector2 selAnchor, out _)
                && TryBuildCard(selected, observer, tuning, ownWorld, time, out CardModel? card, out _)
                && card != null)
            {
                Rect view = ViewUiRect(game);
                Rect cardRect = PlaceCard(selAnchor, view, card.Width, card.Height);
                if (card.ButtonVisible)
                {
                    // 017: the lock button inside the card consumes the click (Reacted via TickInput=true).
                    Rect buttonUi = Rect.FromEdges(
                        cardRect.X + card.ButtonRect.X,
                        cardRect.Y + card.ButtonRect.Y,
                        cardRect.X + card.ButtonRect.Right,
                        cardRect.Y + card.ButtonRect.Bottom);
                    if (buttonUi.Contains(mouse))
                    {
                        runtime.ToggleLock(selected.TargetKey);
                        return true;
                    }
                }
                if (cardRect.Contains(mouse))
                {
                    // Click on the card body is consumed: it must not fall through to the world as a move/select order.
                    return true;
                }
            }

            // Panel buttons are checked after the card: a card (up to 270 px wide) that overlaps the
            // bottom-right panel must not steal the click from the card's lock button.
            if (inst?.Panel != null && inst.Panel.SelfActive && inst.Panel.RenderSettings.ColorScale.A > 0.01f && inst.Panel.ScreenRect.Contains(mouse))
            {
                HandlePanelClick(inst.Panel.ScreenRect, mouse, runtime);
                return true;
            }

            string? hit = null;
            float bestDistSq = ContactHitRadius * ContactHitRadius;
            for (int i = 0; i < contacts.Count; i++)
            {
                RadarContact c = contacts[i];
                // 017: only tracked (position-known) contacts are clickable; BearingOnly edge arcs are not.
                if (!RadarView.IsClickable(c))
                {
                    continue;
                }
                // Offscreen contacts are clamped to the view edge and drawn as chevrons; clicking the
                // chevron selects the contact too (same clamped anchor as the overlay/card).
                if (!TryGetContactPos(game, runtime, observer, c, tuning, time, out Vector2 pos, out _))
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
            if (hit != null && hit == runtime.SelectedContactKey)
            {
                runtime.SelectedContactKey = null;
                ModEntry.Log("RADAR select key=" + hit + " on=0");
            }
            else
            {
                runtime.SelectedContactKey = hit;
                if (hit != null)
                {
                    ModEntry.Log("RADAR select key=" + hit + " on=1");
                }
            }
            return hit != null;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR input error: " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    private static void HandlePanelClick(Rect panelRect, Vector2 mouse, RadarRuntime runtime)
    {
        PanelButtonRects(panelRect, out Rect modeRect, out Rect passiveRect);
        if (modeRect.Contains(mouse))
        {
            if (runtime.BestHasRadar)
            {
                runtime.CycleMode();
            }
        }
        else if (passiveRect.Contains(mouse))
        {
            runtime.TogglePassive();
        }
    }

    private static void PanelButtonRects(Rect panel, out Rect modeRect, out Rect passiveRect)
    {
        float pad = 6f;
        float gap = 4f;
        float width = MathF.Max(20f, (panel.Width - pad * 2f - gap) * 0.5f);
        float height = 20f;
        modeRect = Rect.FromEdges(panel.Left + pad, panel.Top + pad, panel.Left + pad + width, panel.Top + pad + height);
        passiveRect = Rect.FromEdges(modeRect.Right + gap, panel.Top + pad, panel.Right - pad, panel.Top + pad + height);
    }

    private static string T(string key)
    {
        // T74: never show a raw localization key to the player; log the missing key once instead.
        try
        {
            if (Strings.TryGetText(key, out string? text) && !string.IsNullOrEmpty(text))
            {
                return text;
            }
            ModEntry.LogOnce("RADAR missing string key=" + key);
            return "";
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR string error key=" + key + ": " + ex.GetType().Name);
            return "";
        }
    }

    private static void FillVisibleContacts(RadarObserver observer, List<RadarContact> list, WorldVector2 ownWorld, RadarTuning tuning, double time)
    {
        list.Clear();
        foreach (KeyValuePair<string, RadarContact> kv in observer.Contacts)
        {
            RadarContact c = kv.Value;
            if (!RadarView.IsVisibleOnPanel(c)) continue;
            // Owner 27.12.2026 14:15: tracked contacts closer than 0.75 km to the own ship are hidden
            // (they are plainly visible in space). 017: bearing-only edge indicators have no position
            // and are never filtered by distance.
            if (RadarView.IsClickable(c))
            {
                bool hasPoint = RadarView.ContactWorldPosition(c, time, tuning, out float wx, out float wy);
                float distance = 0f;
                if (hasPoint)
                {
                    float dx = wx - ownWorld.X;
                    float dy = wy - ownWorld.Y;
                    float d2 = dx * dx + dy * dy;
                    distance = d2 <= 1e-4f || !float.IsFinite(d2) ? 0f : MathF.Sqrt(d2);
                }
                if (RadarView.IsHiddenNearContact(hasPoint, distance, tuning)) continue;
            }
            list.Add(c);
        }
    }

    /// <summary>Live distance from own ship to the contact world point (same as the panel); snapshot fallback.</summary>
    private static float LiveContactRange(WorldVector2 ownWorld, RadarContact c, float fallbackRange, RadarTuning tuning, double time)
    {
        if (c.State == ContactState.Tracked && RadarView.ContactWorldPosition(c, time, tuning, out float wx, out float wy))
        {
            float dx = wx - ownWorld.X;
            float dy = wy - ownWorld.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 > 1e-4f && !float.IsNaN(d2) && !float.IsInfinity(d2))
            {
                return MathF.Sqrt(d2);
            }
        }
        return fallbackRange;
    }

    private static RadarContact? FindSelected(List<RadarContact> contacts, string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        for (int i = 0; i < contacts.Count; i++)
        {
            if (contacts[i].TargetKey == key && RadarView.IsClickable(contacts[i])) return contacts[i];
        }
        return null;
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
        return new Color(c.R, c.G, c.B, c.A * Math.Clamp(alpha, 0f, 1f));
    }

    private static Color ColorForContact(RadarContact contact, float alpha)
    {
        // Unknown (not yet classified) contacts stay white even if the entity already carries a
        // faction/identity after a record->ship migration (owner answer 16).
        Color c = contact.Kind == RadarTargetKind.Wreck ? WreckColor : (!contact.Classified ? WhiteColor : contact.Identity switch
        {
            RadarIdentity.Enemy => EnemyColor,
            RadarIdentity.Neutral => NeutralColor,
            RadarIdentity.Ally => AllyColor,
            _ => WhiteColor
        });
        return new Color(c.R, c.G, c.B, c.A * Math.Clamp(alpha, 0f, 1f));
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

    private static double SimTime(GameRoot game)
    {
        return game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
    }

    // ---------------------------------------------------------------- panel

    private static void DrawPanel(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale, GameRoot game, RadarRuntime runtime)
    {
        if (!runtime.Enabled || runtime.Observer == null || !runtime.Observer.HasBestShip || game.Sim == null || !ShouldShowRadar(game, runtime))
        {
            return;
        }
        // T41: the panel receives the minimap ColorScale (fade when the galaxy/war map opens). Multiply
        // every color's alpha by it, matching the vanilla minimap fade instead of ignoring the argument.
        float fade = float.IsFinite(colorScale.A) ? Math.Clamp(colorScale.A, 0f, 1f) : 1f;
        if (fade <= 0.01f)
        {
            return;
        }
        try
        {
            RadarObserver observer = runtime.Observer;
            RadarTuning tuning = runtime.Tuning;
            double time = SimTime(game);
            WorldVector2 ownWorld = LiveOwnPosition(runtime, observer);
            float width = uiScreenRect.Width;
            float height = uiScreenRect.Height;
            if (width < 20f || height < 20f) return;
            Vector2 mouse = game.Gui != null ? game.Gui.UIMouseLocation : new Vector2(-10000f, -10000f);
            PanelButtonRects(uiScreenRect, out Rect modeRect, out Rect passiveRect);
            bool modeEnabled = runtime.BestHasRadar;

            // ---------------- phase 1: raw primitives only (no font text before this block ends)
            using (gfx.PushClipperIntersect(pixelRect))
            {
                gfx.SetToMaterial(null);
                Color panelFill = FadeColor(PanelFill, fade);
                Color panelBorder = FadeColor(PanelBorder, fade);
                DrawFilledRectImmediate(gfx, uiScreenRect.Left, uiScreenRect.Top, uiScreenRect.Right, uiScreenRect.Bottom, panelFill);
                DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Top), new Vector2(uiScreenRect.Right, uiScreenRect.Top), 1f, panelBorder);
                DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Bottom), new Vector2(uiScreenRect.Right, uiScreenRect.Bottom), 1f, panelBorder);
                DrawLineImmediate(gfx, new Vector2(uiScreenRect.Left, uiScreenRect.Top), new Vector2(uiScreenRect.Left, uiScreenRect.Bottom), 1f, panelBorder);
                DrawLineImmediate(gfx, new Vector2(uiScreenRect.Right, uiScreenRect.Top), new Vector2(uiScreenRect.Right, uiScreenRect.Bottom), 1f, panelBorder);

                DrawButtonBox(gfx, modeRect, modeRect.Contains(mouse) && modeEnabled, modeEnabled, fade);
                DrawButtonBox(gfx, passiveRect, passiveRect.Contains(mouse), true, fade);

                float cx = uiScreenRect.X + width * 0.5f;
                float cy = uiScreenRect.Y + height * 0.5f + 8f;
                float radius = MathF.Min(width, height) * 0.38f;
                Vector2 center = new Vector2(cx, cy);
                float circleAlpha = (observer.BestActive ? 0.62f : 0.62f * PassiveFovAlphaFactor) * fade;
                DrawCircleOutlineImmediate(gfx, center, radius, 0.9f, new Color(0.72f, 0.76f, 0.80f, circleAlpha), 56);

                // Best radar ship silhouette (green, nose up), behind contact markers.
                DrawSilhouette(gfx, runtime, center, 40f, fade);

                // Sweep bar: 1.5 s per 90 deg, ship-relative frame, logical time (stops on pause).
                // Passive radar does not sweep (owner 27.12.2026 12:20).
                float liveHeadingDeg = RadarGeometry.NormalizeDegrees(LiveOwnHeadingRadians(runtime, observer) * (180f / MathF.PI));
                float ownHeadingDeg = liveHeadingDeg + 90f;
                if (observer.BestActive)
                {
                    // 017 (R12): the sweep is attached to the nose and drawn at the current logical time in
                    // the same ship-relative frame as contacts/arcs (smooth at 60 fps; equals the Core
                    // observer.SweepDegrees at LastStepTime because both use the same sweep formulas).
                    RadarMode panelMode = observer.BestMode;
                    float sweepRel;
                    if (!double.IsFinite(time) || tuning == null)
                    {
                        sweepRel = observer.SweepDegrees - observer.BestHeadingRadians * (180f / MathF.PI);
                    }
                    else if (panelMode == RadarMode.Sphere)
                    {
                        sweepRel = RadarSystem.SweepDegreesAt(time, tuning) - liveHeadingDeg;
                    }
                    else
                    {
                        sweepRel = RadarSystem.SweepOffsetDegrees(time, tuning, RadarGeometry.HalfWidthDegrees(panelMode));
                    }
                    float sweep = RadarGeometry.NormalizeDegrees(sweepRel - 90f);
                    float sweepRad = sweep * (MathF.PI / 180f);
                    Vector2 sweepEnd = new Vector2(cx + MathF.Cos(sweepRad) * radius, cy + MathF.Sin(sweepRad) * radius);
                    DrawLineImmediate(gfx, center, sweepEnd, 1.0f, new Color(0.90f, 0.93f, 0.96f, 0.72f * fade));
                }

                float displayRange = RadarView.DisplayRangeMeters(observer, tuning);
                List<RadarContact> contacts = VisibleScratch;
                FillVisibleContacts(observer, contacts, ownWorld, tuning, time);
                List<(Vector2 Pos, float Range, Color Color, bool Selected)> labelItems = PanelLabelsScratch;
                labelItems.Clear();
                Color markerHalo = FadeColor(MarkerHalo, fade);
                Color selectedRing = FadeColor(SelectedRing, fade);
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    bool selected = runtime.SelectedContactKey == c.TargetKey;
                    // 018 (F02): BearingOnly arcs must fade with ContactAlpha while a track degrades;
                    // the 0.75 floor was inherited from dots and made decaying arcs brighter than fresh ones.
                    float alphaFloor = RadarView.IsEdgeOnly(c) ? 0.12f : 0.75f;
                    float baseAlpha = MathF.Max(alphaFloor, RadarView.ContactAlpha(c, tuning)) * fade;
                    Color color = ColorForContact(c, baseAlpha);
                    if (RadarView.IsEdgeOnly(c))
                    {
                        // 017: bearing-only = non-clickable edge arc on the panel circle (like RWR).
                        float bearing = RadarGeometry.NormalizeDegrees(c.BearingDegrees - ownHeadingDeg);
                        float rad = bearing * (MathF.PI / 180f);
                        DrawArc(gfx, center, radius, rad - EdgeArcHalfRadians, rad + EdgeArcHalfRadians, 1.8f, color);
                        continue;
                    }
                    float bearingDeg = c.BearingDegrees;
                    float rangeMeters = c.RangeMeters;
                    if (RadarView.ContactWorldPosition(c, time, tuning, out float wx, out float wy))
                    {
                        WorldVector2 worldPoint = new WorldVector2(wx, wy);
                        float dx = wx - ownWorld.X;
                        float dy = wy - ownWorld.Y;
                        if (dx * dx + dy * dy > 1e-4f)
                        {
                            bearingDeg = RadarGeometry.AngleDegrees(ownWorld, worldPoint);
                            rangeMeters = MathF.Sqrt(dx * dx + dy * dy);
                        }
                    }
                    (float px, float py) = RadarView.PanelPositionFromPolar(bearingDeg, rangeMeters, displayRange, cx, cy, radius - 5f, ownHeadingDeg);
                    Vector2 p = new Vector2(px, py);
                    bool hasLock = RadarView.TryGetLock(observer, c.TargetKey, out RadarLock? lockEntry) && lockEntry != null;
                    if (hasLock)
                    {
                        // 017: a line to the target only when it is locked/locking; owner 29.12.2026:
                        // during Locking the line blinks (same 2 Hz pattern as the RWR locking arc).
                        Color lockLine = color;
                        if (!lockEntry!.Locked)
                        {
                            float s = MathF.Sin((float)(time * Math.PI * 2.0));
                            lockLine = new Color(color.R, color.G, color.B, color.A * (0.35f + 0.65f * s * s));
                        }
                        DrawLineImmediate(gfx, center, p, 1.0f, lockLine);
                    }
                    float dotRadius = c.Kind == RadarTargetKind.Wreck ? 3.0f : 3.6f;
                    DrawDiscImmediate(gfx, p, 5.8f, markerHalo);
                    DrawDiscImmediate(gfx, p, dotRadius, color);
                    if (hasLock)
                    {
                        DrawLockRing(gfx, p, 7.2f, lockEntry!.Progress, fade);
                    }
                    if (selected)
                    {
                        DrawCircleOutlineImmediate(gfx, p, 7.8f, 1.4f, selectedRing, 18);
                    }
                    labelItems.Add((p, rangeMeters, color, selected));
                }

                // ---------------- phase 2: all text last (no raw primitives after this point)
                // Mode button always shows the selected mode (also in passive: the two buttons are independent).
                string modeText;
                if (!runtime.BestHasRadar)
                {
                    modeText = T("GlobalWar/Radar/ModeSphere");
                }
                else
                {
                    modeText = T(runtime.BestMode switch
                    {
                        RadarMode.Hemisphere => "GlobalWar/Radar/ModeHemisphere",
                        RadarMode.Sphere => "GlobalWar/Radar/ModeSphere",
                        _ => "GlobalWar/Radar/ModeCone"
                    });
                }
                string passiveText = observer.BestActive ? T("GlobalWar/Radar/Active") : T("GlobalWar/Radar/Passive");
                DrawCenteredText(gfx, modeText, modeRect, new Color(0.86f, 0.91f, 0.96f, (modeEnabled ? 0.95f : 0.42f) * fade), PanelFontSize);
                DrawCenteredText(gfx, passiveText, passiveRect, new Color(0.86f, 0.91f, 0.96f, (observer.BestActive ? 0.72f : 0.95f) * fade), PanelFontSize);

                // Distance labels: selected first, then nearest contacts; a label that would overlap
                // an already placed label is skipped so a cluster of contacts never turns into mush.
                string kmUnit = T("GlobalWar/Radar/UnitKm");
                float labelHeight = MathF.Max(10f, MeasureText("Ag", PanelFontSize).Y) + 2f;
                Rect labelBounds = Rect.FromEdges(uiScreenRect.Left + 4f, modeRect.Bottom + 4f, uiScreenRect.Right - 4f, uiScreenRect.Bottom - 4f);
                List<Rect> occupied = OccupiedScratch;
                occupied.Clear();
                occupied.Add(modeRect);
                occupied.Add(passiveRect);
                labelItems.Sort((a, b) =>
                {
                    if (a.Selected != b.Selected) return a.Selected ? -1 : 1;
                    return a.Range.CompareTo(b.Range);
                });
                for (int i = 0; i < labelItems.Count; i++)
                {
                    (Vector2 p, float range, Color color, bool selected) = labelItems[i];
                    string dist = RadarView.FormatDistance(range, kmUnit);
                    float tw = MeasureText(dist, PanelFontSize).X + 2f;
                    if (!TryPlaceLabel(labelBounds, tw, labelHeight, p, 6f, occupied, selected, out Vector2 topLeft))
                    {
                        continue;
                    }
                    occupied.Add(Rect.FromEdges(topLeft.X, topLeft.Y, topLeft.X + tw, topLeft.Y + labelHeight));
                    Font.Default.DrawText(gfx, dist, topLeft, color, FadeColor(LabelBackdrop, fade), PanelFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR panel error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void DrawButtonBox(GraphicsManager gfx, Rect rect, bool hovered, bool enabled = true, float fade = 1f)
    {
        Color fill = hovered ? PanelButtonHover : enabled ? PanelButtonFill : new Color(0.08f, 0.11f, 0.16f, 0.48f);
        Color border = hovered ? new Color(0.72f, 0.84f, 0.95f, 0.85f) : enabled ? new Color(0.32f, 0.50f, 0.68f, 0.45f) : new Color(0.32f, 0.40f, 0.50f, 0.25f);
        fill = FadeColor(fill, fade);
        border = FadeColor(border, fade);
        DrawFilledRectImmediate(gfx, rect.Left, rect.Top, rect.Right, rect.Bottom, fill);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Top), new Vector2(rect.Right, rect.Top), 0.8f, border);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Bottom), new Vector2(rect.Right, rect.Bottom), 0.8f, border);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Top), new Vector2(rect.Left, rect.Bottom), 0.8f, border);
        DrawLineImmediate(gfx, new Vector2(rect.Right, rect.Top), new Vector2(rect.Right, rect.Bottom), 0.8f, border);
    }

    private static void DrawSilhouette(GraphicsManager gfx, RadarRuntime runtime, Vector2 center, float maxSize, float fade = 1f)
    {
        Ship? ship = runtime.BestShip;
        if (ship == null || ship.Parts == null || ship.Parts.Count == 0)
        {
            return;
        }
        string key = runtime.BestShipKey;
        long signature = SilhouetteSignature(ship);
        if (!SilhouetteCache.TryGetValue(key, out SilhouetteEntry? entry) || entry == null)
        {
            if (SilhouetteCache.Count > 64) SilhouetteCache.Clear();
            entry = new SilhouetteEntry();
            FillSilhouetteEntry(entry, ship, signature);
            SilhouetteCache[key] = entry;
        }
        else if (entry.Signature != signature)
        {
            // Rebuild in place (reuses the Prepared list) when parts change or the ship turns enough
            // to change the 2-degree heading bucket included in the signature.
            FillSilhouetteEntry(entry, ship, signature);
        }
        List<(float Cx, float Cy, float W, float H)> prepared = entry.Prepared;
        if (prepared.Count == 0) return;
        float delta = entry.Delta;
        float w = MathF.Max(1f, entry.MaxX - entry.MinX);
        float h = MathF.Max(1f, entry.MaxY - entry.MinY);
        float scale = maxSize / MathF.Max(w, h);
        float ox = center.X - (entry.MinX + entry.MaxX) * 0.5f * scale;
        float oy = center.Y - (entry.MinY + entry.MaxY) * 0.5f * scale;
        gfx.SetToMaterial(null);
        Color silhouetteColor = FadeColor(SilhouetteColor, fade);
        for (int i = 0; i < prepared.Count; i++)
        {
            (float pcx, float pcy, float pw, float ph) = prepared[i];
            float px = ox + pcx * scale;
            float py = oy + pcy * scale;
            float hw = pw * scale * 0.5f;
            float hh = ph * scale * 0.5f;
            Quad q = new Quad(Rect.FromEdges(px - hw, py - hh, px + hw, py + hh), delta, silhouetteColor);
            gfx.Draw(in q);
        }
        DrawLineImmediate(gfx, new Vector2(center.X, oy - 4f), new Vector2(center.X, oy - 1f), 1.4f, silhouetteColor);
    }

    private static void FillSilhouetteEntry(SilhouetteEntry entry, Ship ship, long signature)
    {
        entry.Signature = signature;
        entry.Prepared.Clear();
        List<Rect> rects = SilhouetteRectsScratch;
        rects.Clear();
        FillSilhouetteRects(ship, rects);
        if (rects.Count == 0)
        {
            entry.Delta = 0f;
            entry.MinX = entry.MinY = entry.MaxX = entry.MaxY = 0f;
            return;
        }
        // Ship-local cells use the same Y-down frame as the UI; the nose points at FlightDirection.
        // Rotate the blueprint so the nose points up on the panel (rebuilt when the heading bucket
        // in the signature changes, see SilhouetteSignature).
        float flight = ReadFlightDirection(ship);
        float delta = -(MathF.PI / 2f) - flight;
        entry.Delta = delta;
        float cos = MathF.Cos(delta);
        float sin = MathF.Sin(delta);
        float absCos = MathF.Abs(cos);
        float absSin = MathF.Abs(sin);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        List<(float Cx, float Cy, float W, float H)> prepared = entry.Prepared;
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
        entry.MinX = minX;
        entry.MinY = minY;
        entry.MaxX = maxX;
        entry.MaxY = maxY;
    }

    /// <summary>Ship heading in radians normalized to [0, 2*PI); non-finite values fall back to "up".</summary>
    private static float ReadFlightDirection(Ship ship)
    {
        float flight;
        try
        {
            flight = (float)ship.FlightDirection;
        }
        catch
        {
            flight = -(MathF.PI / 2f);
        }
        if (!float.IsFinite(flight))
        {
            flight = -(MathF.PI / 2f);
        }
        const float twoPi = MathF.PI * 2f;
        flight -= twoPi * MathF.Floor(flight / twoPi);
        return flight;
    }

    private static long SilhouetteSignature(Ship ship)
    {
        long hash = 17;
        try
        {
            // Heading is part of the signature (2-degree buckets over the normalized [0, 2*PI) angle):
            // the cached silhouette is rotated by FlightDirection, so a turning ship must rebuild it
            // (reused Prepared list, no alloc).
            float flight = ReadFlightDirection(ship);
            hash = hash * 31 + (long)MathF.Round(flight * 28.64789f);
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                Part part = ship.Parts[i];
                if (part == null) continue;
                IntRect r = part.Rect;
                hash = hash * 31 + r.X;
                hash = hash * 31 + r.Y;
                hash = hash * 31 + r.Width;
                hash = hash * 31 + r.Height;
                hash = hash * 31 + (part.IsDestroyed ? 1 : 0);
            }
        }
        catch
        {
            return 0;
        }
        return hash;
    }

    private static void FillSilhouetteRects(Ship ship, List<Rect> rects)
    {
        try
        {
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                Part part = ship.Parts[i];
                if (part == null || part.IsDestroyed) continue;
                IntRect r = part.Rect;
                if (r.Width <= 0 || r.Height <= 0) continue;
                rects.Add(new Rect(r.X, r.Y, r.Width, r.Height));
            }
        }
        catch
        {
            // Keep whatever was collected so far (same behavior as the old list-returning helper).
        }
    }

    // ---------------------------------------------------------------- overlay

    private static void DrawOverlay(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale, GameRoot game, RadarRuntime runtime)
    {
        if (!runtime.Enabled || runtime.Observer == null || !runtime.Observer.HasBestShip || runtime.BestShip == null || game.Sim == null || !ShouldShowRadar(game, runtime))
        {
            return;
        }
        try
        {
            SimRoot sim = game.Sim;
            RadarObserver observer = runtime.Observer;
            RadarTuning tuning = runtime.Tuning;
            double time = SimTime(game);
            WorldVector2 ownWorld = LiveOwnPosition(runtime, observer);

            // RWR in the vanilla minimap is always shown, independent of camera zoom. Must be drawn
            // before any text in this widget pass (Font.DrawText breaks later raw quads).
            if (game.Gui != null && game.Gui.Minimap != null && game.Gui.Minimap.SelfActive && game.Gui.Minimap.RenderSettings.ColorScale.A > 0.01f)
            {
                DrawMinimapRwr(gfx, game.Gui.Minimap, observer, tuning, time, ownWorld);
            }

            // Owner 27.12.2026 14:15: contact dots, labels and the card stay visible at any zoom; the FOV
            // sector/circle and the moving sweep line fade out only by zoom (FovFade, no panAway).
            float viewWidth = ViewWidthMeters(game);
            float cameraDistance = CameraToOwnShipDistance(game, runtime, observer);
            float fade = RadarView.OverlayFade(viewWidth, cameraDistance, tuning, out float panAway);
            float fovFade = RadarView.FovFade(viewWidth, tuning);
            using (gfx.PushClipperIntersect(pixelRect))
            {
                gfx.SetToMaterial(null);
                if (!TryWorldToUi(game, ownWorld.X, ownWorld.Y, out Vector2 shipUi))
                {
                    return;
                }
                float displayRange = RadarView.DisplayRangeMeters(observer, tuning);
                float radiusUi = WorldLengthToUi(game, ownWorld.X, ownWorld.Y, displayRange);
                if (radiusUi < 4f) return;

                // ---------------- collect contacts / selected card before raw drawing
                List<RadarContact> contacts = VisibleScratch;
                FillVisibleContacts(observer, contacts, ownWorld, tuning, time);
                List<ContactDraw> items = ItemsScratch;
                items.Clear();
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    // 017: BearingOnly contacts are drawn as edge arcs, never as dots or clickable targets.
                    if (!RadarView.IsClickable(c))
                    {
                        continue;
                    }
                    if (!TryGetContactPos(game, runtime, observer, c, tuning, time, out Vector2 pos, out bool onScreen))
                    {
                        continue;
                    }
                    items.Add(new ContactDraw(c, pos, onScreen, false));
                }
                RadarContact? selected = FindSelected(contacts, runtime.SelectedContactKey);
                Vector2 selectedPos = Vector2.Zero;
                bool selectedOk = false;
                bool showCard = false;
                CardModel? card = null;
                Rect cardRect = default;
                Color selectedColor = WhiteColor;
                if (selected != null
                    && TryGetContactPos(game, runtime, observer, selected, tuning, time, out selectedPos, out _)
                    && TryBuildCard(selected, observer, tuning, ownWorld, time, out card, out selectedColor) && card != null)
                {
                    Rect view = ViewUiRect(game);
                    cardRect = PlaceCard(selectedPos, view, card.Width, card.Height);
                    selectedOk = true;
                    showCard = true;
                }

                Vector2 mouse = game.Gui != null ? game.Gui.UIMouseLocation : new Vector2(-10000f, -10000f);
                string? hoveredKey = FindHoveredKey(items, mouse);
                Rect viewRect = ViewUiRect(game);

                // ---------------- phase 1: raw geometry
                bool radarActive = observer.BestActive;
                float alpha = Math.Clamp(tuning.OverlayAlpha, 0.05f, 0.5f) * fovFade;
                if (!radarActive) alpha *= PassiveFovAlphaFactor;
                Color fovColor = new Color(0.92f, 0.95f, 0.98f, alpha);
                RadarMode mode = observer.BestMode;
                // 017 (R12): FOV walls and the sweep use the live ship heading (smooth at 60 fps, same
                // frame as the panel); the sweep angle itself is evaluated from the Core formulas at
                // the current logical time.
                float headingDeg = RadarGeometry.NormalizeDegrees(LiveOwnHeadingRadians(runtime, observer) * (180f / MathF.PI));
                if (fovFade > 0.01f)
                {
                    DrawFov(gfx, game, ownWorld, mode, headingDeg, radiusUi, fovColor, observer, radarActive, time, tuning);
                }

                // RWR arcs around the ship (white/yellow/red, enemy radars only, fade with overlay).
                DrawRwrAround(gfx, shipUi, observer, tuning, time, fade, 0f, 0f);

                // 017: bearing-only contacts = non-clickable arcs on the radar range boundary (like RWR),
                // no dot, no line to the ship, no label. Off-screen boundary arcs are simply not drawn in
                // the overlay (the panel always shows them).
                for (int i = 0; i < contacts.Count; i++)
                {
                    RadarContact c = contacts[i];
                    if (!RadarView.IsEdgeOnly(c)) continue;
                    float cAlpha = MathF.Max(0.55f, RadarView.ContactAlpha(c, tuning));
                    Color arcColor = ColorForContact(c, cAlpha);
                    float arcBearing = c.BearingDegrees;
                    if (mode != RadarMode.Sphere)
                    {
                        // The overlay draws a sector, not a full circle: keep the arc on the sector's outer
                        // edge (clamped to [heading-half+arcHalf, heading+half-arcHalf]) even when the target
                        // drifted out of the sector while the track is decaying.
                        float half = RadarGeometry.HalfWidthDegrees(mode);
                        float rel = RadarGeometry.AngleDiffDegrees(arcBearing, headingDeg);
                        float clamp = MathF.Max(0f, half - EdgeArcHalfDegrees);
                        rel = Math.Clamp(rel, -clamp, clamp);
                        arcBearing = RadarGeometry.NormalizeDegrees(headingDeg + rel);
                    }
                    DrawWorldBoundaryArc(gfx, game, ownWorld, arcBearing, EdgeArcHalfDegrees, displayRange, 1.5f, arcColor, viewRect);
                }

                bool labels = RadarView.OverlayLabelsVisible(viewWidth, displayRange, tuning, panAway);
                string kmUnit = T("GlobalWar/Radar/UnitKm");
                string mpsUnit = T("GlobalWar/Radar/UnitMps");

                for (int i = 0; i < items.Count; i++)
                {
                    ContactDraw item = items[i];
                    RadarContact c = item.Contact;
                    float cAlpha = MathF.Max(0.55f, RadarView.ContactAlpha(c, tuning));
                    Color color = ColorForContact(c, cAlpha);
                    bool isSelected = selectedOk && selected != null && c.TargetKey == selected.TargetKey;
                    bool isHovered = hoveredKey != null && c.TargetKey == hoveredKey;
                    bool hasLock = RadarView.TryGetLock(observer, c.TargetKey, out RadarLock? lockEntry) && lockEntry != null;
                    if (hasLock)
                    {
                        // 017: line from the ship to the target ONLY for a player lock; owner 29.12.2026:
                        // while Locking the line blinks (same logical-time pattern as the RWR locking arc).
                        float lineAlpha = MathF.Max(tuning.BearingLineAlpha, 0.5f);
                        if (!lockEntry!.Locked)
                        {
                            float s = MathF.Sin((float)(time * Math.PI * 2.0));
                            lineAlpha *= 0.35f + 0.65f * s * s;
                        }
                        Color lineColor = ColorForContact(c, lineAlpha);
                        DrawLineImmediate(gfx, shipUi, item.Pos, 1.0f, lineColor);
                    }
                    // Tracked contacts are a plain coloured dot with a dark halo.
                    float dotRadius = c.Kind == RadarTargetKind.Wreck ? 3.2f : 4.3f;
                    DrawDiscImmediate(gfx, item.Pos, 6.6f, MarkerHalo);
                    DrawDiscImmediate(gfx, item.Pos, dotRadius, color);
                    if (!item.OnScreen)
                    {
                        DrawEdgeChevron(gfx, item.Pos, shipUi, color);
                    }
                    if (hasLock)
                    {
                        DrawLockRing(gfx, item.Pos, 9.5f, lockEntry!.Progress, 1f);
                    }
                    if (isSelected)
                    {
                        DrawCircleOutlineImmediate(gfx, item.Pos, 10.5f, 1.5f, SelectedRing, 20);
                    }
                    else if (isHovered)
                    {
                        DrawCircleOutlineImmediate(gfx, item.Pos, 8.5f, 1.2f, HoverRing, 18);
                    }
                }

                if (showCard && card != null)
                {
                    DrawCardRaw(gfx, card, cardRect, selectedPos);
                }

                // ---------------- phase 2: all text last
                float lineH = MathF.Max(14f, MeasureText("Ag", OverlayFontSize).Y);
                if (labels)
                {
                    // Greedy declutter: hovered first, then nearest contacts; a label that would overlap
                    // the card or an already placed label is moved to another side or skipped.
                    Rect labelBounds = Rect.FromEdges(viewRect.Left + 6f, viewRect.Top + 62f, viewRect.Right - 6f, viewRect.Bottom - 6f);
                    List<Rect> occupied = OccupiedScratch;
                    occupied.Clear();
                    if (showCard && card != null)
                    {
                        occupied.Add(cardRect);
                    }
                    List<int> order = OrderScratch;
                    order.Clear();
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (showCard && selectedOk && selected != null && items[i].Contact.TargetKey == selected.TargetKey)
                        {
                            continue;
                        }
                        order.Add(i);
                    }
                    order.Sort((a, b) =>
                    {
                        bool ha = hoveredKey != null && items[a].Contact.TargetKey == hoveredKey;
                        bool hb = hoveredKey != null && items[b].Contact.TargetKey == hoveredKey;
                        if (ha != hb) return ha ? -1 : 1;
                        if (items[a].OnScreen != items[b].OnScreen) return items[a].OnScreen ? -1 : 1;
                        float ra = LiveContactRange(ownWorld, items[a].Contact, items[a].Contact.RangeMeters, tuning, time);
                        float rb = LiveContactRange(ownWorld, items[b].Contact, items[b].Contact.RangeMeters, tuning, time);
                        return ra.CompareTo(rb);
                    });
                    for (int k = 0; k < order.Count; k++)
                    {
                        ContactDraw item = items[order[k]];
                        RadarContact c = item.Contact;
                        bool hovered = hoveredKey != null && c.TargetKey == hoveredKey;
                        float cAlpha = MathF.Max(0.55f, RadarView.ContactAlpha(c, tuning));
                        Color color = ColorForContact(c, cAlpha);
                        float liveRange = LiveContactRange(ownWorld, c, c.RangeMeters, tuning, time);
                        string dist = RadarView.FormatDistance(liveRange, kmUnit);
                        // Owner 27.12.2026 14:15: quick info shows the speed value only (no "скорость:" prefix),
                        // and hides the speed row entirely below 10 m/s.
                        bool showSpeed = RadarView.ShowSpeedLabel(c.SpeedMetersPerSecond, tuning);
                        string speed = RadarView.FormatSpeed(c.SpeedMetersPerSecond, mpsUnit);
                        float labelW = MathF.Max(MeasureText(dist, OverlayFontSize).X, showSpeed ? MeasureText(speed, OverlayFontSize).X : 0f) + 2f;
                        float labelH = lineH * (showSpeed ? 2f : 1f) + 2f;
                        if (!TryPlaceLabel(labelBounds, labelW, labelH, item.Pos, 9f, occupied, hovered, out Vector2 topLeft))
                        {
                            continue;
                        }
                        occupied.Add(Rect.FromEdges(topLeft.X, topLeft.Y, topLeft.X + labelW, topLeft.Y + labelH));
                        Font.Default.DrawText(gfx, dist, topLeft, color, LabelBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                        if (showSpeed)
                        {
                            Font.Default.DrawText(gfx, speed, new Vector2(topLeft.X, topLeft.Y + lineH), color, LabelBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
                        }
                    }
                }

                if (showCard && card != null)
                {
                    DrawCardText(gfx, card, cardRect, selectedColor);
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR overlay error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string? FindHoveredKey(List<ContactDraw> items, Vector2 mouse)
    {
        string? hovered = null;
        float bestDistSq = ContactHitRadius * ContactHitRadius;
        for (int i = 0; i < items.Count; i++)
        {
            if (!RadarView.IsClickable(items[i].Contact)) continue;
            Vector2 pos = items[i].Pos;
            float dx = pos.X - mouse.X;
            float dy = pos.Y - mouse.Y;
            float d = dx * dx + dy * dy;
            if (d <= bestDistSq)
            {
                bestDistSq = d;
                hovered = items[i].Contact.TargetKey;
            }
        }
        return hovered;
    }

    private static void DrawFov(GraphicsManager gfx, GameRoot game, WorldVector2 ownWorld, RadarMode mode, float headingDeg, float radiusUi, Color color, RadarObserver observer, bool radarActive, double time, RadarTuning tuning)
    {
        Vector2 shipUi = Vector2.Zero;
        if (!TryWorldToUi(game, ownWorld.X, ownWorld.Y, out shipUi))
        {
            return;
        }
        float half = RadarGeometry.HalfWidthDegrees(mode);
        if (mode == RadarMode.Sphere)
        {
            DrawCircleOutlineImmediate(gfx, shipUi, radiusUi, OverlayLineWidth, color, 96);
        }
        else
        {
            DrawSector(gfx, game, ownWorld, headingDeg - half, headingDeg + half, radiusUi, OverlayLineWidth, color);
        }
        // Passive radar (switched off) does not sweep: no moving beam (owner 27.12.2026 12:20).
        if (!radarActive)
        {
            return;
        }
        // 017 (R12): same sweep formulas as the Core, evaluated at the current logical time from the
        // live heading passed in (matches the FOV sector; equal to observer.SweepDegrees at LastStepTime;
        // fallback to the stored value when time/tuning is not usable).
        float headingRad = headingDeg * (MathF.PI / 180f);
        float sweepDeg = double.IsFinite(time) && tuning != null
            ? RadarSystem.SweepDegreesFor(headingRad, mode, time, tuning)
            : observer.SweepDegrees;
        DrawWorldRay(gfx, game, ownWorld, sweepDeg, radiusUi, 1.1f, new Color(color.R, color.G, color.B, Math.Min(0.55f, color.A * 2.4f)));
    }

    /// <summary>017: arc on the radar range boundary in the given world bearing (bearing-only contact).</summary>
    private static void DrawWorldBoundaryArc(GraphicsManager gfx, GameRoot game, WorldVector2 center, float bearingDeg, float halfSpanDeg, float rangeMeters, float thickness, Color color, Rect viewRect)
    {
        if (rangeMeters <= 0f || !float.IsFinite(rangeMeters)) return;
        // Skip when the boundary point is off-screen: no chevron for bearing-only (panel still shows it).
        float bRad = bearingDeg * (MathF.PI / 180f);
        WorldVector2 mid = new WorldVector2(center.X + MathF.Cos(bRad) * rangeMeters, center.Y + MathF.Sin(bRad) * rangeMeters);
        if (!TryWorldToUi(game, mid.X, mid.Y, out Vector2 midUi)) return;
        if (midUi.X < viewRect.Left || midUi.X > viewRect.Right || midUi.Y < viewRect.Top || midUi.Y > viewRect.Bottom) return;
        const int steps = 8;
        Vector2 prev = Vector2.Zero;
        bool hasPrev = false;
        for (int i = 0; i <= steps; i++)
        {
            float a = (bearingDeg - halfSpanDeg + (2f * halfSpanDeg) * i / steps) * (MathF.PI / 180f);
            WorldVector2 world = new WorldVector2(center.X + MathF.Cos(a) * rangeMeters, center.Y + MathF.Sin(a) * rangeMeters);
            if (!TryWorldToUi(game, world.X, world.Y, out Vector2 ui))
            {
                hasPrev = false;
                continue;
            }
            // 018 (F03): never connect a segment across a clipped point or draw outside the view rect.
            if (ui.X < viewRect.Left || ui.X > viewRect.Right || ui.Y < viewRect.Top || ui.Y > viewRect.Bottom)
            {
                hasPrev = false;
                continue;
            }
            if (hasPrev)
            {
                DrawLineImmediate(gfx, prev, ui, thickness, color);
            }
            prev = ui;
            hasPrev = true;
        }
    }

    /// <summary>017: lock progress ring (arc from the top over Progress*360 deg; full circle when Locked).</summary>
    private static void DrawLockRing(GraphicsManager gfx, Vector2 center, float radiusPx, float progress, float fade)
    {
        float p = float.IsFinite(progress) ? Math.Clamp(progress, 0f, 1f) : 0f;
        Color color = FadeColor(LockColor, float.IsFinite(fade) ? Math.Clamp(fade, 0f, 1f) : 1f);
        if (p >= 1f)
        {
            DrawCircleOutlineImmediate(gfx, center, radiusPx, 1.4f, color, 20);
            return;
        }
        const float start = -MathF.PI / 2f;
        DrawArc(gfx, center, radiusPx, start, start + MathF.PI * 2f * p, 1.4f, color);
    }

    private static void DrawSector(GraphicsManager gfx, GameRoot game, WorldVector2 center, float startDeg, float endDeg, float radiusUi, float thickness, Color color)
    {
        if (!TryWorldToUi(game, center.X, center.Y, out Vector2 shipUi))
        {
            return;
        }
        float range = RangeFromUi(game, center, radiusUi);
        const int steps = 28;
        Vector2 prev = Vector2.Zero;
        bool hasPrev = false;
        for (int i = 0; i <= steps; i++)
        {
            float a = (startDeg + (endDeg - startDeg) * i / steps) * (MathF.PI / 180f);
            WorldVector2 world = new WorldVector2(center.X + MathF.Cos(a) * range, center.Y + MathF.Sin(a) * range);
            if (!TryWorldToUi(game, world.X, world.Y, out Vector2 ui)) continue;
            if (hasPrev)
            {
                DrawLineImmediate(gfx, prev, ui, thickness, color);
            }
            prev = ui;
            hasPrev = true;
        }
        Vector2 e1 = new Vector2(center.X + MathF.Cos(startDeg * MathF.PI / 180f) * range, center.Y + MathF.Sin(startDeg * MathF.PI / 180f) * range);
        Vector2 e2 = new Vector2(center.X + MathF.Cos(endDeg * MathF.PI / 180f) * range, center.Y + MathF.Sin(endDeg * MathF.PI / 180f) * range);
        if (TryWorldToUi(game, e1.X, e1.Y, out Vector2 ui1)) DrawLineImmediate(gfx, shipUi, ui1, thickness, color);
        if (TryWorldToUi(game, e2.X, e2.Y, out Vector2 ui2)) DrawLineImmediate(gfx, shipUi, ui2, thickness, color);
    }

    private static float RangeFromUi(GameRoot game, WorldVector2 center, float radiusUi)
    {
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

    private static void DrawMinimapRwr(GraphicsManager gfx, Minimap minimap, RadarObserver observer, RadarTuning tuning, double time, WorldVector2 ownPos)
    {
        if (observer.Rwr.Count == 0) return;
        Rect mm = minimap.ScreenRect;
        try
        {
            Rect inner = minimap.Children?.RectProvider?.ScreenRect ?? mm;
            if (inner.Width > 10f && inner.Height > 10f) mm = inner;
        }
        catch
        {
            // Keep outer minimap rect as fallback.
        }
        if (mm.Width <= 10f || mm.Height <= 10f) return;
        gfx.SetToMaterial(null);
        float rotation = 0f;
        Vector2 center = new Vector2(mm.X + mm.Width * 0.5f, mm.Y + mm.Height * 0.5f);
        try
        {
            if (MinimapWorldRectField != null && MinimapWorldRectField.GetValue(minimap) is RotRect wr)
            {
                rotation = (float)wr.Rotation;
                Vector2 ship = new Vector2(ownPos.X, ownPos.Y);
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
        float margin = radius;
        center = new Vector2(
            Math.Clamp(center.X, mm.X + margin, MathF.Max(mm.X + margin, mm.Right - margin)),
            Math.Clamp(center.Y, mm.Y + margin, MathF.Max(mm.Y + margin, mm.Bottom - margin)));
        // T41: minimap RWR follows the minimap's own fade (ColorScale.A) instead of a hard-coded 1.
        float mmFade = float.IsFinite(minimap.RenderSettings.ColorScale.A) ? Math.Clamp(minimap.RenderSettings.ColorScale.A, 0f, 1f) : 1f;
        if (mmFade <= 0.01f)
        {
            return;
        }
        DrawRwrAround(gfx, center, observer, tuning, time, mmFade, radius, -rotation * (180f / MathF.PI));
    }

    private static readonly System.Reflection.FieldInfo? MinimapWorldRectField =
        typeof(Minimap).GetField("_minimapWorldRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    private static void DrawRwrAround(GraphicsManager gfx, Vector2 center, RadarObserver observer, RadarTuning tuning, double time, float fade, float radiusOverride = 0f, float bearingOffsetDeg = 0f)
    {
        if (observer.Rwr.Count == 0) return;
        bool minimap = radiusOverride > 0f;
        float radius = minimap ? radiusOverride : 78f;
        float minAlpha = Math.Clamp(tuning.RwrMinAlpha, 0.2f, 1f);
        for (int i = 0; i < observer.Rwr.Count; i++)
        {
            RadarRwrBurst b = observer.Rwr[i];
            float blink = 1f;
            if (b.State == RwrState.Locking)
            {
                // 2 Hz smooth blink (period 0.5 s), driven by logical time: freezes on pause.
                float s = MathF.Sin((float)(time * Math.PI * 2.0));
                blink = 0.55f + 0.45f * s * s;
            }
            float alpha = Math.Clamp(minAlpha * blink * fade, 0f, 1f);
            if (!(alpha > 0.01f)) continue;
            Color color = ColorForRwr(b.State, alpha);
            float bRad = (b.BearingDegrees + bearingOffsetDeg) * (MathF.PI / 180f);
            // Owner 27.12.2026 14:15: farther emitters draw farther from the ship on the circle (fixed scale,
            // no exact distance shown). Factor maps to 0.35..0.88 of the base radius so the thinner second
            // arc always fits inside the radius (no clamp collapse on the minimap for far sources).
            float factor = RadarView.RwrArcFactor(b.SourceRangeMeters, tuning.RwrArcFullRangeMeters);
            float scale = 0.35f + 0.53f * Math.Clamp((factor - 0.35f) / 0.65f, 0f, 1f);
            float r = MathF.Max(MathF.Min(3f, radius), radius * scale);
            float r2 = MathF.Min(radius, r + MathF.Max(2f, radius * 0.12f));
            DrawArc(gfx, center, r, bRad - 12f * MathF.PI / 180f, bRad + 12f * MathF.PI / 180f, 1.8f, color);
            DrawArc(gfx, center, r2, bRad - 8f * MathF.PI / 180f, bRad + 8f * MathF.PI / 180f, 1.2f, color);
        }
    }

    private static void DrawArc(GraphicsManager gfx, Vector2 center, float radius, float startRad, float endRad, float thickness, Color color)
    {
        const int steps = 10;
        Vector2 prev = new Vector2(center.X + MathF.Cos(startRad) * radius, center.Y + MathF.Sin(startRad) * radius);
        for (int i = 1; i <= steps; i++)
        {
            float a = startRad + (endRad - startRad) * i / steps;
            Vector2 next = new Vector2(center.X + MathF.Cos(a) * radius, center.Y + MathF.Sin(a) * radius);
            DrawLineImmediate(gfx, prev, next, thickness, color);
            prev = next;
        }
    }

    private static WorldVector2 LiveOwnPosition(RadarRuntime runtime, RadarObserver observer)
    {
        try
        {
            Ship? ship = runtime.BestShip;
            if (ship != null)
            {
                Vector2 c = ship.DetWorldCenter;
                return new WorldVector2(c.X, c.Y);
            }
        }
        catch
        {
            // Fallback to the last observer copy.
        }
        return observer.BestPosition;
    }

    private static float LiveOwnHeadingRadians(RadarRuntime runtime, RadarObserver observer)
    {
        try
        {
            Ship? ship = runtime.BestShip;
            if (ship != null) return (float)ship.DetWorldFlightDirection;
        }
        catch
        {
            // Fallback to the last observer copy.
        }
        return observer.BestHeadingRadians;
    }

    private static bool TryGetContactPos(GameRoot game, RadarRuntime runtime, RadarObserver observer, RadarContact contact, RadarTuning tuning, double time, out Vector2 ui, out bool onScreen)
    {
        ui = Vector2.Zero;
        onScreen = false;
        if (observer == null || !observer.HasBestShip) return false;
        // 017: only tracked contacts have a world position; BearingOnly is an edge arc (see DrawWorldBoundaryArc).
        if (contact.State != ContactState.Tracked) return false;
        WorldVector2 ownWorld = LiveOwnPosition(runtime, observer);
        float wx;
        float wy;
        if (RadarView.ContactWorldPosition(contact, time, tuning, out wx, out wy))
        {
            // Tracked contact stays at its fixed estimated point in space (dead-reckoned snapshot).
        }
        else
        {
            // Tracked before the first snapshot: fall back to the polar values from own ship.
            float rad = contact.BearingDegrees * (MathF.PI / 180f);
            float range = contact.RangeMeters > 1f && float.IsFinite(contact.RangeMeters) ? contact.RangeMeters : RadarView.DisplayRangeMeters(observer, tuning);
            wx = ownWorld.X + MathF.Cos(rad) * range;
            wy = ownWorld.Y + MathF.Sin(rad) * range;
        }
        if (!TryWorldToUi(game, wx, wy, out Vector2 raw)) return false;
        Rect view = ViewUiRect(game);
        const float sideMargin = 24f;
        const float topMargin = 58f;
        float x = Math.Clamp(raw.X, view.Left + sideMargin, MathF.Max(view.Left + sideMargin, view.Right - sideMargin));
        float y = Math.Clamp(raw.Y, view.Top + topMargin, MathF.Max(view.Top + topMargin, view.Bottom - sideMargin));
        onScreen = MathF.Abs(raw.X - x) < 0.5f && MathF.Abs(raw.Y - y) < 0.5f;
        ui = new Vector2(x, y);
        return true;
    }

    // ---------------------------------------------------------------- contact card

    private static bool TryBuildCard(RadarContact contact, RadarObserver observer, RadarTuning tuning, WorldVector2 ownWorld, double time, out CardModel? model, out Color titleColor)
    {
        model = null;
        titleColor = WhiteColor;
        try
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
            if (string.IsNullOrEmpty(title)) title = T("GlobalWar/Radar/TitleUnknown");
            bool wreck = contact.Kind == RadarTargetKind.Wreck;
            titleColor = ColorForContact(contact, 1f);
            string kmUnit = T("GlobalWar/Radar/UnitKm");
            string mpsUnit = T("GlobalWar/Radar/UnitMps");
            var rows = new List<(string Label, string Value)>();
            float liveRange = LiveContactRange(ownWorld, contact, contact.RangeMeters, tuning, time);
            rows.Add((T("GlobalWar/Radar/Distance"), RadarView.FormatDistance(liveRange, kmUnit)));
            rows.Add((T("GlobalWar/Radar/Speed"), RadarView.FormatSpeed(contact.SpeedMetersPerSecond, mpsUnit)));
            if (wreck)
            {
                string wreckCls = LocalizedClassLabel("Wreck");
                if (contact.PartCountEstimate > 0)
                {
                    wreckCls = wreckCls + " (" + contact.PartCountEstimate.ToString(CultureInfo.InvariantCulture) + ")";
                }
                rows.Add((T("GlobalWar/Radar/Class"), wreckCls));
            }
            else
            {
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
                    string cls = LocalizedClassLabel(contact.ClassLabel);
                    if (contact.PartCountEstimate > 0)
                    {
                        cls = cls + " (" + contact.PartCountEstimate.ToString(CultureInfo.InvariantCulture) + ")";
                    }
                    rows.Add((T("GlobalWar/Radar/Class"), cls));
                }
            }
            rows.Add((T("GlobalWar/Radar/Status"), contact.State == ContactState.Tracked ? T("GlobalWar/Radar/StatusTracked") : T("GlobalWar/Radar/StatusBearing")));
            RadarLock? lockEntry = null;
            RadarView.TryGetLock(observer, contact.TargetKey, out lockEntry);
            bool canLock = RadarView.CanLock(contact);
            bool hasLock = lockEntry != null;
            if (hasLock && lockEntry != null)
            {
                int pct = (int)MathF.Round(Math.Clamp(lockEntry.Progress, 0f, 1f) * 100f);
                string lockValue = lockEntry.Locked ? T("GlobalWar/Radar/LockLocked") : FormatLocalized("GlobalWar/Radar/LockLocking", pct);
                rows.Add((T("GlobalWar/Radar/Lock"), lockValue));
            }
            if (rows.Count > 6) rows.RemoveRange(6, rows.Count - 6);

            const float pad = 12f;
            const float colGap = 14f;
            float titleW = MeasureText(title, (int)TitleFontSize).X;
            float maxLabelW = 0f;
            float maxValueW = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                maxLabelW = MathF.Max(maxLabelW, MeasureText(rows[i].Label, OverlayFontSize).X);
                maxValueW = MathF.Max(maxValueW, MeasureText(rows[i].Value, OverlayFontSize).X);
            }
            float contentW = MathF.Max(titleW, maxLabelW + colGap + maxValueW);
            float width = Math.Clamp(contentW + pad * 2f, 210f, 270f);
            float maxContent = width - pad * 2f;
            // Truncate long title/values with '...' so nothing overflows the card border.
            if (MeasureText(title, (int)TitleFontSize).X > maxContent)
            {
                title = Ellipsize(title, maxContent, (int)TitleFontSize);
            }
            float valueBudget = MathF.Max(40f, maxContent - maxLabelW - colGap);
            for (int i = 0; i < rows.Count; i++)
            {
                if (MeasureText(rows[i].Value, OverlayFontSize).X > valueBudget)
                {
                    rows[i] = (rows[i].Label, Ellipsize(rows[i].Value, valueBudget, OverlayFontSize));
                }
            }
            float titleH = MathF.Max(16f, MeasureText("Ag", (int)TitleFontSize).Y);
            float lineH = MathF.Max(16f, MeasureText("Ag", OverlayFontSize).Y);
            // A lock needs an active radar with at least one radar block (cabin/passive locks are rejected
            // by TryTogglePlayerLock): do not offer a button that would silently fail.
            bool canLockNow = canLock && observer.BestActive && observer.BestRadarBlocks > 0;
            bool showButton = canLockNow || hasLock;
            float rowsBottom = 10f + titleH + 5f + rows.Count * lineH;
            float height = rowsBottom + (showButton ? 32f : 9f);
            Rect buttonRect = default;
            string buttonLabel = "";
            if (showButton)
            {
                buttonLabel = hasLock ? T("GlobalWar/Radar/UnlockAction") : T("GlobalWar/Radar/LockAction");
                float buttonW = Math.Clamp(MeasureText(buttonLabel, OverlayFontSize).X + 24f, 88f, width - 24f);
                buttonRect = Rect.FromEdges(12f, rowsBottom + 4f, 12f + buttonW, rowsBottom + 4f + 20f);
            }
            model = new CardModel
            {
                Title = title,
                Rows = rows,
                Width = width,
                Height = height,
                ButtonVisible = showButton,
                ButtonRect = buttonRect,
                ButtonLabel = buttonLabel
            };
            return true;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("RADAR card error: " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    /// <summary>Strategic records carry "Role/Class" (e.g. "Combat/Large"); translate it for the card.</summary>
    private static string LocalizedClassLabel(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "-";
        switch (raw)
        {
            case "Ship": return T("GlobalWar/Radar/ClassShip");
            case "Wreck": return T("GlobalWar/Radar/ClassWreck");
            case "Station": return T("GlobalWar/Radar/TitleStation");
            case "Tower": return T("GlobalWar/Radar/TitleTower");
            case "Large": return T("GlobalWar/Radar/KindLarge");
            case "Medium": return T("GlobalWar/Radar/KindMedium");
            case "Small": return T("GlobalWar/Radar/KindSmall");
            case "Pirate": return T("GlobalWar/Radar/KindPirate");
            case "Trade": return T("GlobalWar/Radar/KindTrade");
            case "Mining": return T("GlobalWar/Radar/KindMining");
        }
        int slash = raw.IndexOf('/');
        if (slash <= 0 || slash >= raw.Length - 1) return raw;
        string role = raw.Substring(0, slash);
        string cls = raw.Substring(slash + 1);
        string roleText = role switch
        {
            "Combat" => T("GlobalWar/Radar/RoleCombat"),
            "Escort" => T("GlobalWar/Radar/RoleEscort"),
            "Transport" => T("GlobalWar/Radar/RoleTransport"),
            "Miner" => T("GlobalWar/Radar/RoleMiner"),
            _ => role
        };
        string classText = cls switch
        {
            "Small" => T("GlobalWar/Radar/ClassSmall"),
            "Medium" => T("GlobalWar/Radar/ClassMedium"),
            "Large" => T("GlobalWar/Radar/ClassLarge"),
            "Civilian" => T("GlobalWar/Radar/ClassCivilian"),
            _ => cls
        };
        return roleText + " " + classText;
    }

    private static Rect PlaceCard(Vector2 anchor, Rect view, float width, float height)
    {
        const float gap = 16f;
        float x = anchor.X + gap;
        float y = anchor.Y - height * 0.5f;
        if (x + width > view.Right - 8f) x = anchor.X - gap - width;
        if (x < view.Left + 8f) x = view.Left + 8f;
        if (x + width > view.Right - 8f) x = MathF.Max(view.Left + 8f, view.Right - 8f - width);
        float minY = view.Top + 58f;
        float maxY = MathF.Max(minY, view.Bottom - 8f - height);
        if (y + height > view.Bottom - 8f) y = view.Bottom - 8f - height;
        y = Math.Clamp(y, minY, maxY);
        return Rect.FromEdges(x, y, x + width, y + height);
    }

    private static void DrawCardRaw(GraphicsManager gfx, CardModel card, Rect rect, Vector2 anchor)
    {
        // Leader line from the contact to the nearest point on the card edge.
        float cx = Math.Clamp(anchor.X, rect.Left, rect.Right);
        float cy = Math.Clamp(anchor.Y, rect.Top, rect.Bottom);
        if (MathF.Abs(cx - anchor.X) > 0.5f || MathF.Abs(cy - anchor.Y) > 0.5f)
        {
            DrawLineImmediate(gfx, anchor, new Vector2(cx, cy), 1.0f, new Color(CardBorder.R, CardBorder.G, CardBorder.B, 0.55f));
        }
        DrawFilledRectImmediate(gfx, rect.Left, rect.Top, rect.Right, rect.Bottom, CardFill);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Top), new Vector2(rect.Right, rect.Top), 1.0f, CardBorder);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Bottom), new Vector2(rect.Right, rect.Bottom), 1.0f, CardBorder);
        DrawLineImmediate(gfx, new Vector2(rect.Left, rect.Top), new Vector2(rect.Left, rect.Bottom), 1.0f, CardBorder);
        DrawLineImmediate(gfx, new Vector2(rect.Right, rect.Top), new Vector2(rect.Right, rect.Bottom), 1.0f, CardBorder);
        if (card.ButtonVisible)
        {
            Rect br = CardButtonUi(card, rect);
            DrawFilledRectImmediate(gfx, br.Left, br.Top, br.Right, br.Bottom, PanelButtonFill);
            DrawLineImmediate(gfx, new Vector2(br.Left, br.Top), new Vector2(br.Right, br.Top), 1.0f, CardBorder);
            DrawLineImmediate(gfx, new Vector2(br.Left, br.Bottom), new Vector2(br.Right, br.Bottom), 1.0f, CardBorder);
            DrawLineImmediate(gfx, new Vector2(br.Left, br.Top), new Vector2(br.Left, br.Bottom), 1.0f, CardBorder);
            DrawLineImmediate(gfx, new Vector2(br.Right, br.Top), new Vector2(br.Right, br.Bottom), 1.0f, CardBorder);
        }
    }

    private static Rect CardButtonUi(CardModel card, Rect rect)
    {
        return Rect.FromEdges(
            rect.X + card.ButtonRect.X,
            rect.Y + card.ButtonRect.Y,
            rect.X + card.ButtonRect.Right,
            rect.Y + card.ButtonRect.Bottom);
    }

    private static void DrawCardText(GraphicsManager gfx, CardModel card, Rect rect, Color titleColor)
    {
        float titleH = MathF.Max(16f, MeasureText("Ag", (int)TitleFontSize).Y);
        float lineH = MathF.Max(16f, MeasureText("Ag", OverlayFontSize).Y);
        float x = rect.X + 12f;
        float y = rect.Y + 9f;
        Font.Default.DrawText(gfx, card.Title, new Vector2(x, y), titleColor, ClearBackdrop, (int)TitleFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
        y += titleH + 4f;
        float valueRight = rect.Right - 12f;
        for (int i = 0; i < card.Rows.Count; i++)
        {
            (string label, string value) = card.Rows[i];
            Font.Default.DrawText(gfx, label, new Vector2(x, y), TextMuted, ClearBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
            float vw = MeasureText(value, OverlayFontSize).X;
            Font.Default.DrawText(gfx, value, new Vector2(valueRight - vw, y), TextMain, ClearBackdrop, OverlayFontSize, 1f, FontStyle.Regular, 0f, orthographic: false);
            y += lineH;
        }
        if (card.ButtonVisible)
        {
            DrawCenteredText(gfx, card.ButtonLabel, CardButtonUi(card, rect), TextMain, OverlayFontSize);
        }
    }

    private static string FormatLocalized(string key, params object[] args)
    {
        string template = T(key);
        if (string.IsNullOrEmpty(template)) return "";
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch
        {
            return template;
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

    private static float CameraToOwnShipDistance(GameRoot game, RadarRuntime runtime, RadarObserver observer)
    {
        try
        {
            SimRoot sim = game.Sim;
            if (sim?.Camera == null || observer == null) return 0f;
            Vector2 cam = sim.Camera.WorldLocation;
            WorldVector2 own = LiveOwnPosition(runtime, observer);
            float dx = cam.X - own.X;
            float dy = cam.Y - own.Y;
            return MathF.Sqrt(dx * dx + dy * dy);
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

    // ---------------------------------------------------------------- text metrics

    private static Vector2 MeasureText(string text, int pixelSize)
    {
        if (text == null) text = "";
        (string, int) key = (text, pixelSize);
        if (TextMeasureCache.TryGetValue(key, out Vector2 cached))
        {
            return cached;
        }
        Font font = Font.Default;
        float maxWidth = 0f;
        for (int pass = 0; pass < font.PassCount; pass++)
        {
            float width = 0f;
            char? prev = null;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                font.GetCharacterInfo(pass, c, out _, out IntVector2 baseSize, out _, out _, pixelSize, FontStyle.Regular);
                width += baseSize.X + font.GetKerningValue(pass, prev, c, pixelSize, FontStyle.Regular);
                prev = c;
            }
            if (width > maxWidth) maxWidth = width;
        }
        var result = new Vector2(MathF.Max(0f, maxWidth), font.GetLineHeight(pixelSize, FontStyle.Regular));
        if (TextMeasureCache.Count > 1024)
        {
            TextMeasureCache.Clear();
        }
        TextMeasureCache[key] = result;
        return result;
    }

    private static string Ellipsize(string text, float maxWidth, int pixelSize)
    {
        if (string.IsNullOrEmpty(text) || MeasureText(text, pixelSize).X <= maxWidth) return text ?? "";
        const string ellipsis = "...";
        int len = text.Length - 1;
        while (len > 0)
        {
            string candidate = text.Substring(0, len) + ellipsis;
            if (MeasureText(candidate, pixelSize).X <= maxWidth) return candidate;
            len--;
        }
        return ellipsis;
    }

    private static void DrawCenteredText(GraphicsManager gfx, string text, Rect rect, Color color, int pixelSize)
    {
        Vector2 size = MeasureText(text, pixelSize);
        float x = rect.X + (rect.Width - size.X) * 0.5f;
        float y = rect.Y + (rect.Height - size.Y) * 0.5f;
        Font.Default.DrawText(gfx, text, new Vector2(x, y), color, ClearBackdrop, pixelSize, 1f, FontStyle.Regular, 0f, orthographic: false);
    }

    // ---------------------------------------------------------------- primitives

    private static void DrawFilledRectImmediate(GraphicsManager gfx, float x0, float y0, float x1, float y1, Color color)
    {
        // Quad(Rect, color) builds both triangles with the winding expected by the renderer;
        // a hand-built vertex quad loses one triangle and shows as a diagonal half-filled rect.
        Quad quad = new Quad(Rect.FromEdges(x0, y0, x1, y1), color);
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
        // Filled disc as individual clockwise triangles (the renderer culls the back face; a
        // counter-clockwise fan used before was silently discarded and no contact dot ever appeared).
        const int segments = 14;
        var vc = new Vert(new Vector3(center.X, center.Y, 0f), color);
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        var vprev = new Vert(new Vector3(prev.X, prev.Y, 0f), color);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            var vnext = new Vert(new Vector3(next.X, next.Y, 0f), color);
            Tri tri = new Tri(vc, vprev, vnext);
            gfx.Draw(in tri);
            vprev = vnext;
        }
    }

    private static void DrawDiamondImmediate(GraphicsManager gfx, Vector2 center, float half, Color color)
    {
        Vector2 top = new Vector2(center.X, center.Y - half);
        Vector2 right = new Vector2(center.X + half, center.Y);
        Vector2 bottom = new Vector2(center.X, center.Y + half);
        Vector2 left = new Vector2(center.X - half, center.Y);
        DrawTriangle(gfx, center, top, right, color);
        DrawTriangle(gfx, center, right, bottom, color);
        DrawTriangle(gfx, center, bottom, left, color);
        DrawTriangle(gfx, center, left, top, color);
    }

    private static void DrawTriangle(GraphicsManager gfx, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        var va = new Vert(new Vector3(a.X, a.Y, 0f), color);
        var vb = new Vert(new Vector3(b.X, b.Y, 0f), color);
        var vc = new Vert(new Vector3(c.X, c.Y, 0f), color);
        Tri tri = new Tri(va, vb, vc);
        gfx.Draw(in tri);
    }

    /// <summary>
    /// Places a label rectangle next to an anchor without overlapping already occupied rectangles.
    /// Tries right, left, right-below, left-below, above and below; clamps to bounds. Returns false
    /// (for non-forced labels) when every slot collides, so clustered contacts stay readable.
    /// </summary>
    private static bool TryPlaceLabel(Rect bounds, float width, float height, Vector2 anchor, float gap, List<Rect> occupied, bool force, out Vector2 topLeft)
    {
        float maxX = MathF.Max(bounds.Left, bounds.Right - width);
        float maxY = MathF.Max(bounds.Top, bounds.Bottom - height);
        float[] xs = { anchor.X + gap, anchor.X - gap - width, anchor.X + gap, anchor.X - gap - width, anchor.X - width * 0.5f, anchor.X - width * 0.5f };
        float[] ys = { anchor.Y - gap - height, anchor.Y - gap - height, anchor.Y + gap * 0.35f, anchor.Y + gap * 0.35f, anchor.Y - gap - height, anchor.Y + gap };
        topLeft = new Vector2(Math.Clamp(xs[0], bounds.Left, maxX), Math.Clamp(ys[0], bounds.Top, maxY));
        for (int i = 0; i < xs.Length; i++)
        {
            float x = Math.Clamp(xs[i], bounds.Left, maxX);
            float y = Math.Clamp(ys[i], bounds.Top, maxY);
            if (OverlapsAny(occupied, x, y, width, height))
            {
                continue;
            }
            topLeft = new Vector2(x, y);
            return true;
        }
        return force;
    }

    private static bool OverlapsAny(List<Rect> occupied, float x, float y, float width, float height)
    {
        for (int i = 0; i < occupied.Count; i++)
        {
            Rect o = occupied[i];
            if (x < o.Right + 2f && x + width > o.Left - 2f && y < o.Bottom + 2f && y + height > o.Top - 2f)
            {
                return true;
            }
        }
        return false;
    }

    private static void DrawEdgeChevron(GraphicsManager gfx, Vector2 pos, Vector2 shipUi, Color color)
    {
        Vector2 dir = pos - shipUi;
        if (dir.LengthSquared < 1f) return;
        float len = MathF.Sqrt(dir.LengthSquared);
        Vector2 d = new Vector2(dir.X / len, dir.Y / len);
        Vector2 n = new Vector2(-d.Y, d.X);
        Vector2 tip = pos + d * 7f;
        Vector2 baseCenter = pos - d * 3f;
        DrawLineImmediate(gfx, tip, baseCenter + n * 5f, 1.6f, color);
        DrawLineImmediate(gfx, tip, baseCenter - n * 5f, 1.6f, color);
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
