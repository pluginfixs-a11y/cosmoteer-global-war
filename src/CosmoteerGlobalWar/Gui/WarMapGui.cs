using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer;
using Cosmoteer.GalaxyMap;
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
using Halfling.Gui.Components.Hierarchy;
using Halfling.Gui.Components.Text;
using Halfling.Gui.Dialogs;
using Halfling.Performance;

namespace GlobalWar;

/// <summary>
/// Interactive stage 4.5 war map (early slice of stage 12a): vanilla-style starfield, planet sprites,
/// hex sectors with fog and control, tunnels, radar circles, zoom/pan/selection and a data inspector.
/// The inspector data comes exclusively from MapSelectionInfo so hidden sectors never leak details.
/// </summary>
internal sealed class WarMapGui : DialogBase
{
    private const string KeyPrefix = "GlobalWar/WarMap/";
    private const float RightPanelWidth = 340f;
    private const float TopBarHeight = 40f;
    private const float LegendHeight = 36f;
    private const float SectionGap = 6f;
    private const float OuterInset = 12f;
    private const float DragThresholdPixels = 4f;
    private const float LabelZoomBodies = 1.5f;
    private const float LabelZoomFields = 2.4f;
    private const float LabelZoomKeyPoints = 2.5f;
    private const float LabelZoomAllPoints = 4.0f;
    private const float WheelEpsilon = 0.0001f;

    private static readonly Color PanelBackdrop = new Color(0.055f, 0.068f, 0.09f, 0.97f);
    private static readonly Color PanelBorder = new Color(0.22f, 0.27f, 0.34f, 0.95f);
    private static readonly Color CardBackdrop = new Color(0.075f, 0.092f, 0.122f, 0.96f);
    private static readonly Color CardBorder = new Color(0.17f, 0.21f, 0.27f, 0.95f);
    private static readonly Color MapBackdrop = new Color(0.016f, 0.022f, 0.036f, 1f);
    private static readonly Color TextMain = new Color(0.90f, 0.93f, 0.97f, 1f);
    private static readonly Color TextMuted = new Color(0.62f, 0.69f, 0.78f, 1f);
    private static readonly Color TextAccent = new Color(0.95f, 0.74f, 0.40f, 1f);
    private static readonly Color LabelBackdrop = new Color(0.02f, 0.03f, 0.05f, 0.62f);
    private static readonly Color RingAccent = new Color(1f, 0.84f, 0.52f, 1f);
    private static readonly Color PlayerMarkerColor = new Color(1f, 0.97f, 0.9f, 1f);
    private static readonly Color BorderRingColor = new Color(0.78f, 0.84f, 0.92f, 0.34f);
    private static readonly Color TunnelColor = new Color(0.95f, 0.70f, 0.34f, 0.85f);
    private static readonly Color RadarRingColor = new Color(0.40f, 0.72f, 0.92f, 0.55f);
    private static readonly Color AntiRadarRingColor = new Color(0.95f, 0.48f, 0.36f, 0.62f);
    private static readonly Color FieldFillColor = new Color(0.62f, 0.58f, 0.46f, 0.12f);
    private static readonly Color FieldEdgeColor = new Color(0.82f, 0.74f, 0.55f, 0.58f);

    private static readonly ConditionalWeakTable<GameGui, Button> InstalledButtons = new ConditionalWeakTable<GameGui, Button>();
    private static readonly Dictionary<string, ISprite?> TextureCache = new Dictionary<string, ISprite?>(StringComparer.Ordinal);
    private static bool _spriteRulesResolved;
    private static ISprite? _curNodeSprite;
    private static ISprite? _ftlShipSprite;

    private readonly GameRoot _game;
    private readonly LayoutBox _frame;
    private readonly LayoutBox _topBar;
    private readonly LayoutBox _mapWidget;
    private readonly LayoutBox _inspectorWidget;
    private readonly ScrollBox _inspectorScroll;

    private MapCamera? _camera;
    private MapLayerFlags _layers = MapLayerFlags.Sectors | MapLayerFlags.Tunnels | MapLayerFlags.Labels;
    private bool _inspectorDirty;
    private MapSelectionInfo? _selectionInfo;
    private string _selectedTitle = "";
    private MapHit _selected = MapHit.None;
    private MapHit _hover = MapHit.None;
    private int _lastSeenVisibilityHash;

    private bool _dragging;
    private bool _dragMoved;
    private Vector2 _pressMouse;
    private Vector2 _lastMouse;

    private readonly List<Batch> _batches = new List<Batch>();
    private readonly List<LabelEntry> _staticLabels = new List<LabelEntry>();
    private bool _cacheValid;
    private CacheKey _cacheKey;

    public WarMapGui(GameRoot game)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        UpdateParent = true;
        BackgroundColor = new Color(0f, 0f, 0f, 0.55f);

        _frame = new LayoutBox();
        _frame.NineSlice.Flags = NineSliceFlags.None;
        _frame.AnchorRect = AnchorPresets.Fill;
        _frame.Left = OuterInset;
        _frame.Top = OuterInset;
        _frame.Right = -OuterInset;
        _frame.Bottom = -OuterInset;
        _frame.Components.Insert(0, new WidgetDelegatedRenderer(DrawFrameBackdrop, _frame));
        AddChild(_frame);

        _topBar = BuildTopBar();
        _frame.AddChild(_topBar);

        _mapWidget = new LayoutBox();
        _mapWidget.NineSlice.Flags = NineSliceFlags.None;
        _mapWidget.AnchorRect = AnchorPresets.Fill;
        _mapWidget.Left = 0f;
        _mapWidget.Top = TopBarHeight + SectionGap;
        _mapWidget.Right = -(RightPanelWidth + SectionGap + 2f);
        _mapWidget.Bottom = -(LegendHeight + SectionGap);
        _mapWidget.Components.Add(new WidgetDelegatedRenderer(OnRenderMap, _mapWidget));
        _frame.AddChild(_mapWidget);

        _inspectorWidget = new LayoutBox();
        _inspectorWidget.NineSlice.Flags = NineSliceFlags.None;
        _inspectorWidget.AnchorRect = AnchorPresets.RightStretch;
        _inspectorWidget.Left = -RightPanelWidth;
        _inspectorWidget.Top = TopBarHeight + SectionGap;
        _inspectorWidget.Right = 0f;
        _inspectorWidget.Bottom = -(LegendHeight + SectionGap);
        _inspectorWidget.Components.Insert(0, new WidgetDelegatedRenderer(DrawInspectorBackdrop, _inspectorWidget));
        _frame.AddChild(_inspectorWidget);

        _inspectorScroll = new ScrollBox();
        _inspectorScroll.NineSlice.Flags = NineSliceFlags.None;
        _inspectorScroll.AnchorRect = AnchorPresets.Fill;
        _inspectorScroll.Left = 2f;
        _inspectorScroll.Top = 2f;
        _inspectorScroll.Right = -2f;
        _inspectorScroll.Bottom = -2f;
        _inspectorScroll.ScrollBarController.ShowHorizontal = ScrollBarShowMode.Never;
        _inspectorScroll.ScrollBarController.ShowVertical = ScrollBarShowMode.WhenNeeded;
        _inspectorScroll.Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        _inspectorScroll.Children.BorderPadding = new Borders(10f, 8f, 10f, 8f);
        _inspectorScroll.Children.WidgetPadding = new Vector2(0f, 5f);
        _inspectorWidget.AddChild(_inspectorScroll);

        Label legend = new Label();
        legend.AnchorRect = AnchorPresets.BottomStretch;
        legend.Left = 0f;
        legend.Top = -LegendHeight;
        legend.Right = 0f;
        legend.Bottom = 0f;
        legend.TextProvider = Strings.KeyString(KeyPrefix + "Legend");
        legend.TextRenderer.FontSize = 13;
        legend.TextRenderer.Color = TextMuted;
        legend.TextRenderer.OversizeMode = OversizeMode.Wrap;
        legend.TextRenderer.XmlFormatting = false;
        legend.TextRenderer.HAlignment = HAlignment.Left;
        legend.TextRenderer.VAlignment = VAlignment.Center;
        legend.TextRenderer.Padding = new Borders(4f, 2f, 4f, 2f);
        _frame.AddChild(legend);

        WidgetRules.AddDialogTweens(this);
        WidgetRules.AddBlur(_frame);

        ((IFrameEvents)this).BeforeFrameInput += OnBeforeFrameInput;

        LogAssetReadiness();
        _inspectorDirty = false;
        RebuildInspector();

        float radius = GetWorld()?.RadiusMeters ?? 0f;
        WorldPerfProbe.Cancel("map-closed");
        WorldPerfProbe.Begin("map-open", radius);
        ModEntry.Log("WORLD map opened radius=" + radius.ToString("0", CultureInfo.InvariantCulture));
    }

    public override void PoppedDelayed()
    {
        base.PoppedDelayed();
        DisposeCache();
        float radius = GetWorld()?.RadiusMeters ?? 0f;
        WorldPerfProbe.Cancel("map-open");
        WorldPerfProbe.Begin("map-closed", radius);
        ModEntry.Log("WORLD map closed");
    }

    // ---------------------------------------------------------------- layout

    private LayoutBox BuildTopBar()
    {
        var bar = new LayoutBox();
        bar.NineSlice.Flags = NineSliceFlags.None;
        bar.AnchorRect = AnchorPresets.TopStretch;
        bar.Left = 0f;
        bar.Top = 0f;
        bar.Right = 0f;
        bar.Bottom = TopBarHeight;
        bar.Children.LayoutAlgorithm = LayoutAlgorithms.TileTopLeftHorizontal;
        bar.Children.BorderPadding = new Borders(6f, 3f, 6f, 3f);
        bar.Children.WidgetPadding = new Vector2(6f, 0f);

        Label title = new Label();
        title.NineSlice.Flags = NineSliceFlags.None;
        title.Width = 184f;
        title.Height = 34f;
        title.TextProvider = Strings.KeyString(KeyPrefix + "Title");
        title.TextRenderer.FontSize = 22;
        title.TextRenderer.Color = TextAccent;
        title.TextRenderer.HAlignment = HAlignment.Left;
        title.TextRenderer.VAlignment = VAlignment.Center;
        title.TextRenderer.Padding = new Borders(6f, 0f, 0f, 0f);
        title.TextRenderer.XmlFormatting = false;
        bar.AddChild(title);

        bar.AddChild(MakeButton("ZoomOut", 34f, () => ZoomBySteps(-1f), KeyPrefix + "ZoomOutTip"));
        bar.AddChild(MakeButton("ZoomIn", 34f, () => ZoomBySteps(1f), KeyPrefix + "ZoomInTip"));
        bar.AddChild(MakeButton("ToShip", 120f, CenterOnShip, KeyPrefix + "ToShipTip"));
        bar.AddChild(MakeToggle("LayerSectors", MapLayerFlags.Sectors, true));
        bar.AddChild(MakeToggle("LayerTunnels", MapLayerFlags.Tunnels, true));
        bar.AddChild(MakeToggle("LayerRadar", MapLayerFlags.Radar, false));
        bar.AddChild(MakeToggle("LayerLabels", MapLayerFlags.Labels, true));
        bar.AddChild(MakeButton("Close", 84f, CloseDialog, null));
        return bar;
    }

    private Button MakeButton(string textKey, float width, Action onClick, string? tipKey)
    {
        Button button = new Button();
        button.Width = width;
        button.Height = 34f;
        button.TextProvider = Strings.KeyString(KeyPrefix + textKey);
        if (tipKey != null)
        {
            button.ToolTips.TextProvider = Strings.KeyString(tipKey);
        }
        button.Clicked += (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception ex)
            {
                ModEntry.Log("WORLD map action error (" + textKey + "): " + ex.GetType().Name + ": " + ex.Message);
            }
        };
        return button;
    }

    private ToggleButton MakeToggle(string textKey, MapLayerFlags flag, bool initial)
    {
        ToggleButton toggle = new ToggleButton(ToggleButton.Style.Check);
        toggle.Width = 116f;
        toggle.Height = 34f;
        toggle.TextProvider = Strings.KeyString(KeyPrefix + textKey);
        toggle.IsSelected = initial;
        toggle.SelectionChanged += (_, _) =>
        {
            try
            {
                SetLayer(flag, toggle.IsSelected, textKey);
            }
            catch (Exception ex)
            {
                ModEntry.Log("WORLD map layer error (" + textKey + "): " + ex.GetType().Name + ": " + ex.Message);
            }
        };
        return toggle;
    }

    private void CloseDialog()
    {
        App.Director.PopState(this);
    }

    // ---------------------------------------------------------------- state helpers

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

    private void EnsureCamera(WorldModel world, Rect mapRect)
    {
        if (mapRect.Width < 8f || mapRect.Height < 8f)
        {
            return;
        }
        if (_camera == null || _camera.WorldRadius != world.RadiusMeters)
        {
            _camera = new MapCamera(world.RadiusMeters, mapRect.Width, mapRect.Height);
            ModEntry.Log("WORLD map camera fit radius=" + world.RadiusMeters.ToString("0", CultureInfo.InvariantCulture)
                + " w=" + mapRect.Width.ToString("0", CultureInfo.InvariantCulture)
                + " h=" + mapRect.Height.ToString("0", CultureInfo.InvariantCulture));
            return;
        }
        if (!_camera.ViewportWidth.Equals(mapRect.Width) || !_camera.ViewportHeight.Equals(mapRect.Height))
        {
            _camera.Resize(mapRect.Width, mapRect.Height);
            ModEntry.Log("WORLD map camera resize w=" + mapRect.Width.ToString("0", CultureInfo.InvariantCulture)
                + " h=" + mapRect.Height.ToString("0", CultureInfo.InvariantCulture)
                + " zoom=" + _camera.Zoom.ToString("0.00", CultureInfo.InvariantCulture));
        }
    }

    private static int VisibilityHash(WorldModel world)
    {
        int hash = unchecked((int)2166136261u);
        hash = unchecked(hash * 16777619) ^ world.Sectors.Count;
        for (int i = 0; i < world.Sectors.Count; i++)
        {
            HexSectorState sector = world.Sectors[i];
            hash = unchecked(hash * 16777619) ^ (int)sector.PlayerVisibility;
            hash = unchecked(hash * 16777619) ^ sector.ControlByFaction.Count;
            foreach (KeyValuePair<int, float> pair in sector.ControlByFaction)
            {
                hash = unchecked(hash * 16777619) ^ pair.Key;
                hash = unchecked(hash * 16777619) ^ BitConverter.SingleToInt32Bits(pair.Value);
            }
        }
        if (world.Radar != null)
        {
            for (int i = 0; i < world.Radar.Sources.Count; i++)
            {
                hash = unchecked(hash * 16777619) ^ (world.Radar.Sources[i].IsActive ? 1 : 0);
            }
        }
        return hash;
    }

    // ---------------------------------------------------------------- input

    private void OnBeforeFrameInput(object? sender, EventArgs e)
    {
        try
        {
            WorldModel? world = GetWorld();
            if (world == null)
            {
                return;
            }
            if (_inspectorDirty)
            {
                _inspectorDirty = false;
                RebuildInspector();
            }

            int visibilityHash = VisibilityHash(world);
            if (visibilityHash != _lastSeenVisibilityHash)
            {
                _lastSeenVisibilityHash = visibilityHash;
                OnWorldVisibilityMaybeChanged(world);
            }

            if (Inputs.General.Cancel.WasPressed)
            {
                if (!_selected.IsNone)
                {
                    ClearSelection();
                }
                else
                {
                    CloseDialog();
                    return;
                }
            }

            Rect mapRect = _mapWidget.ScreenRect;
            if (mapRect.Width < 8f || mapRect.Height < 8f)
            {
                return;
            }
            EnsureCamera(world, mapRect);
            MapCamera? camera = _camera;
            if (camera == null)
            {
                return;
            }

            Vector2 mouse = UIMouseLocation;
            bool overMap = mapRect.Contains(mouse);

            float wheel = Inputs.View.UIWheelZoom;
            if (overMap && MathF.Abs(wheel) > WheelEpsilon)
            {
                var local = new Vector2(mouse.X - mapRect.X, mouse.Y - mapRect.Y);
                camera.ZoomAt(new WorldVector2(local.X, local.Y), MathF.Sign(wheel));
            }

            if (Inputs.General.UIClick.WasPressed && overMap)
            {
                _dragging = true;
                _dragMoved = false;
                _pressMouse = mouse;
                _lastMouse = mouse;
            }
            if (_dragging)
            {
                if (Inputs.General.UIClick.IsDown)
                {
                    float dx = mouse.X - _lastMouse.X;
                    float dy = mouse.Y - _lastMouse.Y;
                    if (!_dragMoved)
                    {
                        float totalX = mouse.X - _pressMouse.X;
                        float totalY = mouse.Y - _pressMouse.Y;
                        if (totalX * totalX + totalY * totalY > DragThresholdPixels * DragThresholdPixels)
                        {
                            _dragMoved = true;
                        }
                    }
                    if (_dragMoved)
                    {
                        camera.PanByScreen(dx, dy);
                        _lastMouse = mouse;
                    }
                }
                if (Inputs.General.UIClick.WasReleased || !Inputs.General.UIClick.IsDown)
                {
                    bool wasMoved = _dragMoved;
                    _dragging = false;
                    _dragMoved = false;
                    if (!wasMoved && Inputs.General.UIClick.WasReleased)
                    {
                        var local = new Vector2(_pressMouse.X - mapRect.X, _pressMouse.Y - mapRect.Y);
                        MapHit hit = MapHitTest.Hit(world, camera, new WorldVector2(local.X, local.Y));
                        ApplySelection(world, hit);
                    }
                }
            }

            if (!_dragging && overMap)
            {
                var local = new Vector2(mouse.X - mapRect.X, mouse.Y - mapRect.Y);
                MapHit hit = MapHitTest.Hit(world, camera, new WorldVector2(local.X, local.Y));
                _hover = hit;
            }
            else if (!_hover.IsNone)
            {
                _hover = MapHit.None;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map input error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void OnWorldVisibilityMaybeChanged(WorldModel world)
    {
        if (!_hover.IsNone)
        {
            _hover = MapHit.None;
        }
        if (_selected.IsNone)
        {
            return;
        }
        MapSelectionInfo? info = BuildInfoForHit(world, _selected);
        if (info == null)
        {
            _selected = MapHit.None;
            _selectionInfo = null;
            _selectedTitle = "";
            _inspectorDirty = true;
            ModEntry.Log("WORLD map select kind=None reason=visibility");
            return;
        }
        HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(_selected.Q, _selected.R), includeUnknown: true);
        bool visible = sector != null && sector.PlayerVisibility == SectorVisibility.Visible;
        _selected = new MapHit(_selected.Kind, _selected.Id, _selected.Q, _selected.R, visible);
        _selectionInfo = info;
        _selectedTitle = BuildTitle(info);
        _inspectorDirty = true;
        ModEntry.Log("WORLD map selection refreshed visibility=" + _lastSeenVisibilityHash + " info={" + info.DebugSummary() + "}");
    }

    private void SetLayer(MapLayerFlags flag, bool on, string logName)
    {
        if (on)
        {
            _layers |= flag;
        }
        else
        {
            _layers &= ~flag;
        }
        _cacheValid = false;
        ModEntry.Log("WORLD map layer " + logName + "=" + (on ? "on" : "off"));
    }

    private void ZoomBySteps(float steps)
    {
        MapCamera? camera = _camera;
        if (camera == null)
        {
            return;
        }
        camera.ZoomAt(camera.ViewportCenter, steps);
        ModEntry.Log("WORLD map zoom zoom=" + camera.Zoom.ToString("0.00", CultureInfo.InvariantCulture));
    }

    private void CenterOnShip()
    {
        WorldModel? world = GetWorld();
        MapCamera? camera = _camera;
        if (world == null || camera == null)
        {
            return;
        }
        Vector2 player = GetPlayerPosition(world);
        camera.CenterOn(new WorldVector2(player.X, player.Y));
        camera.SetZoom(2f);
        ModEntry.Log("WORLD map camera ship x=" + player.X.ToString("0", CultureInfo.InvariantCulture)
            + " y=" + player.Y.ToString("0", CultureInfo.InvariantCulture)
            + " zoom=" + camera.Zoom.ToString("0.00", CultureInfo.InvariantCulture));
    }

    // ---------------------------------------------------------------- selection

    private void ApplySelection(WorldModel world, MapHit hit)
    {
        MapSelectionInfo? info = hit.IsNone ? null : BuildInfoForHit(world, hit);
        if (info == null)
        {
            hit = MapHit.None;
        }
        if (_selected.Equals(hit) && ((info == null) == (_selectionInfo == null)))
        {
            return;
        }
        _selected = hit;
        _selectionInfo = info;
        _selectedTitle = info != null ? BuildTitle(info) : "";
        _inspectorDirty = true;
        if (hit.IsNone)
        {
            ModEntry.Log("WORLD map select kind=None");
            return;
        }
        string visibility = hit.Kind == MapHitKind.Sector
            ? (hit.IsVisible ? "Visible" : "Explored")
            : (hit.IsVisible ? "Visible" : "Hidden");
        ModEntry.Log("WORLD map select kind=" + hit.Kind
            + " id=" + hit.Id.ToString(CultureInfo.InvariantCulture)
            + " q=" + hit.Q.ToString(CultureInfo.InvariantCulture)
            + " r=" + hit.R.ToString(CultureInfo.InvariantCulture)
            + " visibility=" + visibility
            + " info={" + info!.DebugSummary() + "}");
    }

    private void ClearSelection()
    {
        if (_selected.IsNone)
        {
            return;
        }
        _selected = MapHit.None;
        _selectionInfo = null;
        _selectedTitle = "";
        _inspectorDirty = true;
        ModEntry.Log("WORLD map select kind=None");
    }

    private void SelectPointById(WorldModel world, int pointId)
    {
        StrategicPoint? point = MapSelectionInfo.FindPoint(world, pointId);
        if (point == null)
        {
            return;
        }
        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point);
        if (info == null)
        {
            return;
        }
        ApplySelection(world, new MapHit(MapHitKind.Point, point.Id, info.Q, info.R, true));
    }

    private static MapSelectionInfo? BuildInfoForHit(WorldModel world, MapHit hit)
    {
        switch (hit.Kind)
        {
            case MapHitKind.Sector:
            {
                HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(hit.Q, hit.R), includeUnknown: true);
                return sector == null ? null : MapSelectionInfo.BuildSectorInfo(world, sector);
            }
            case MapHitKind.Point:
            {
                StrategicPoint? point = MapSelectionInfo.FindPoint(world, hit.Id);
                return point == null ? null : MapSelectionInfo.BuildPointInfo(world, point);
            }
            case MapHitKind.Body:
            {
                CelestialBody? body = FindBody(world, hit.Id);
                return body == null ? null : MapSelectionInfo.BuildBodyInfo(world, body);
            }
            case MapHitKind.Field:
            {
                AsteroidFieldRecord? field = FindField(world, hit.Id);
                return field == null ? null : MapSelectionInfo.BuildFieldInfo(world, field);
            }
            case MapHitKind.Tunnel:
            {
                TunnelPair? tunnel = FindTunnel(world, hit.Id);
                return tunnel == null ? null : MapSelectionInfo.BuildTunnelInfo(world, tunnel);
            }
            default:
                return null;
        }
    }

    private static string BuildTitle(MapSelectionInfo info)
    {
        string title = L(info.TitleKey);
        if (info.TitleArg.Length > 0)
        {
            title += " " + info.TitleArg;
        }
        return title;
    }

    private bool TryGetHighlight(WorldModel world, MapCamera camera, MapHit hit, out WorldVector2 worldPos, out float radiusPixels)
    {
        float scale = camera.ScalePixelsPerMeter;
        switch (hit.Kind)
        {
            case MapHitKind.Sector:
            {
                HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(hit.Q, hit.R), includeUnknown: true);
                if (sector == null)
                {
                    worldPos = new WorldVector2(0f, 0f);
                    radiusPixels = 0f;
                    return false;
                }
                worldPos = new WorldVector2(sector.CenterX, sector.CenterY);
                radiusPixels = HexSectors.HexRadiusMetersFor(world.RadiusMeters) * scale;
                return true;
            }
            case MapHitKind.Point:
            {
                StrategicPoint? point = MapSelectionInfo.FindPoint(world, hit.Id);
                if (point == null)
                {
                    worldPos = new WorldVector2(0f, 0f);
                    radiusPixels = 0f;
                    return false;
                }
                worldPos = point.Position;
                radiusPixels = 10f;
                return true;
            }
            case MapHitKind.Body:
            {
                CelestialBody? body = FindBody(world, hit.Id);
                if (body == null)
                {
                    worldPos = new WorldVector2(0f, 0f);
                    radiusPixels = 0f;
                    return false;
                }
                worldPos = body.Position;
                radiusPixels = MapVisualRules.BodyDiameterPixels(body, scale) * 0.5f + 4f;
                return true;
            }
            case MapHitKind.Field:
            {
                AsteroidFieldRecord? field = FindField(world, hit.Id);
                if (field == null)
                {
                    worldPos = new WorldVector2(0f, 0f);
                    radiusPixels = 0f;
                    return false;
                }
                worldPos = field.Position;
                radiusPixels = MapVisualRules.FieldRadiusPixels(field, scale);
                return true;
            }
            case MapHitKind.Tunnel:
            {
                TunnelPair? tunnel = FindTunnel(world, hit.Id);
                if (tunnel == null)
                {
                    worldPos = new WorldVector2(0f, 0f);
                    radiusPixels = 0f;
                    return false;
                }
                worldPos = new WorldVector2((tunnel.A.X + tunnel.B.X) * 0.5f, (tunnel.A.Y + tunnel.B.Y) * 0.5f);
                radiusPixels = 14f;
                return true;
            }
            default:
                worldPos = new WorldVector2(0f, 0f);
                radiusPixels = 0f;
                return false;
        }
    }

    private static CelestialBody? FindBody(WorldModel world, int id)
    {
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            if (world.CelestialBodies[i].Id == id)
            {
                return world.CelestialBodies[i];
            }
        }
        return null;
    }

    private static AsteroidFieldRecord? FindField(WorldModel world, int id)
    {
        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            if (world.AsteroidFields[i].Id == id)
            {
                return world.AsteroidFields[i];
            }
        }
        return null;
    }

    private static TunnelPair? FindTunnel(WorldModel world, int id)
    {
        for (int i = 0; i < world.TunnelCandidates.Count; i++)
        {
            if (world.TunnelCandidates[i].Id == id)
            {
                return world.TunnelCandidates[i];
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- inspector

    private void RebuildInspector()
    {
        _inspectorScroll.Children.Clear();
        AddInspectorLabel(L(KeyPrefix + "InspectorTitle"), 14, TextMuted);
        MapSelectionInfo? info = _selectionInfo;
        if (info == null)
        {
            AddInspectorLabel(L(KeyPrefix + "InspectorEmpty"), 16, TextMain);
            return;
        }
        AddInspectorLabel(BuildTitle(info), 20, TextMain);
        if (info.StatusKey.Length > 0)
        {
            AddInspectorLabel(L(info.StatusKey), 14, TextAccent);
        }
        for (int i = 0; i < info.Fields.Count; i++)
        {
            MapInfoField field = info.Fields[i];
            AddInspectorLabel(L(field.LabelKey) + ": " + FieldValue(field), 15, TextMain);
        }
        if (info.Control.Count > 0)
        {
            AddInspectorLabel(L(KeyPrefix + "SectionControl"), 14, TextMuted);
            for (int i = 0; i < info.Control.Count; i++)
            {
                MapInfoControlShare share = info.Control[i];
                AddInspectorLabel(L(share.FactionKey) + ": " + share.Percent.ToString(CultureInfo.InvariantCulture) + "%", 15, FactionTextColor(share.FactionId));
            }
        }
        if (info.NoteKey.Length > 0)
        {
            AddInspectorLabel(L(info.NoteKey), 14, TextMuted);
        }
        if (info.Points.Count > 0)
        {
            AddInspectorLabel(L(KeyPrefix + "SectionPoints"), 14, TextMuted);
            for (int i = 0; i < info.Points.Count; i++)
            {
                MapInfoPointEntry entry = info.Points[i];
                string text = L(entry.KindKey) + " " + entry.Id.ToString(CultureInfo.InvariantCulture) + ", " + L(entry.FactionKey);
                if (entry.IsKeyPoint)
                {
                    text += ", " + L(KeyPrefix + "KeyPointShort");
                }
                Button button = new Button();
                button.Height = 32f;
                button.TextProvider = new SimpleTextProvider(text, null);
                int pointId = entry.Id;
                button.Clicked += (_, _) =>
                {
                    try
                    {
                        WorldModel? world = GetWorld();
                        if (world != null)
                        {
                            SelectPointById(world, pointId);
                        }
                    }
                    catch (Exception ex)
                    {
                        ModEntry.Log("WORLD map point select error: " + ex.GetType().Name + ": " + ex.Message);
                    }
                };
                _inspectorScroll.AddChild(button);
            }
        }
    }

    private void AddInspectorLabel(string text, int fontSize, Color color)
    {
        Label label = new Label();
        label.NineSlice.Flags = NineSliceFlags.None;
        label.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        label.TextProvider = new SimpleTextProvider(text, null);
        label.TextRenderer.FontSize = fontSize;
        label.TextRenderer.Color = color;
        label.TextRenderer.OversizeMode = OversizeMode.Wrap;
        label.TextRenderer.XmlFormatting = false;
        label.TextRenderer.HAlignment = HAlignment.Left;
        label.TextRenderer.Padding = new Borders(0f, 1f, 0f, 1f);
        _inspectorScroll.AddChild(label);
    }

    private static string FieldValue(MapInfoField field)
    {
        string value = field.ValueKey.Length > 0 ? L(field.ValueKey) : field.ValueText;
        if (field.ValueSuffix.Length > 0)
        {
            value += field.ValueSuffix;
        }
        if (field.UnitKey.Length > 0)
        {
            value += " " + L(field.UnitKey);
        }
        return value;
    }

    private static Color FactionTextColor(int factionId)
    {
        if (factionId == 0) return new Color(0.60f, 0.82f, 1f, 1f);
        if (factionId == 1) return new Color(1f, 0.66f, 0.58f, 1f);
        return TextMain;
    }

    private static string L(string key)
    {
        return Strings.GetText(key);
    }

    // ---------------------------------------------------------------- panels and map render

    private static void DrawFrameBackdrop(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale)
    {
        DrawPanelBackdrop(gfx, pixelRect, uiScreenRect, PanelBackdrop, PanelBorder, 0f);
    }

    private static void DrawInspectorBackdrop(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale)
    {
        DrawPanelBackdrop(gfx, pixelRect, uiScreenRect, CardBackdrop, CardBorder, 1f);
    }

    private static void DrawPanelBackdrop(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color fill, Color border, float inset)
    {
        using (gfx.PushClipperIntersect(pixelRect))
        {
            gfx.SetToMaterial(null);
            float left = uiScreenRect.Left + inset;
            float top = uiScreenRect.Top + inset;
            float right = uiScreenRect.Right - inset;
            float bottom = uiScreenRect.Bottom - inset;
            Quad bg = new Quad(Rect.FromEdges(left, top, right, bottom), fill);
            gfx.Draw(in bg);
            DrawLineImmediate(gfx, new Vector2(left, top), new Vector2(right, top), 1f, border);
            DrawLineImmediate(gfx, new Vector2(left, bottom), new Vector2(right, bottom), 1f, border);
            DrawLineImmediate(gfx, new Vector2(left, top), new Vector2(left, bottom), 1f, border);
            DrawLineImmediate(gfx, new Vector2(right, top), new Vector2(right, bottom), 1f, border);
        }
    }

    private void OnRenderMap(GraphicsManager gfx, IntRect pixelRect, Rect uiScreenRect, Color colorScale)
    {
        WorldModel? world = GetWorld();
        if (world == null)
        {
            return;
        }
        try
        {
            EnsureCamera(world, uiScreenRect);
            MapCamera? camera = _camera;
            if (camera == null || uiScreenRect.Width < 8f || uiScreenRect.Height < 8f)
            {
                return;
            }
            int visibilityHash = VisibilityHash(world);
            var key = new CacheKey(
                uiScreenRect.X, uiScreenRect.Y, uiScreenRect.Width, uiScreenRect.Height,
                camera.CenterX, camera.CenterY, camera.Zoom, camera.ViewportWidth, camera.ViewportHeight,
                world.RadiusMeters, world.Seed, visibilityHash, (int)_layers);
            if (!_cacheValid || !_cacheKey.Equals(key))
            {
                RebuildCache(world, uiScreenRect, camera, visibilityHash, key);
            }
            using (gfx.PushClipperIntersect(pixelRect))
            {
                for (int i = 0; i < _batches.Count; i++)
                {
                    Batch batch = _batches[i];
                    gfx.SetToMaterial(batch.Material);
                    gfx.Draw(batch.Quads);
                }
                gfx.SetToMaterial(null);
                DrawDynamicLayer(gfx, world, uiScreenRect, camera);
                gfx.SetToMaterial(null);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map render error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void DisposeCache()
    {
        for (int i = 0; i < _batches.Count; i++)
        {
            _batches[i].Quads.Dispose();
        }
        _batches.Clear();
        _staticLabels.Clear();
        _cacheValid = false;
    }

    private void AddBatch(ISprite? material, List<Quad> quads)
    {
        if (quads.Count == 0)
        {
            return;
        }
        GraphicsArray<Quad> array = App.Graphics.CreateGraphicsArray(quads.ToArray(), PerformanceMode.Immutable);
        _batches.Add(new Batch(material, array));
    }

    private void RebuildCache(WorldModel world, Rect rect, MapCamera camera, int visibilityHash, CacheKey key)
    {
        DisposeCache();
        _cacheKey = key;

        Vector2 origin = new Vector2(rect.X, rect.Y);
        float scale = camera.ScalePixelsPerMeter;
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        float zoom = camera.Zoom;
        bool showSectors = (_layers & MapLayerFlags.Sectors) != 0;
        bool showTunnels = (_layers & MapLayerFlags.Tunnels) != 0;
        bool showRadar = (_layers & MapLayerFlags.Radar) != 0;
        bool showLabels = (_layers & MapLayerFlags.Labels) != 0;

        Vector2 ToScreen(WorldVector2 w)
        {
            WorldVector2 s = camera.WorldToScreen(w);
            return new Vector2(origin.X + s.X, origin.Y + s.Y);
        }

        // 1. Map backdrop.
        var backdrop = new List<Quad>(4);
        AddRect(backdrop, rect.X, rect.Y, rect.Width, rect.Height, MapBackdrop);
        AddBatch(null, backdrop);

        // 2. Starfield (vanilla star.png converted to a soft alpha dot, tiled with parallax).
        ISprite? starSprite = GetStarSprite();
        if (starSprite != null && rect.Width < 6000f && rect.Height < 6000f)
        {
            var stars = new List<Quad>(512);
            uint starSeed = (uint)(world.Seed & 0xFFFFFFFFUL) ^ (uint)(world.Seed >> 32);
            AddStarLayer(stars, rect, camera, starSprite, starSeed, 0.10f, 62f, 9f, 18f, 0.22f, 0.52f, 1);
            AddStarLayer(stars, rect, camera, starSprite, starSeed, 0.24f, 86f, 14f, 30f, 0.38f, 0.85f, 2);
            AddBatch(starSprite, stars);
        }

        // 3. World space layer: sectors, border, tunnels, radar, fields.
        var worldQuads = new List<Quad>(4096);
        if (showSectors)
        {
            for (int i = 0; i < world.Sectors.Count; i++)
            {
                HexSectorState sector = world.Sectors[i];
                if (sector.PlayerVisibility == SectorVisibility.Unknown)
                {
                    AddSectorOutline(ToScreen, sector, hexRadius, worldQuads, new Color(0.38f, 0.46f, 0.58f, 0.085f), 1f);
                    continue;
                }
                AddSector(ToScreen, sector, hexRadius, worldQuads);
            }
        }

        AddCircleOutline(worldQuads, ToScreen(new WorldVector2(0f, 0f)), world.SoftBorderRadiusMeters * scale, 1.2f, BorderRingColor, 96);

        if (showTunnels)
        {
            for (int i = 0; i < world.TunnelCandidates.Count; i++)
            {
                TunnelPair tunnel = world.TunnelCandidates[i];
                if (!IsSectorVisible(world, tunnel.A, hexRadius) || !IsSectorVisible(world, tunnel.B, hexRadius))
                {
                    continue;
                }
                Vector2 a = ToScreen(tunnel.A);
                Vector2 b = ToScreen(tunnel.B);
                AddLine(worldQuads, a, b, 2f, TunnelColor);
                AddDiamond(worldQuads, a, 4.5f, TunnelColor);
                AddDiamond(worldQuads, b, 4.5f, TunnelColor);
            }
        }

        if (showRadar && world.Radar != null)
        {
            for (int i = 0; i < world.Radar.Sources.Count; i++)
            {
                RadarSource source = world.Radar.Sources[i];
                if (!source.IsActive)
                {
                    continue;
                }
                Vector2 pos = ToScreen(source.Position);
                if (source.FactionId == world.PlayerFactionId && source.RangeMeters > 0f)
                {
                    float radius = source.RangeMeters * scale;
                    if (radius > 2f)
                    {
                        AddCircleOutline(worldQuads, pos, radius, 1.5f, RadarRingColor, CircleSegments(radius));
                    }
                    AddCircleFilled(worldQuads, pos, 2.5f, RadarRingColor, 8);
                }
                if (source.AntiRadarRangeMeters > 0f && IsSectorExploredOrVisible(world, source.Position, hexRadius))
                {
                    float radius = source.AntiRadarRangeMeters * scale;
                    if (radius > 2f)
                    {
                        AddDashedCircleOutline(worldQuads, pos, radius, 1.5f, AntiRadarRingColor, CircleSegments(radius));
                    }
                }
            }
        }

        for (int i = 0; i < world.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = world.AsteroidFields[i];
            Vector2 pos = ToScreen(field.Position);
            float radius = MapVisualRules.FieldRadiusPixels(field, scale);
            AddFieldDust(worldQuads, pos, radius, field.Id, world.Seed);
            if (zoom >= 2.0f)
            {
                AddCircleOutline(worldQuads, pos, radius, 1f, new Color(FieldEdgeColor.R, FieldEdgeColor.G, FieldEdgeColor.B, 0.22f), 14);
            }
            if (showLabels && zoom >= LabelZoomFields)
            {
                _staticLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + radius + 4f), L(KeyPrefix + "FieldTitle") + " " + field.Id.ToString(CultureInfo.InvariantCulture), true));
            }
        }
        AddBatch(null, worldQuads);

        // 4. Celestial body sprites, grouped by texture in first-appearance order.
        var bodyMaterials = new List<ISprite>();
        var bodyQuads = new Dictionary<ISprite, List<Quad>>();
        for (int i = 0; i < world.CelestialBodies.Count; i++)
        {
            CelestialBody body = world.CelestialBodies[i];
            Vector2 pos = ToScreen(body.Position);
            float diameter = MapVisualRules.BodyDiameterPixels(body, scale);
            ISprite? sprite = GetPlanetSprite(body.RuleId);
            if (sprite != null)
            {
                if (!bodyQuads.TryGetValue(sprite, out List<Quad>? list))
                {
                    list = new List<Quad>(4);
                    bodyQuads[sprite] = list;
                    bodyMaterials.Add(sprite);
                }
                Color bodyTint = body.Kind == CelestialKind.Star ? new Color(1f, 0.92f, 0.78f, 1f) : Color.White;
                list.Add(new Quad(Rect.CenteredOn(pos, new Vector2(diameter, diameter)), bodyTint, sprite.UVRect));
            }
            else
            {
                ModEntry.LogOnce("WORLD map planet sprite missing for rule " + body.RuleId);
            }
            if (showLabels && zoom >= LabelZoomBodies && (body.Kind != CelestialKind.Moon || zoom >= 2.6f))
            {
                string bodyName = BodyDisplayName(body);
                if (body.Kind == CelestialKind.Moon)
                {
                    _staticLabels.Add(new LabelEntry(new Vector2(pos.X + diameter * 0.5f + 5f, pos.Y - 6f), bodyName, false));
                }
                else
                {
                    _staticLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + diameter * 0.5f + 4f), bodyName, true));
                }
            }
        }
        for (int i = 0; i < bodyMaterials.Count; i++)
        {
            AddBatch(bodyMaterials[i], bodyQuads[bodyMaterials[i]]);
        }

        // 5. Strategic point markers (Visible sectors only).
        var markerQuads = new List<Quad>(1024);
        bool labelKeyPoints = showLabels && zoom >= LabelZoomKeyPoints;
        bool labelAllPoints = showLabels && zoom >= LabelZoomAllPoints;
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (!IsSectorVisible(world, point.Position, hexRadius))
            {
                continue;
            }
            Vector2 pos = ToScreen(point.Position);
            Color color = PointColor(point.FactionId);
            float size = point.IsKeyPoint ? 5.5f : 4.2f;
            AddPointMarker(markerQuads, pos, point.Kind, size, color);
            if (point.IsKeyPoint)
            {
                AddCircleOutline(markerQuads, pos, size + 4.5f, 1.4f, color, 16);
            }
            if (labelAllPoints || (labelKeyPoints && (point.IsKeyPoint || point.Kind == StrategicPointKind.RadarTower)))
            {
                _staticLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + size + 6f), L(MapSelectionInfo.KindKey(point.Kind)) + " " + point.Id.ToString(CultureInfo.InvariantCulture), true));
            }
        }
        AddBatch(null, markerQuads);
        _cacheValid = true;
    }

    private static int CircleSegments(float radiusPixels)
    {
        if (radiusPixels < 24f) return 16;
        if (radiusPixels < 80f) return 32;
        if (radiusPixels < 220f) return 56;
        return 88;
    }

    private static void AddStarLayer(List<Quad> quads, Rect rect, MapCamera camera, ISprite star, uint seed,
        float parallax, float cellSize, float sizeMin, float sizeMax, float alphaMin, float alphaMax, int salt)
    {
        const int period = 6;
        float tile = cellSize * period;
        float shiftX = -camera.CenterX * camera.ScalePixelsPerMeter * parallax;
        float shiftY = camera.CenterY * camera.ScalePixelsPerMeter * parallax;
        float ox = shiftX % tile;
        if (ox < 0f) ox += tile;
        float oy = shiftY % tile;
        if (oy < 0f) oy += tile;
        int startCellX = (int)MathF.Floor((rect.Left - ox) / cellSize) - 1;
        int endCellX = (int)MathF.Ceiling((rect.Right - ox) / cellSize) + 1;
        int startCellY = (int)MathF.Floor((rect.Top - oy) / cellSize) - 1;
        int endCellY = (int)MathF.Ceiling((rect.Bottom - oy) / cellSize) + 1;
        if ((long)(endCellX - startCellX) * (endCellY - startCellY) > 20000)
        {
            return;
        }
        for (int cy = startCellY; cy <= endCellY; cy++)
        {
            for (int cx = startCellX; cx <= endCellX; cx++)
            {
                if (Hash01(seed, cx, cy, salt, period, 5) < 0.30f)
                {
                    continue;
                }
                float rx = Hash01(seed, cx, cy, salt, period, 1);
                float ry = Hash01(seed, cx, cy, salt, period, 2);
                float ra = Hash01(seed, cx, cy, salt, period, 3);
                float rs = Hash01(seed, cx, cy, salt, period, 4);
                float rh = Hash01(seed, cx, cy, salt, period, 6);
                Vector2 pos = new Vector2(cx * cellSize + ox + rx * cellSize, cy * cellSize + oy + ry * cellSize);
                float size = sizeMin + (sizeMax - sizeMin) * rs * rs;
                if (pos.X + size < rect.Left || pos.X - size > rect.Right || pos.Y + size < rect.Top || pos.Y - size > rect.Bottom)
                {
                    continue;
                }
                float alpha = alphaMin + (alphaMax - alphaMin) * ra;
                Color tint = new Color(0.88f + 0.12f * rh, 0.92f + 0.08f * ra, 1f, alpha);
                quads.Add(new Quad(Rect.CenteredOn(pos, new Vector2(size, size)), tint, star.UVRect));
            }
        }
    }

    private static int Wrap(int value, int period)
    {
        int m = value % period;
        return m < 0 ? m + period : m;
    }

    private static float Hash01(uint seed, int cellX, int cellY, int salt, int period, int channel)
    {
        int wx = Wrap(cellX, period);
        int wy = Wrap(cellY, period);
        uint h = seed;
        h ^= (uint)wx * 374761393u;
        h = Mix(h + (uint)wy * 668265263u + (uint)salt * 2246822519u + (uint)channel * 3266489917u);
        return (h & 0xFFFFFFu) / 16777216f;
    }

    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352du;
        x ^= x >> 15;
        x *= 0x846ca68bu;
        x ^= x >> 16;
        return x;
    }

    private static void AddSector(Func<WorldVector2, Vector2> toScreen, HexSectorState sector, float hexRadius, List<Quad> quads)
    {
        Color fill;
        Color edge;
        if (sector.PlayerVisibility == SectorVisibility.Explored)
        {
            fill = new Color(0.14f, 0.18f, 0.24f, 0.26f);
            edge = new Color(0.34f, 0.40f, 0.50f, 0.32f);
        }
        else
        {
            SectorClass sectorClass = HexSectors.Classify(sector);
            if (sectorClass == SectorClass.Controlled)
            {
                int faction = HexSectors.ControllingFaction(sector);
                if (faction == 0)
                {
                    fill = new Color(0.20f, 0.44f, 0.82f, 0.32f);
                    edge = new Color(0.36f, 0.62f, 0.98f, 0.52f);
                }
                else
                {
                    fill = new Color(0.80f, 0.27f, 0.26f, 0.32f);
                    edge = new Color(0.98f, 0.46f, 0.42f, 0.52f);
                }
            }
            else if (sectorClass == SectorClass.Contested)
            {
                fill = new Color(0.80f, 0.62f, 0.24f, 0.26f);
                edge = new Color(0.96f, 0.78f, 0.38f, 0.46f);
            }
            else
            {
                fill = new Color(0.36f, 0.42f, 0.44f, 0.22f);
                edge = new Color(0.52f, 0.60f, 0.62f, 0.36f);
            }
        }
        Vector2 center = toScreen(new WorldVector2(sector.CenterX, sector.CenterY));
        Span<Vector2> corners = stackalloc Vector2[6];
        for (int k = 0; k < 6; k++)
        {
            float angle = (30f + 60f * k) * MathF.PI / 180f;
            WorldVector2 cornerWorld = new WorldVector2(
                sector.CenterX + MathF.Cos(angle) * hexRadius,
                sector.CenterY + MathF.Sin(angle) * hexRadius);
            corners[k] = toScreen(cornerWorld);
        }
        for (int k = 0; k < 6; k++)
        {
            AddTriangleFilled(quads, center, corners[k], corners[(k + 1) % 6], fill);
        }
        for (int k = 0; k < 6; k++)
        {
            AddLine(quads, corners[k], corners[(k + 1) % 6], 1.1f, edge);
        }
    }

    /// <summary>
    /// Asteroid fields are drawn as a small deterministic cluster of dust dots instead of a plain
    /// circle, so the overview does not look like rows of identical coins.
    /// </summary>
    private static void AddFieldDust(List<Quad> quads, Vector2 center, float radius, int fieldId, ulong worldSeed)
    {
        uint seed = (uint)(worldSeed & 0xFFFFFFFFUL) ^ (uint)(worldSeed >> 32) ^ (uint)fieldId * 2654435761u;
        int dots = 9 + (int)((uint)fieldId % 4u);
        float dotSize = MathF.Max(1.6f, radius * 0.15f);
        for (int k = 0; k < dots; k++)
        {
            float hr = Hash01(seed, k, fieldId, 11, 97, 1);
            float ha = Hash01(seed, k, fieldId, 11, 97, 2);
            float hs = Hash01(seed, k, fieldId, 11, 97, 3);
            float dist = radius * 0.84f * MathF.Sqrt(hr);
            float angle = ha * MathF.PI * 2f;
            Vector2 dot = new Vector2(center.X + MathF.Cos(angle) * dist, center.Y + MathF.Sin(angle) * dist);
            float size = dotSize * (0.7f + 0.6f * hs);
            Color color = new Color(0.92f, 0.84f, 0.66f, 0.5f + 0.42f * hs);
            AddCircleFilled(quads, dot, size, color, 6);
        }
    }

    private static void AddSectorOutline(Func<WorldVector2, Vector2> toScreen, HexSectorState sector, float hexRadius, List<Quad> quads, Color color, float thickness)
    {
        Span<Vector2> corners = stackalloc Vector2[6];
        for (int k = 0; k < 6; k++)
        {
            float angle = (30f + 60f * k) * MathF.PI / 180f;
            WorldVector2 cornerWorld = new WorldVector2(
                sector.CenterX + MathF.Cos(angle) * hexRadius,
                sector.CenterY + MathF.Sin(angle) * hexRadius);
            corners[k] = toScreen(cornerWorld);
        }
        for (int k = 0; k < 6; k++)
        {
            AddLine(quads, corners[k], corners[(k + 1) % 6], thickness, color);
        }
    }

    private static bool IsSectorVisible(WorldModel world, WorldVector2 pos, float hexRadius)
    {
        HexSectorState? sector = HexSectors.FindSector(world, HexSectors.WorldToHex(pos, hexRadius), includeUnknown: true);
        return sector != null && sector.PlayerVisibility == SectorVisibility.Visible;
    }

    private static bool IsSectorExploredOrVisible(WorldModel world, WorldVector2 pos, float hexRadius)
    {
        HexSectorState? sector = HexSectors.FindSector(world, HexSectors.WorldToHex(pos, hexRadius), includeUnknown: true);
        return sector != null && sector.PlayerVisibility != SectorVisibility.Unknown;
    }

    private static Color PointColor(int factionId)
    {
        if (factionId == 0) return new Color(0.52f, 0.80f, 1f, 1f);
        if (factionId == 1) return new Color(1f, 0.56f, 0.50f, 1f);
        return new Color(0.84f, 0.86f, 0.90f, 1f);
    }

    private static string BodyDisplayName(CelestialBody body)
    {
        string key = MapSelectionInfo.PlanetKeyForRuleId(body.RuleId);
        return key.Length > 0 ? L(key) : L(KeyPrefix + "BodyTitle");
    }

    // ---------------------------------------------------------------- dynamic layer

    private void DrawDynamicLayer(GraphicsManager gfx, WorldModel world, Rect rect, MapCamera camera)
    {
        Vector2 origin = new Vector2(rect.X, rect.Y);
        float t = (float)App.Clock.Time;
        float pulse = 0.5f + 0.5f * MathF.Sin(t * MathF.PI * 2f / 1.3f);
        bool showLabels = (_layers & MapLayerFlags.Labels) != 0;

        Vector2 ToScreen(WorldVector2 w)
        {
            WorldVector2 s = camera.WorldToScreen(w);
            return new Vector2(origin.X + s.X, origin.Y + s.Y);
        }

        // Hover highlight (when not the selected object).
        if (!_hover.IsNone && !_hover.Equals(_selected) && TryGetHighlight(world, camera, _hover, out WorldVector2 hoverPos, out float hoverRadius))
        {
            if (_hover.Kind == MapHitKind.Sector)
            {
                DrawHexHoverOutline(gfx, world, camera, origin, _hover.Q, _hover.R);
            }
            else
            {
                DrawCircleOutlineImmediate(gfx, ToScreen(hoverPos), hoverRadius + 4f, 1.2f, new Color(0.88f, 0.92f, 0.98f, 0.45f), 24);
            }
        }

        // Selection highlight.
        if (!_selected.IsNone && _selectionInfo != null && TryGetHighlight(world, camera, _selected, out WorldVector2 selPos, out float selRadius))
        {
            if (_selected.Kind == MapHitKind.Sector)
            {
                DrawHexSelectionOutline(gfx, world, camera, origin, _selected.Q, _selected.R, 0.6f + 0.4f * pulse);
            }
            else
            {
                Vector2 screen = ToScreen(selPos);
                float diameter = MathF.Max(30f, selRadius * 2f + 16f) * (0.94f + 0.08f * pulse);
                DrawCurNodeRing(gfx, screen, diameter, new Color(RingAccent.R, RingAccent.G, RingAccent.B, 0.72f + 0.28f * pulse));
            }
        }

        // Player marker.
        Vector2 player = GetPlayerPosition(world);
        Vector2 playerScreen = ToScreen(new WorldVector2(player.X, player.Y));
        if (playerScreen.X > rect.Left - 24f && playerScreen.X < rect.Right + 24f && playerScreen.Y > rect.Top - 24f && playerScreen.Y < rect.Bottom + 24f)
        {
            if (_ftlShipSprite != null)
            {
                gfx.SetToMaterial(_ftlShipSprite);
                Quad marker = new Quad(Rect.CenteredOn(playerScreen, new Vector2(22f, 22f)), 0f, _ftlShipSprite);
                marker.SetColor(PlayerMarkerColor);
                gfx.Draw(in marker);
                gfx.SetToMaterial(null);
            }
            else
            {
                gfx.SetToMaterial(null);
                DrawDiscImmediate(gfx, playerScreen, 8f, new Color(0.96f, 0.96f, 0.96f, 1f));
                DrawDiscImmediate(gfx, playerScreen, 3f, new Color(0.08f, 0.09f, 0.12f, 1f));
            }
        }

        if (!showLabels)
        {
            return;
        }

        // Static labels prepared in the cache.
        for (int i = 0; i < _staticLabels.Count; i++)
        {
            LabelEntry entry = _staticLabels[i];
            Color color = new Color(0.86f, 0.90f, 0.96f, 0.92f);
            if (entry.Centered)
            {
                DrawCenteredLabel(gfx, entry.Text, entry.Position, color, 12);
            }
            else
            {
                Font.Default.DrawText(gfx, entry.Text, entry.Position, color, LabelBackdrop, 12, 1f, FontStyle.Regular, 0f, orthographic: false);
            }
        }

        // Selection label.
        if (!_selected.IsNone && _selectionInfo != null && _selectedTitle.Length > 0 && TryGetHighlight(world, camera, _selected, out WorldVector2 selLabelPos, out float selLabelRadius))
        {
            Vector2 screen = ToScreen(selLabelPos);
            float y = _selected.Kind == MapHitKind.Sector ? screen.Y - 18f : screen.Y - selLabelRadius - 26f;
            DrawCenteredLabel(gfx, _selectedTitle, new Vector2(screen.X, y), new Color(1f, 0.93f, 0.80f, 1f), 13);
        }
    }

    private void DrawCurNodeRing(GraphicsManager gfx, Vector2 center, float diameter, Color color)
    {
        if (_curNodeSprite != null)
        {
            gfx.SetToMaterial(_curNodeSprite);
            Quad ring = new Quad(Rect.CenteredOn(center, new Vector2(diameter, diameter)), 0f, _curNodeSprite);
            ring.SetColor(color);
            gfx.Draw(in ring);
            gfx.SetToMaterial(null);
            return;
        }
        DrawCircleOutlineImmediate(gfx, center, diameter * 0.42f, 2f, color, 24);
    }

    private static void DrawHexSelectionOutline(GraphicsManager gfx, WorldModel world, MapCamera camera, Vector2 origin, int q, int r, float alpha)
    {
        HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(q, r), includeUnknown: true);
        if (sector == null)
        {
            return;
        }
        gfx.SetToMaterial(null);
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        Color color = new Color(RingAccent.R, RingAccent.G, RingAccent.B, alpha);
        WorldVector2 prevWorld = HexCorner(sector, hexRadius, 5);
        Vector2 prev = ToScreen(camera, origin, prevWorld);
        for (int k = 0; k < 6; k++)
        {
            Vector2 next = ToScreen(camera, origin, HexCorner(sector, hexRadius, k));
            DrawLineImmediate(gfx, prev, next, 2.6f, color);
            prev = next;
        }
    }

    private static void DrawHexHoverOutline(GraphicsManager gfx, WorldModel world, MapCamera camera, Vector2 origin, int q, int r)
    {
        HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(q, r), includeUnknown: true);
        if (sector == null)
        {
            return;
        }
        gfx.SetToMaterial(null);
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        Color color = new Color(0.88f, 0.92f, 0.98f, 0.5f);
        WorldVector2 prevWorld = HexCorner(sector, hexRadius, 5);
        Vector2 prev = ToScreen(camera, origin, prevWorld);
        for (int k = 0; k < 6; k++)
        {
            Vector2 next = ToScreen(camera, origin, HexCorner(sector, hexRadius, k));
            DrawLineImmediate(gfx, prev, next, 1.4f, color);
            prev = next;
        }
    }

    private static WorldVector2 HexCorner(HexSectorState sector, float hexRadius, int k)
    {
        float angle = (30f + 60f * k) * MathF.PI / 180f;
        return new WorldVector2(sector.CenterX + MathF.Cos(angle) * hexRadius, sector.CenterY + MathF.Sin(angle) * hexRadius);
    }

    private static Vector2 ToScreen(MapCamera camera, Vector2 origin, WorldVector2 world)
    {
        WorldVector2 s = camera.WorldToScreen(world);
        return new Vector2(origin.X + s.X, origin.Y + s.Y);
    }

    private static void DrawCenteredLabel(GraphicsManager gfx, string text, Vector2 anchor, Color color, int pixelSize)
    {
        float width = text.Length * pixelSize * 0.56f;
        Font.Default.DrawText(gfx, text, new Vector2(anchor.X - width * 0.5f, anchor.Y), color, LabelBackdrop, pixelSize, 1f, FontStyle.Regular, 0f, orthographic: false);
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

    // ---------------------------------------------------------------- quad geometry helpers

    private static void AddRect(List<Quad> quads, float x, float y, float w, float h, Color color)
    {
        quads.Add(new Quad(Rect.FromEdges(x, y, x + w, y + h), color));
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

    private static void AddTriangleFilled(List<Quad> quads, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        var va = new Vert(new Vector3(a.X, a.Y, 0f), color);
        var vb = new Vert(new Vector3(b.X, b.Y, 0f), color);
        var vc = new Vert(new Vector3(c.X, c.Y, 0f), color);
        quads.Add(new Quad(va, va, vb, vc));
    }

    private static void AddQuadFilled(List<Quad> quads, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
    {
        AddTriangleFilled(quads, a, b, c, color);
        AddTriangleFilled(quads, a, c, d, color);
    }

    private static void AddCircleFilled(List<Quad> quads, Vector2 center, float radius, Color color, int segments)
    {
        if (radius < 0.5f) return;
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            AddTriangleFilled(quads, center, prev, next, color);
            prev = next;
        }
    }

    private static void AddCircleOutline(List<Quad> quads, Vector2 center, float radius, float thickness, Color color, int segments)
    {
        if (radius < 1f) return;
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.PI * 2f * i / segments;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            AddLine(quads, prev, next, thickness, color);
            prev = next;
        }
    }

    private static void AddDashedCircleOutline(List<Quad> quads, Vector2 center, float radius, float thickness, Color color, int segments)
    {
        if (radius < 1f) return;
        int dashes = Math.Max(8, segments / 2);
        Vector2 prev = new Vector2(center.X + radius, center.Y);
        for (int i = 1; i <= dashes; i++)
        {
            float angle = MathF.PI * 2f * i / dashes;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            Vector2 mid = new Vector2((prev.X + next.X) * 0.5f, (prev.Y + next.Y) * 0.5f);
            Vector2 prevMid = new Vector2((prev.X + mid.X) * 0.5f, (prev.Y + mid.Y) * 0.5f);
            Vector2 nextMid = new Vector2((next.X + mid.X) * 0.5f, (next.Y + mid.Y) * 0.5f);
            AddLine(quads, prevMid, nextMid, thickness, color);
            prev = next;
        }
    }

    private static void AddDiamond(List<Quad> quads, Vector2 center, float half, Color color)
    {
        Vector2 top = new Vector2(center.X, center.Y - half);
        Vector2 right = new Vector2(center.X + half, center.Y);
        Vector2 bottom = new Vector2(center.X, center.Y + half);
        Vector2 left = new Vector2(center.X - half, center.Y);
        AddQuadFilled(quads, top, right, bottom, left, color);
    }

    private static void AddPolygonFilled(List<Quad> quads, Vector2 center, float radius, int sides, float rotationRadians, Color color)
    {
        Vector2 prev = new Vector2(center.X + MathF.Cos(rotationRadians) * radius, center.Y + MathF.Sin(rotationRadians) * radius);
        for (int i = 1; i <= sides; i++)
        {
            float angle = rotationRadians + MathF.PI * 2f * i / sides;
            Vector2 next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            AddTriangleFilled(quads, center, prev, next, color);
            prev = next;
        }
    }

    private static void AddPointMarker(List<Quad> quads, Vector2 center, StrategicPointKind kind, float size, Color color)
    {
        Color halo = new Color(0.02f, 0.03f, 0.05f, 0.78f);
        switch (kind)
        {
            case StrategicPointKind.Station:
                AddRect(quads, center.X - size - 1.5f, center.Y - size - 1.5f, (size + 1.5f) * 2f, (size + 1.5f) * 2f, halo);
                AddRect(quads, center.X - size, center.Y - size, size * 2f, size * 2f, color);
                break;
            case StrategicPointKind.Base:
                AddPolygonFilled(quads, center, size * 1.75f, 3, -MathF.PI / 2f, halo);
                AddPolygonFilled(quads, center, size * 1.4f, 3, -MathF.PI / 2f, color);
                break;
            case StrategicPointKind.Shipyard:
                AddDiamond(quads, center, size * 1.8f, halo);
                AddDiamond(quads, center, size * 1.45f, color);
                break;
            case StrategicPointKind.Hub:
                AddCircleFilled(quads, center, size * 1.6f, halo, 12);
                AddCircleFilled(quads, center, size * 1.25f, color, 12);
                break;
            case StrategicPointKind.Deposit:
                AddRect(quads, center.X - size * 0.75f - 1.2f, center.Y - size * 0.75f - 1.2f, (size * 0.75f + 1.2f) * 2f, (size * 0.75f + 1.2f) * 2f, halo);
                AddRect(quads, center.X - size * 0.75f, center.Y - size * 0.75f, size * 1.5f, size * 1.5f, color);
                AddRect(quads, center.X - size * 0.25f, center.Y - size * 0.25f, size * 0.5f, size * 0.5f, halo);
                break;
            case StrategicPointKind.RadarTower:
                AddPolygonFilled(quads, center, size * 1.75f, 3, MathF.PI / 2f, halo);
                AddPolygonFilled(quads, center, size * 1.4f, 3, MathF.PI / 2f, color);
                AddCircleFilled(quads, center, size * 0.42f, halo, 8);
                break;
            default:
                AddCircleFilled(quads, center, size * 1.6f, halo, 10);
                AddCircleFilled(quads, center, size, color, 10);
                break;
        }
    }

    // ---------------------------------------------------------------- assets

    private static void ResolveGalaxySprites()
    {
        if (_spriteRulesResolved)
        {
            return;
        }
        try
        {
            MapRules rules = GameApp.Rules.GalaxyMap;
            if (rules == null)
            {
                ModEntry.Log("WORLD map asset blocker: GameApp.Rules.GalaxyMap is null");
                return;
            }
            _curNodeSprite = rules.CurNodeSprite;
            _ftlShipSprite = rules.FtlShip;
            _spriteRulesResolved = _curNodeSprite != null && _ftlShipSprite != null;
        }
        catch (Exception ex)
        {
            ModEntry.Log("WORLD map sprite resolve error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// Vanilla star.png is an opaque black square with a small white dot. Convert luminance to alpha
    /// so the dot blends softly over the starfield without painting black squares over the map.
    /// </summary>
    private static ISprite? GetStarSprite()
    {
        const string cacheKey = "star:soft";
        if (TextureCache.TryGetValue(cacheKey, out ISprite? cached))
        {
            return cached;
        }
        ISprite? sprite = null;
        try
        {
            string path = Paths.DataFolder / "backgrounds\\star.png";
            TextureData data = TextureData.LoadFrom(path);
            try
            {
                int width = data.PixelSize.X;
                int height = data.PixelSize.Y;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        IntColor color = data[x, y];
                        int lum = Math.Max(color.R, Math.Max(color.G, color.B));
                        color.A = (byte)lum;
                        color.R = 255;
                        color.G = 255;
                        color.B = 255;
                        data[x, y] = color;
                    }
                }
                Texture? texture = App.Graphics.Textures.Create(data, TextureSampleMode.Linear, TextureUVMode.Clamp, TextureUVMode.Clamp, PerformanceMode.Immutable, null);
                if (texture != null)
                {
                    sprite = texture;
                }
                else
                {
                    ModEntry.LogOnce("WORLD map star texture create failed");
                }
            }
            finally
            {
                data.Dispose();
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map star texture error: " + ex.GetType().Name + ": " + ex.Message);
        }
        // Negative cache: a failed load is retried by the next LogAssetReadiness (map open),
        // not on every cache rebuild during pan/zoom.
        TextureCache[cacheKey] = sprite;
        return sprite;
    }

    private static ISprite? GetPlanetSprite(string ruleId)
    {
        string file = MapSelectionInfo.PlanetSpriteFileForRuleId(ruleId);
        if (file.Length == 0)
        {
            return null;
        }
        return LoadPlanetSprite(file);
    }

    /// <summary>
    /// Loads a vanilla 128x128 planet PNG and replaces its semi-transparent black square backdrop
    /// with a feathered circular alpha mask, so the planet reads as a round body over the starfield
    /// instead of a pasted rectangle. The ringed gas giant keeps bright ring pixels via a luminance mask.
    /// </summary>
    private static ISprite? LoadPlanetSprite(string file)
    {
        string cacheKey = "planet:" + file;
        if (TextureCache.TryGetValue(cacheKey, out ISprite? cached))
        {
            return cached;
        }
        ISprite? sprite = null;
        try
        {
            string path = Paths.DataFolder / ("doodads\\planets\\" + file);
            TextureData data = TextureData.LoadFrom(path);
            try
            {
                int width = data.PixelSize.X;
                int height = data.PixelSize.Y;
                float cx = (width - 1) * 0.5f;
                float cy = (height - 1) * 0.5f;
                bool ringed = file == "planet_gas_ringed.png";
                bool star = file == "planet_sun.png" || file == "planet_mini_sun.png";
                float keepRadius = star ? 62.5f : 53.5f;
                const float feather = 2.5f;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        IntColor color = data[x, y];
                        float dx = x - cx;
                        float dy = y - cy;
                        float dist = MathF.Sqrt(dx * dx + dy * dy);
                        float mask = Math.Clamp((keepRadius - dist) / feather, 0f, 1f);
                        if (ringed && dist > 34f)
                        {
                            float lum = color.R + color.G + color.B;
                            float ringMask = Math.Clamp((lum - 10f) / 26f, 0f, 1f);
                            if (ringMask > mask)
                            {
                                mask = ringMask;
                            }
                        }
                        if (mask <= 0f)
                        {
                            color.A = 0;
                        }
                        else if (mask < 1f)
                        {
                            color.A = (byte)(color.A * mask);
                        }
                        data[x, y] = color;
                    }
                }
                Texture? texture = App.Graphics.Textures.Create(data, TextureSampleMode.Linear, TextureUVMode.Clamp, TextureUVMode.Clamp, PerformanceMode.Immutable, null);
                if (texture != null)
                {
                    sprite = texture;
                }
                else
                {
                    ModEntry.LogOnce("WORLD map planet texture create failed: " + file);
                }
            }
            finally
            {
                data.Dispose();
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map planet texture error (" + file + "): " + ex.GetType().Name + ": " + ex.Message);
        }
        // Negative cache: a failed load is retried only on the next map open (LogAssetReadiness).
        TextureCache[cacheKey] = sprite;
        return sprite;
    }

    private static void LogAssetReadiness()
    {
        ResolveGalaxySprites();
        string[] planetFiles = { "planet_sun.png", "planet_terra.png", "planet_water.png", "planet_alien.png", "planet_rocky.png", "planet_sand.png", "planet_lava.png", "planet_gas.png", "planet_gas_ringed.png", "planet_mini_sun.png" };
        int planetsOk = 0;
        for (int i = 0; i < planetFiles.Length; i++)
        {
            string key = "planet:" + planetFiles[i];
            if (TextureCache.TryGetValue(key, out ISprite? cached) && cached == null)
            {
                TextureCache.Remove(key);
            }
            if (LoadPlanetSprite(planetFiles[i]) != null)
            {
                planetsOk++;
            }
        }
        if (TextureCache.TryGetValue("star:soft", out ISprite? cachedStar) && cachedStar == null)
        {
            TextureCache.Remove("star:soft");
        }
        bool star = GetStarSprite() != null;
        bool sprites = _curNodeSprite != null && _ftlShipSprite != null;
        bool ok = planetsOk == planetFiles.Length && star && sprites;
        ModEntry.Log("WORLD map assets planets=" + planetsOk.ToString(CultureInfo.InvariantCulture) + "/" + planetFiles.Length.ToString(CultureInfo.InvariantCulture)
            + " star=" + (star ? "true" : "false")
            + " sprites=" + (sprites ? "true" : "false")
            + (ok ? " ok" : " BLOCKER"));
    }

    // ---------------------------------------------------------------- installation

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
                    App.Director.PushState(new WarMapGui(game));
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

    // ---------------------------------------------------------------- cache and helper types

    private sealed class Batch
    {
        public readonly ISprite? Material;
        public readonly GraphicsArray<Quad> Quads;

        public Batch(ISprite? material, GraphicsArray<Quad> quads)
        {
            Material = material;
            Quads = quads;
        }
    }

    private readonly struct LabelEntry
    {
        public readonly Vector2 Position;
        public readonly string Text;
        public readonly bool Centered;

        public LabelEntry(Vector2 position, string text, bool centered)
        {
            Position = position;
            Text = text;
            Centered = centered;
        }
    }

    private readonly struct CacheKey : IEquatable<CacheKey>
    {
        private readonly float _x;
        private readonly float _y;
        private readonly float _w;
        private readonly float _h;
        private readonly float _centerX;
        private readonly float _centerY;
        private readonly float _zoom;
        private readonly float _viewW;
        private readonly float _viewH;
        private readonly float _worldRadius;
        private readonly ulong _seed;
        private readonly int _visibilityHash;
        private readonly int _layers;

        public CacheKey(float x, float y, float w, float h, float centerX, float centerY, float zoom,
            float viewW, float viewH, float worldRadius, ulong seed, int visibilityHash, int layers)
        {
            _x = x;
            _y = y;
            _w = w;
            _h = h;
            _centerX = centerX;
            _centerY = centerY;
            _zoom = zoom;
            _viewW = viewW;
            _viewH = viewH;
            _worldRadius = worldRadius;
            _seed = seed;
            _visibilityHash = visibilityHash;
            _layers = layers;
        }

        public bool Equals(CacheKey other)
        {
            return _x == other._x && _y == other._y && _w == other._w && _h == other._h
                && _centerX == other._centerX && _centerY == other._centerY && _zoom == other._zoom
                && _viewW == other._viewW && _viewH == other._viewH && _worldRadius == other._worldRadius
                && _seed == other._seed && _visibilityHash == other._visibilityHash && _layers == other._layers;
        }

        public override bool Equals(object? obj) => obj is CacheKey other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(_x, _y, _w, _h, _centerX, _centerY, _zoom, HashCode.Combine(_viewW, _viewH, _worldRadius, _seed, _visibilityHash, _layers));
        }
    }
}
