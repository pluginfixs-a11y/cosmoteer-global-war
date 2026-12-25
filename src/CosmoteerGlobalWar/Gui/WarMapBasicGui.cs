using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Cosmoteer.Gui;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Cosmoteer.Ships;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.Graphics;
using Halfling.Graphics.Text;
using Halfling.Gui;
using Halfling.Gui.Components.Graphics;
using Halfling.Gui.Dialogs;
using Halfling.Gui.Components.Hierarchy;
using Halfling.Performance;

namespace GlobalWar;

/// <summary>
/// Basic stage 4 strategic map (hex sectors, objects, player position).
/// Stage 12a turns this file into the full WarMapGui without creating a second map file.
/// </summary>
internal sealed class WarMapBasicGui : DialogBase
{
    private static readonly ConditionalWeakTable<GameGui, Button> InstalledButtons = new ConditionalWeakTable<GameGui, Button>();

    private readonly GameRoot _game;
    private readonly Widget _mapWidget;
    private GraphicsArray<Quad>? _staticQuads;
    private Rect _lastRect;
    private int _lastVisibilityHash;

    public WarMapBasicGui(GameRoot game)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        UpdateParent = true;

        LayoutBox layout = new LayoutBox(WidgetRules.Instance.MaskedLayoutBox);
        layout.AnchorRect = AnchorPresets.Center;
        layout.Left = -360f;
        layout.Right = 360f;
        layout.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        layout.AutoSize.Anchor = new Vector2(0.5f, 0.5f);
        layout.Children.BorderPadding = new Borders(10f);
        layout.Children.WidgetPadding = new Vector2(8f, 8f);
        layout.Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        AddChild(layout);

        Label title = new Label();
        title.TextProvider = Strings.KeyString("GlobalWar/MapTitle");
        title.Height = 56f;
        title.AutoSize.AutoHeightMode = AutoSizeMode.Disable;
        title.TextRenderer.FontSize = 24;
        title.TextRenderer.HAlignment = HAlignment.Center;
        title.TextRenderer.VAlignment = VAlignment.Top;
        title.TextRenderer.Padding = new Borders(0f, 10f, 0f, 0f);
        title.TextRenderer.XmlFormatting = false;
        layout.AddChild(title);

        _mapWidget = new Widget();
        _mapWidget.Height = 560f;
        _mapWidget.Components.Add(new WidgetDelegatedRenderer(OnRenderMap, _mapWidget));
        layout.AddChild(_mapWidget);

        Label legend = new Label();
        legend.TextProvider = Strings.KeyString("GlobalWar/MapLegend");
        legend.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        legend.TextRenderer.FontSize = 15;
        legend.TextRenderer.OversizeMode = OversizeMode.Wrap;
        legend.TextRenderer.XmlFormatting = false;
        legend.TextRenderer.Padding = new Borders(6f, 4f, 6f, 4f);
        layout.AddChild(legend);

        LayoutBox buttons = new LayoutBox();
        buttons.NineSlice.Flags = NineSliceFlags.None;
        buttons.Height = 40f;
        buttons.Children.LayoutAlgorithm = LayoutAlgorithms.StretchLeftToRight;
        buttons.Children.WidgetPadding = new Vector2(10f, 0f);
        layout.AddChild(buttons);

        Button closeButton = new Button();
        closeButton.PercentileWidth = 100f;
        closeButton.TextProvider = Strings.KeyString("GlobalWar/MapClose");
        closeButton.Hotkey = Inputs.General.Cancel;
        closeButton.Clicked += (_, _) => App.Director.PopState(this);
        buttons.AddChild(closeButton);

        WidgetRules.AddDialogTweens(this);
        WidgetRules.AddBlur(layout);

        float radius = GetWorld()?.RadiusMeters ?? 0f;
        WorldPerfProbe.Cancel("map-closed");
        WorldPerfProbe.Begin("map-open", radius);
        ModEntry.Log("WORLD map opened radius=" + radius.ToString("0", CultureInfo.InvariantCulture));
    }

    public override void PoppedDelayed()
    {
        base.PoppedDelayed();
        DisposeGeometry();
        float radius = GetWorld()?.RadiusMeters ?? 0f;
        WorldPerfProbe.Cancel("map-open");
        WorldPerfProbe.Begin("map-closed", radius);
        ModEntry.Log("WORLD map closed");
    }

    private void DisposeGeometry()
    {
        _staticQuads?.Dispose();
        _staticQuads = null;
    }

    private WorldModel? GetWorld()
    {
        if (_game == null || _game.Mode == null)
        {
            return null;
        }
        if (_game.Mode is GlobalWarGameModeManager mode)
        {
            return mode.State.World;
        }
        return null;
    }

    private Vector2 GetPlayerPosition(WorldModel world)
    {
        if (_game.Sim != null)
        {
            foreach (Ship ship in _game.Sim.Ships)
            {
                if (ship.IsLocalPlayerShip)
                {
                    return ship.WorldCenter;
                }
            }
            if (_game.Sim.Camera != null)
            {
                Vector2 cam = _game.Sim.Camera.WorldLocation;
                return cam;
            }
        }
        return new Vector2(world.HomeSpawn.X, world.HomeSpawn.Y);
    }

    private static int VisibilityHash(WorldModel world)
    {
        int hash = unchecked((int)2166136261u);
        hash = unchecked(hash * 16777619) ^ world.Sectors.Count;
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            hash = unchecked(hash * 16777619) ^ (int)world.Sectors[i].PlayerVisibility;
        }
        return hash;
    }

    private void EnsureGeometry(WorldModel world, Rect rect)
    {
        int hash = VisibilityHash(world);
        if (_staticQuads != null && _lastRect.Equals(rect) && _lastVisibilityHash == hash)
        {
            return;
        }
        DisposeGeometry();
        _lastRect = rect;
        _lastVisibilityHash = hash;

        float mapSize = MathF.Max(64f, MathF.Min(rect.Width, rect.Height) - 16f);
        float cx = rect.Center.X;
        float cy = rect.Center.Y;
        float scale = mapSize / (2f * world.RadiusMeters);
        float hexRadiusMeters = HexSectors.HexRadiusMetersFor(world.RadiusMeters);

        var quads = new List<Quad>(4096);
        AddRect(quads, cx - mapSize / 2f - 8f, cy - mapSize / 2f - 8f, mapSize + 16f, mapSize + 16f, new Color(0.05f, 0.06f, 0.08f, 0.92f));

        Vector2 ToPanel(WorldVector2 p) => new Vector2(cx + p.X * scale, cy - p.Y * scale);

        // Soft border circle.
        AddCircleOutline(quads, new Vector2(cx, cy), world.SoftBorderRadiusMeters * scale, 2f, new Color(0.8f, 0.85f, 0.9f, 0.55f), 96);

        // Hex cells.
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            Vector2 center = ToPanel(new WorldVector2(sector.CenterX, sector.CenterY));
            Color fill = SectorColor(sector);
            Vector2[] corners = new Vector2[6];
            for (int k = 0; k < 6; k++)
            {
                float angle = (30f + 60f * k) * MathF.PI / 180f;
                WorldVector2 cornerWorld = new WorldVector2(
                    sector.CenterX + MathF.Cos(angle) * hexRadiusMeters,
                    sector.CenterY + MathF.Sin(angle) * hexRadiusMeters);
                corners[k] = ToPanel(cornerWorld);
            }
            for (int k = 0; k < 6; k++)
            {
                AddTriangle(quads, center, corners[k], corners[(k + 1) % 6], fill);
            }
        }

        // Celestial bodies.
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            Vector2 p = ToPanel(body.Position);
            if (body.Kind == CelestialKind.Star)
            {
                AddMarker(quads, p, 10f, new Color(1f, 0.85f, 0.25f, 1f));
            }
            else if (body.Kind == CelestialKind.Planet)
            {
                AddMarker(quads, p, 6f, new Color(0.55f, 0.8f, 1f, 0.95f));
            }
            else
            {
                AddMarker(quads, p, 3f, new Color(0.7f, 0.85f, 0.95f, 0.8f));
            }
        }

        // Asteroid fields.
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            Vector2 p = ToPanel(field.Position);
            AddCircleOutline(quads, p, MathF.Max(2f, field.RadiusMeters * scale), 1.5f, new Color(0.65f, 0.62f, 0.55f, 0.85f), 12);
        }

        // Strategic point visibility by sector.
        var visibilityByPoint = new Dictionary<int, SectorVisibility>();
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            for (int p = 0; p < sector.StrategicPointIds.Count; p++)
            {
                visibilityByPoint[sector.StrategicPointIds[p]] = sector.PlayerVisibility;
            }
        }
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (!visibilityByPoint.TryGetValue(point.Id, out SectorVisibility visibility) || visibility == SectorVisibility.Unknown)
            {
                continue;
            }
            Vector2 p = ToPanel(point.Position);
            Color color = PointColor(point.FactionId);
            if (visibility == SectorVisibility.Explored)
            {
                color = new Color(color.R * 0.6f, color.G * 0.6f, color.B * 0.6f, 0.7f);
            }
            float size = point.IsKeyPoint ? 7f : 4f;
            AddMarker(quads, p, size, color);
        }

        _staticQuads = App.Graphics.CreateGraphicsArray(quads.ToArray(), PerformanceMode.Immutable);
    }

    private static Color SectorColor(HexSectorState sector)
    {
        if (sector.PlayerVisibility == SectorVisibility.Unknown)
        {
            return new Color(0.10f, 0.11f, 0.13f, 0.88f);
        }
        float dim = sector.PlayerVisibility == SectorVisibility.Explored ? 0.55f : 1f;
        SectorClass cls = HexSectors.Classify(sector);
        float r;
        float g;
        float b;
        if (cls == SectorClass.Controlled)
        {
            int faction = HexSectors.ControllingFaction(sector);
            if (faction == 0) { r = 0.20f; g = 0.42f; b = 0.78f; }
            else { r = 0.78f; g = 0.24f; b = 0.24f; }
        }
        else if (cls == SectorClass.Contested)
        {
            r = 0.72f; g = 0.58f; b = 0.20f;
        }
        else
        {
            r = 0.32f; g = 0.36f; b = 0.32f;
        }
        return new Color(r * dim, g * dim, b * dim, sector.PlayerVisibility == SectorVisibility.Visible ? 0.72f : 0.55f);
    }

    private static Color PointColor(int factionId)
    {
        if (factionId == 0) return new Color(0.45f, 0.75f, 1f, 1f);
        if (factionId == 1) return new Color(1f, 0.5f, 0.45f, 1f);
        return new Color(0.8f, 0.8f, 0.8f, 1f);
    }

    private static void AddRect(List<Quad> quads, float x, float y, float w, float h, Color color)
    {
        quads.Add(new Quad(Rect.FromEdges(x, y, x + w, y + h), color));
    }

    private static void AddMarker(List<Quad> quads, Vector2 center, float size, Color color)
    {
        quads.Add(new Quad(Rect.CenteredOn(center, new Vector2(size, size)), color));
    }

    private static void AddTriangle(List<Quad> quads, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        var va = new Vert(new Vector3(a.X, a.Y, 0f), color);
        var vb = new Vert(new Vector3(b.X, b.Y, 0f), color);
        var vc = new Vert(new Vector3(c.X, c.Y, 0f), color);
        quads.Add(new Quad(va, va, vb, vc));
    }

    private static void AddLine(List<Quad> quads, Vector2 a, Vector2 b, float thickness, Color color)
    {
        Vector2 d = b - a;
        float len = d.Length;
        if (len < 0.001f) return;
        Vector2 n = new Vector2(-d.Y / len, d.X / len) * (thickness * 0.5f);
        var v1 = new Vert(new Vector3(a.X + n.X, a.Y + n.Y, 0f), color);
        var v2 = new Vert(new Vector3(a.X - n.X, a.Y - n.Y, 0f), color);
        var v3 = new Vert(new Vector3(b.X + n.X, b.Y + n.Y, 0f), color);
        var v4 = new Vert(new Vector3(b.X - n.X, b.Y - n.Y, 0f), color);
        quads.Add(new Quad(v1, v2, v3, v4));
    }

    private static void AddCircleOutline(List<Quad> quads, Vector2 center, float radius, float thickness, Color color, int segments)
    {
        if (radius < 1f) return;
        Vector2 prev = center + new Vector2(radius, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = center + new Vector2(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);
            AddLine(quads, prev, next, thickness, color);
            prev = next;
        }
    }

    private void OnRenderMap(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale)
    {
        WorldModel? world = GetWorld();
        if (world == null)
        {
            return;
        }
        EnsureGeometry(world, uiScreenRect);
        gfx.SetToMaterial(null);
        if (_staticQuads != null)
        {
            gfx.Draw(_staticQuads);
        }
        float mapSize = MathF.Max(64f, MathF.Min(uiScreenRect.Width, uiScreenRect.Height) - 16f);
        float scale = mapSize / (2f * world.RadiusMeters);
        Vector2 player = GetPlayerPosition(world);
        Vector2 panel = new Vector2(
            uiScreenRect.Center.X + player.X * scale,
            uiScreenRect.Center.Y - player.Y * scale);
        gfx.Draw<Quad>(new Quad(Rect.CenteredOn(panel, new Vector2(12f, 12f)), new Color(1f, 1f, 1f, 1f)));
        gfx.Draw<Quad>(new Quad(Rect.CenteredOn(panel, new Vector2(4f, 4f)), new Color(0.1f, 0.1f, 0.1f, 1f)));
    }

    public static void Install(GameRoot game)
    {
        try
        {
            if (game == null || game.Gui == null || game.Gui.ShipGui == null || game.NetManager.IsViewingReplay || (game.NetManager.IsMultiplayer && game.LocalPlayerIndex < 0))
            {
                return;
            }
            if (InstalledButtons.TryGetValue(game.Gui, out _))
            {
                return;
            }
            Button button = new Button();
            button.Height = 50f;
            button.Width = 150f;
            button.TextProvider = Strings.KeyString("GlobalWar/MapButton");
            button.Clicked += (_, _) =>
            {
                try
                {
                    App.Director.PushState(new WarMapBasicGui(game));
                }
                catch (Exception ex)
                {
                    ModEntry.Log("WORLD map open error: " + ex.GetType().Name + ": " + ex.Message);
                }
            };
            game.Gui.ShipGui.ShipsCard._commandsBox.AddChild(button);
            InstalledButtons.Add(game.Gui, button);
            ModEntry.Log("WORLD map button installed");
        }
        catch (Exception ex)
        {
            ModEntry.Log("WORLD map install error: " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }
}
