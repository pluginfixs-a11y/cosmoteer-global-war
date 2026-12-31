using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer;
using Cosmoteer.GalaxyMap;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Cosmoteer.Game.Multiplayer.MPInputs;
using Cosmoteer.Gui;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Cosmoteer.Nebulas;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Simulation;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Events;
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
    private const float SectionGap = 6f;
    private const float OuterInset = 12f;
    private const float DragThresholdPixels = 4f;
    private const float LabelZoomBodies = 0.9f;
    private const float LabelZoomFields = 2.4f;
    private const float LabelZoomKeyPoints = 2.5f;
    private const float LabelZoomAllPoints = 4.0f;
    private const float WheelEpsilon = 0.0001f;
    private const float SlowPhaseThresholdMs = 25f;
    private const double LogicalRefreshSeconds = 0.25;
    private const float HeadingLogIntervalSec = 0.5f;
    private const int PrioritySelected = 100;
    private const int PriorityTarget = 90;
    private const int PriorityBody = 40;
    private const int PriorityKeyPoint = 30;
    private const int PriorityPoint = 20;
    private const int PriorityField = 10;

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
    private static readonly Color FieldEdgeColor = new Color(0.82f, 0.74f, 0.55f, 0.58f);
    private static readonly Color RouteLineColor = new Color(0.85f, 0.90f, 1.0f, 0.55f);
    private static readonly Color OrderMarkerColor = new Color(0.95f, 0.85f, 0.45f, 0.92f);

    private static readonly ConditionalWeakTable<GameGui, Widget> InstalledButtons = new ConditionalWeakTable<GameGui, Widget>();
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
    private bool _inspectorUrgent;
    private string _lastInspectorLanguage = "";
    private double _lastInspectorRebuildLogical = double.NaN;
    private MapSelectionInfo? _selectionInfo;
    private string _selectedTitle = "";
    private MapHit _selected = MapHit.None;
    private MapHit _hover = MapHit.None;
    // 030: hover hit-test is throttled (20 Hz or immediately on camera change) instead of every frame;
    // the player-ship lookup is cached briefly (it scans all sim ships).
    private long _hoverHitNextAtMs;
    private float _hoverHitZoom = float.NaN;
    private float _hoverHitCenterX = float.NaN;
    private float _hoverHitCenterY = float.NaN;
    private Ship? _playerShipCache;
    private long _playerShipCacheMs;
    private bool _playerShipScanned;
    private int _lastSeenVisibilityHash;

    private bool _dragging;
    private bool _dragMoved;
    private Vector2 _pressMouse;
    private Vector2 _lastMouse;

    private bool _orderTargetValid;
    private WorldVector2 _orderTarget;
    private string _orderTargetLabel = "";
    private bool _showSelectedLabel = true;
    private bool _showOrderLabel = true;
    private readonly List<WorldVector2> _routePoints = new List<WorldVector2>();
    private double _lastHeadingLogAt = -10.0;
    private long _lastSeenEventId;
    private long _strategyHashTick = long.MinValue;
    private long _strategyHashEventId = long.MinValue;
    private StrategyState? _strategyHashRef;
    private int _strategyHashValue;
    private int _lastSeenStrategyMapHash;
    private bool _strategyMapHashSeen;
    private StrategyState? _lastSeenStrategyRef;
    private double _visibilityHashLogical = double.NaN;
    private int _visibilityHashValue;
    private bool _visibilityHashValid;
    private int _strategyInstanceRevision;
    private readonly Dictionary<string, double> _lastSlowLogAt = new Dictionary<string, double>(StringComparer.Ordinal);

    // Static layer (backdrop/stars/base world/fields/bodies/labels): key has no strategy hash.
    private readonly List<Batch> _backBatches = new List<Batch>();
    private readonly List<Batch> _worldBatches = new List<Batch>();
    private readonly List<Batch> _bodyBatches = new List<Batch>();
    // Dynamic layer (visible sector control, radar rings, station/point markers): rebuilt on strategy changes.
    private readonly List<Batch> _dynamicSectorBatches = new List<Batch>();
    private readonly List<Batch> _dynamicRadarBatches = new List<Batch>();
    private readonly List<Batch> _dynamicMarkerBatches = new List<Batch>();
    private readonly List<LabelEntry> _staticLabels = new List<LabelEntry>();
    private readonly List<LabelEntry> _pendingLabels = new List<LabelEntry>();
    private bool _cacheValid;
    private bool _labelsDirty = true;
    private CacheKey _cacheKey;
    private bool _dynamicCacheValid;
    private DynamicCacheKey _dynamicCacheKey;
    private DynamicGeometryKey _dynamicGeometryKey;
    private bool _dynamicGeometryValid;
    private List<Quad>?[]? _sectorQuads;
    private SectorVisual[]? _sectorVisuals;
    private int _lastDynamicHexesRebuilt;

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
        _mapWidget.Bottom = 0f;
        _mapWidget.Components.Add(new WidgetDelegatedRenderer(OnRenderMap, _mapWidget));
        _frame.AddChild(_mapWidget);

        _inspectorWidget = new LayoutBox();
        _inspectorWidget.NineSlice.Flags = NineSliceFlags.None;
        _inspectorWidget.AnchorRect = AnchorPresets.RightStretch;
        _inspectorWidget.Left = -RightPanelWidth;
        _inspectorWidget.Top = TopBarHeight + SectionGap;
        _inspectorWidget.Right = 0f;
        _inspectorWidget.Bottom = 0f;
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

        WidgetRules.AddDialogTweens(this);
        WidgetRules.AddBlur(_frame);

        ((IFrameEvents)this).BeforeFrameInput += OnBeforeFrameInput;
        // T21: language switch rebuilds the inspector strings and preloads glyphs for the new language.
        _lastInspectorLanguage = CurrentLanguageId();
        WeakEventHandler.SubscribeStatic<EventArgs>(typeof(Strings), "LanguageLoaded", OnLanguageChanged);

        LogAssetReadiness();
        PreloadLabelGlyphs();
        _inspectorDirty = false;
        _lastSeenEventId = GetStrategy()?.LastEventId ?? 0;
        _strategyMapHashSeen = false;
        RebuildInspector();
        RestoreExistingOrder();

        float radius = GetWorld()?.RadiusMeters ?? 0f;
        WorldPerfProbe.Cancel("map-closed");
        WorldPerfProbe.Begin("map-open", radius);
        ModEntry.Log("WORLD map opened radius=" + radius.ToString("0", CultureInfo.InvariantCulture));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        _inspectorDirty = true;
        _inspectorUrgent = true;
        PreloadLabelGlyphs();
    }

    public override void PoppedDelayed()
    {
        base.PoppedDelayed();
        ((IFrameEvents)this).BeforeFrameInput -= OnBeforeFrameInput;
        try
        {
            WeakEventHandler.UnsubscribeStatic<EventArgs>(typeof(Strings), "LanguageLoaded", OnLanguageChanged);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map language unsubscribe error: " + ex.GetType().Name + ": " + ex.Message);
        }
        _orderTargetValid = false;
        _orderTargetLabel = "";
        _routePoints.Clear();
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
        title.Width = 162f;
        title.Height = 34f;
        title.TextProvider = Strings.KeyString(KeyPrefix + "Title");
        title.TextRenderer.FontSize = 20;
        title.TextRenderer.Color = TextAccent;
        title.TextRenderer.HAlignment = HAlignment.Left;
        title.TextRenderer.VAlignment = VAlignment.Center;
        title.TextRenderer.Padding = new Borders(6f, 0f, 0f, 0f);
        title.TextRenderer.XmlFormatting = false;
        bar.AddChild(title);

        bar.AddChild(MakeButton("ZoomOut", 34f, () => ZoomBySteps(-1f), KeyPrefix + "ZoomOutTip"));
        bar.AddChild(MakeButton("ZoomIn", 34f, () => ZoomBySteps(1f), KeyPrefix + "ZoomInTip"));
        bar.AddChild(MakeButton("ToShip", 104f, CenterOnShip, KeyPrefix + "ToShipTip"));
        bar.AddChild(MakeToggle("LayerSectors", MapLayerFlags.Sectors, true));
        bar.AddChild(MakeToggle("LayerTunnels", MapLayerFlags.Tunnels, true));
        bar.AddChild(MakeToggle("LayerRadar", MapLayerFlags.Radar, false));
        bar.AddChild(MakeToggle("LayerLabels", MapLayerFlags.Labels, true));
        bar.AddChild(MakeButton("Close", 78f, CloseDialog, null));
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

    private GlobalWar.Core.Strategy.StrategyState? GetStrategy()
    {
        return (_game?.Mode as GlobalWarGameModeManager)?.State.Strategy;
    }

    /// <summary>Simulation logical time: frozen on pause, scaled by game speed.</summary>
    private double LogicalSeconds()
    {
        return _game?.Sim?.LogicalTime.Seconds ?? 0.0;
    }

    private static string CurrentLanguageId()
    {
        try
        {
            return Strings.CurrentLanguage.ID ?? "";
        }
        catch
        {
            return "";
        }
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
        return hash;
    }

    /// <summary>Cached per (strategy instance, Tick, LastEventId): avoids hashing all sectors/stations every frame.</summary>
    private int StrategyMapHashCached(StrategyState? strategy)
    {
        if (strategy == null)
        {
            if (_strategyHashRef != null)
            {
                _strategyHashRef = null;
                _strategyInstanceRevision++;
            }
            return 0;
        }
        if (ReferenceEquals(strategy, _strategyHashRef)
            && strategy.Tick == _strategyHashTick
            && strategy.LastEventId == _strategyHashEventId)
        {
            return _strategyHashValue;
        }
        if (!ReferenceEquals(strategy, _strategyHashRef))
        {
            _strategyInstanceRevision++;
        }
        _strategyHashRef = strategy;
        _strategyHashTick = strategy.Tick;
        _strategyHashEventId = strategy.LastEventId;
        _strategyHashValue = StrategyMapHash(strategy);
        return _strategyHashValue;
    }

    /// <summary>
    /// H4-m3: fog/control visibility hash is polled on the logical refresh interval (0.25 s of sim time),
    /// not on every input/render frame. A time rollback (load/new game) forces a fresh computation.
    /// </summary>
    private int EnsureVisibilityHash(WorldModel world, double logicalNow)
    {
        if (!_visibilityHashValid || RefreshDue(_visibilityHashLogical, logicalNow))
        {
            _visibilityHashLogical = logicalNow;
            _visibilityHashValue = VisibilityHash(world);
            _visibilityHashValid = true;
        }
        return _visibilityHashValue;
    }

    private static bool RefreshDue(double lastLogical, double logicalNow)
    {
        return double.IsNaN(lastLogical) || logicalNow < lastLogical || logicalNow - lastLogical >= LogicalRefreshSeconds;
    }

    /// <summary>Rebuilds the stored inspector data for the current selection after a strategy change.</summary>
    private void RefreshSelectionInfo(WorldModel world)
    {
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
            _labelsDirty = true;
            return;
        }
        string nextTitle = BuildTitle(info);
        // Rebuild the inspector only when the selected object actually changed (a battle in another
        // sector still changes the global strategy hash every second; no scroll reset/alloc churn).
        if (_selectionInfo != null && _selectedTitle == nextTitle
            && string.Equals(_selectionInfo.DebugSummary(), info.DebugSummary(), StringComparison.Ordinal)
            && SameDescription(_selectionInfo.Description, info.Description))
        {
            return;
        }
        _selectionInfo = info;
        _selectedTitle = nextTitle;
        _inspectorDirty = true;
        _labelsDirty = true;
    }

    /// <summary>Full description equality: DebugSummary only carries the key, not the localized args.</summary>
    private static bool SameDescription(MapDescription? a, MapDescription? b)
    {
        if (a == null && b == null)
        {
            return true;
        }
        if (a == null || b == null)
        {
            return false;
        }
        return string.Equals(a.Key, b.Key, StringComparison.Ordinal)
            && string.Equals(a.SecondKey, b.SecondKey, StringComparison.Ordinal)
            && SameArgs(a.Args, b.Args)
            && SameArgs(a.SecondArgs, b.SecondArgs);
    }

    private static bool SameArgs(string[]? a, string[]? b)
    {
        if (a == null && b == null)
        {
            return true;
        }
        if (a == null || b == null || a.Length != b.Length)
        {
            return false;
        }
        for (int i = 0; i < a.Length; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Stage 6 dynamic map state (sector control/owner, station owner/alive): part of the render cache key
    /// so captures, resettlements and capitulation repaint the map on the next frame.
    /// </summary>
    private static int StrategyMapHash(StrategyState? strategy)
    {
        if (strategy == null)
        {
            return 0;
        }
        int hash = unchecked((int)2166136261u);
        for (int i = 0; i < strategy.Sectors.Count; i++)
        {
            SectorState s = strategy.Sectors[i];
            hash = unchecked(hash * 16777619) ^ s.Q;
            hash = unchecked(hash * 16777619) ^ s.R;
            hash = unchecked(hash * 16777619) ^ s.OwnerFactionId;
            hash = unchecked(hash * 16777619) ^ BitConverter.SingleToInt32Bits(s.ControlA);
            hash = unchecked(hash * 16777619) ^ BitConverter.SingleToInt32Bits(s.ControlB);
        }
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord station = strategy.Stations[i];
            hash = unchecked(hash * 16777619) ^ station.Id;
            hash = unchecked(hash * 16777619) ^ station.FactionId;
            hash = unchecked(hash * 16777619) ^ (station.DestroyedAtTick > 0 || station.Health <= 0f ? 0 : 1);
            if (station.StrategicPointId.HasValue)
            {
                hash = unchecked(hash * 16777619) ^ station.StrategicPointId.Value;
            }
        }
        // 018 (F13): capitulation changes MapDescriptions.Relation (enemy -> neutral) even when the
        // loser has no stations left, so the flags must invalidate the dynamic map/inspector cache.
        if (strategy.War != null)
        {
            hash = unchecked(hash * 16777619) ^ (strategy.War.CoalitionACapitulated ? 1 : 0);
            hash = unchecked(hash * 16777619) ^ (strategy.War.CoalitionBCapitulated ? 1 : 0);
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
                // Bugfix (iceman-10 minor): ToggleMap/Esc must still close the map when the world is
                // temporarily unavailable.
                if (Inputs.Game.ToggleMap.WasPressed || Inputs.General.Cancel.WasPressed)
                {
                    CloseDialog();
                }
                return;
            }
            // T21 fallback: also detect a language change by comparing the current language id each frame.
            string language = CurrentLanguageId();
            if (!string.Equals(language, _lastInspectorLanguage, StringComparison.Ordinal))
            {
                _lastInspectorLanguage = language;
                _inspectorDirty = true;
                _inspectorUrgent = true;
                PreloadLabelGlyphs();
            }
            double logicalNow = LogicalSeconds();
            StrategyState? currentStrategy = GetStrategy();
            long eventId = currentStrategy?.LastEventId ?? 0;
            if (eventId != _lastSeenEventId)
            {
                _lastSeenEventId = eventId;
                // 018 (F14): with a selected object the events block is not shown; RefreshSelectionInfo
                // already marks the inspector dirty when the selected object's data actually changes.
                if (_selectionInfo == null)
                {
                    _inspectorDirty = true;
                }
            }
            // Rebuild the stored selection info when sector/station ownership or control changes
            // (battles can shift control without a new event; the cached strategy hash covers both).
            // A replaced strategy object (load/new game) also refreshes even if the hash collides.
            int strategyHash = StrategyMapHashCached(currentStrategy);
            if (!_strategyMapHashSeen || !ReferenceEquals(currentStrategy, _lastSeenStrategyRef) || strategyHash != _lastSeenStrategyMapHash)
            {
                _strategyMapHashSeen = true;
                _lastSeenStrategyRef = currentStrategy;
                _lastSeenStrategyMapHash = strategyHash;
                RefreshSelectionInfo(world);
            }
            // H4-m3: strategy/event churn only marks the inspector dirty; the widget rebuild runs at most
            // once per 0.25 s of logical time (direct user selection stays immediate, even while paused).
            if (_inspectorDirty && (_inspectorUrgent || RefreshDue(_lastInspectorRebuildLogical, logicalNow)))
            {
                bool urgent = _inspectorUrgent;
                var sw = Stopwatch.StartNew();
                try
                {
                    RebuildInspector();
                    _inspectorDirty = false;
                    _inspectorUrgent = false;
                    _lastInspectorRebuildLogical = logicalNow;
                }
                catch (Exception ex)
                {
                    // Keep dirty/urgent flags for the next refresh window, but do not crash the map frame.
                    _inspectorUrgent = urgent;
                    ModEntry.LogOnce("WORLD map inspector error: " + ex.GetType().Name + ": " + ex.Message);
                }
                sw.Stop();
                LogSlow("inspector", sw.Elapsed.TotalMilliseconds, "lines=" + _inspectorScroll.Children.Count.ToString(CultureInfo.InvariantCulture));
            }

            int visibilityHash = EnsureVisibilityHash(world, logicalNow);
            if (visibilityHash != _lastSeenVisibilityHash)
            {
                _lastSeenVisibilityHash = visibilityHash;
                OnWorldVisibilityMaybeChanged(world);
            }

            Vector2 mouse = UIMouseLocation;
            // The war map dialog covers the vanilla top bar; route clicks on the vanilla map button
            // (same icon/size/position) and the ToggleMap hotkey to closing this dialog.
            if (Inputs.Game.ToggleMap.WasPressed)
            {
                CloseDialog();
                return;
            }
            if (Inputs.General.UIClick.WasPressed && _game.Gui != null && _game.Gui.ToggleMapButton != null
                && _game.Gui.ToggleMapButton.ScreenRect.Contains(mouse))
            {
                CloseDialog();
                return;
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

            UpdateHeadingLog();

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

            bool overMap = mapRect.Contains(mouse);

            float wheel = Inputs.View.UIWheelZoom;
            if (overMap && MathF.Abs(wheel) > WheelEpsilon)
            {
                var local = new Vector2(mouse.X - mapRect.X, mouse.Y - mapRect.Y);
                camera.ZoomAt(new WorldVector2(local.X, local.Y), MathF.Sign(wheel));
            }

            if (Inputs.General.UIAltClick.WasPressed && overMap && !_dragging)
            {
                var sw = Stopwatch.StartNew();
                IssueOrder(world, camera, mapRect, mouse);
                sw.Stop();
                LogSlow("order", sw.Elapsed.TotalMilliseconds, "");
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
                        var sw = Stopwatch.StartNew();
                        ApplySelection(world, hit);
                        sw.Stop();
                        LogSlow("select", sw.Elapsed.TotalMilliseconds, "kind=" + hit.Kind);
                    }
                }
            }

            if (!_dragging && overMap)
            {
                // Long milliseconds, not float seconds: at OS uptime >= 12 days float ULP (0.125 s) swallowed the throttle.
                long hoverNowMs = Environment.TickCount64;
                bool cameraChanged = camera.Zoom != _hoverHitZoom || camera.CenterX != _hoverHitCenterX || camera.CenterY != _hoverHitCenterY;
                if (cameraChanged || hoverNowMs >= _hoverHitNextAtMs)
                {
                    var local = new Vector2(mouse.X - mapRect.X, mouse.Y - mapRect.Y);
                    _hover = MapHitTest.Hit(world, camera, new WorldVector2(local.X, local.Y));
                    _hoverHitNextAtMs = hoverNowMs + 100;
                    _hoverHitZoom = camera.Zoom;
                    _hoverHitCenterX = camera.CenterX;
                    _hoverHitCenterY = camera.CenterY;
                }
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

    private Ship? FindPlayerShip()
    {
        if (_game.Sim == null)
        {
            return null;
        }
        long nowMs = Environment.TickCount64;
        if (_playerShipScanned && nowMs - _playerShipCacheMs < 150)
        {
            Ship? cached = _playerShipCache;
            if (cached == null) return null; // negative cache: Observer/DevShow has no local ship
            try
            {
                if (!cached.IsDisposed && cached.ExistsInSim(_game.Sim)) return cached;
            }
            catch
            {
                // fall through to a fresh scan
            }
        }
        foreach (Ship ship in _game.Sim.Ships)
        {
            if (ship.IsLocalPlayerShip)
            {
                _playerShipCache = ship;
                _playerShipCacheMs = nowMs;
                _playerShipScanned = true;
                return ship;
            }
        }
        _playerShipCache = null;
        _playerShipCacheMs = nowMs;
        _playerShipScanned = true;
        return null;
    }

    private void UpdateHeadingLog()
    {
        double now = Environment.TickCount64 * 0.001;
        if (now - _lastHeadingLogAt < HeadingLogIntervalSec)
        {
            return;
        }
        _lastHeadingLogAt = now;
        Ship? ship = FindPlayerShip();
        if (ship == null)
        {
            return;
        }
        Vector2 pos = ship.DetWorldCenter;
        Vector2 vel = ship.Physics?.Body?.LinearVelocity ?? Vector2.Zero;
        float rot = (float)ship.DetWorldFlightDirection;
        ModEntry.Log("WORLD map heading x=" + pos.X.ToString("0", CultureInfo.InvariantCulture)
            + " y=" + pos.Y.ToString("0", CultureInfo.InvariantCulture)
            + " vx=" + vel.X.ToString("0", CultureInfo.InvariantCulture)
            + " vy=" + vel.Y.ToString("0", CultureInfo.InvariantCulture)
            + " rot=" + rot.ToString("0.000", CultureInfo.InvariantCulture));
    }

    private void LogSlow(string phase, double ms, string extra)
    {
        if (ms < SlowPhaseThresholdMs)
        {
            return;
        }
        double now = Environment.TickCount64 * 0.001;
        if (_lastSlowLogAt.TryGetValue(phase, out double last) && now - last < 1.0)
        {
            return;
        }
        _lastSlowLogAt[phase] = now;
        ModEntry.Log("WORLD map slow phase=" + phase + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture)
            + " batches=" + TotalBatchCount().ToString(CultureInfo.InvariantCulture)
            + " labels=" + _staticLabels.Count.ToString(CultureInfo.InvariantCulture)
            + (extra.Length > 0 ? " " + extra : ""));
    }

    private int TotalBatchCount()
    {
        return _backBatches.Count + _worldBatches.Count + _bodyBatches.Count
            + _dynamicSectorBatches.Count + _dynamicRadarBatches.Count + _dynamicMarkerBatches.Count;
    }

    /// <summary>
    /// Shows the ship's current autopilot destination and route when the map opens, so a move
    /// order issued earlier (from the map or from the ship view) is visible straight away.
    /// </summary>
    private void RestoreExistingOrder()
    {
        SimRoot? sim = _game.Sim;
        Ship? ship = FindPlayerShip();
        if (sim == null || ship == null)
        {
            return;
        }
        if (!(ship.Commands.CurDisplayedCommand is MoveCommand move) || !move.Location.HasValue)
        {
            return;
        }
        Vector2 loc = move.Location.Value;
        if (float.IsNaN(loc.X) || float.IsNaN(loc.Y) || float.IsInfinity(loc.X) || float.IsInfinity(loc.Y))
        {
            return;
        }
        var targetVec = new Vector2(loc.X, loc.Y);
        _orderTargetValid = true;
        _orderTarget = new WorldVector2(targetVec.X, targetVec.Y);
        _orderTargetLabel = L(KeyPrefix + "OrderTarget") + " " + MapDescriptions.Km((ship.DetWorldCenter - targetVec).Length) + " " + L(KeyPrefix + "UnitKm");
        _routePoints.Clear();
        string pathInfo = ComputeRoute(sim, ship, move, targetVec);
        _labelsDirty = true;
        ModEntry.Log("WORLD map order restored x=" + targetVec.X.ToString("0", CultureInfo.InvariantCulture)
            + " y=" + targetVec.Y.ToString("0", CultureInfo.InvariantCulture) + " " + pathInfo);
    }

    private void IssueOrder(WorldModel world, MapCamera camera, Rect mapRect, Vector2 mouse)
    {
        SimRoot? sim = _game.Sim;
        if (sim == null)
        {
            ModEntry.Log("WORLD map order rejected reason=no-sim");
            return;
        }
        if (_game.NetManager == null)
        {
            ModEntry.Log("WORLD map order rejected reason=no-netmanager");
            return;
        }
        var local = new Vector2(mouse.X - mapRect.X, mouse.Y - mapRect.Y);
        MapHit hit = MapHitTest.Hit(world, camera, new WorldVector2(local.X, local.Y));
        WorldVector2 freePoint = camera.ScreenToWorld(new WorldVector2(local.X, local.Y));
        if (!MapOrder.TryResolveTarget(world, hit, freePoint, out WorldVector2 target))
        {
            ModEntry.Log("WORLD map order rejected reason=outside-or-missing kind=" + hit.Kind);
            return;
        }
        bool objectTarget = hit.Kind == MapHitKind.Point || hit.Kind == MapHitKind.Body
            || hit.Kind == MapHitKind.Field || hit.Kind == MapHitKind.Tunnel;

        var ships = new List<Ship>();
        foreach (Ship ship in sim.PlayerInput.SelectedCommandExecutableShips)
        {
            AddOrderShip(sim, ship, ships);
        }
        if (ships.Count == 0)
        {
            foreach (Ship ship in sim.Ships.LocalPlayerShips)
            {
                AddOrderShip(sim, ship, ships);
            }
        }
        if (ships.Count == 0)
        {
            ModEntry.Log("WORLD map order rejected reason=no-ships");
            return;
        }

        var targetVec = new Vector2(target.X, target.Y);
        var commands = new List<Command>();
        var commandShips = new List<Ship>();
        for (int i = 0; i < ships.Count; i++)
        {
            Ship ship = ships[i];
            MoveCommand command = new MoveCommand(ship, ship.Commands.AllocLocalCommandID(), targetVec, null,
                Command.GetDesiredCollisionAvoidanceFlags(), isTentative: false);
            if (command.IsValid())
            {
                commands.Add(command);
                commandShips.Add(ship);
            }
        }
        if (commands.Count == 0)
        {
            ModEntry.Log("WORLD map order rejected reason=invalid-command");
            return;
        }
        var input = new MPEnqueueCommandsInput(commands, append: false, playLocalSound: true);
        bool allow = _game.Mode != null && _game.Mode.AllowMPInput(input, _game.LocalPlayerIndex, _game.NetManager.LocalPlayerID);
        if (!allow)
        {
            ModEntry.Log("WORLD map order rejected reason=mp-disallowed ships=" + commands.Count.ToString(CultureInfo.InvariantCulture));
            return;
        }
        _game.NetManager.EnqueueInput(input);
        if (objectTarget)
        {
            ApplySelection(world, hit);
        }

        _orderTargetValid = true;
        _orderTarget = target;
        _orderTargetLabel = "";
        _labelsDirty = true;
        _routePoints.Clear();
        // Route preview: same pathfinder call as the autopilot (Command.cs:1398-1419), once per order.
        // The route command must belong to the ship we preview for (avoidable-doodad tags are per command).
        Ship routeShip = PickRouteShip(ships, targetVec);
        Command? routeCommand = null;
        for (int i = 0; i < commandShips.Count; i++)
        {
            if (ReferenceEquals(commandShips[i], routeShip))
            {
                routeCommand = commands[i];
                break;
            }
        }
        if (routeCommand == null)
        {
            // The chosen ship had no valid command: preview with the first valid pair so the ship and
            // its command match (avoidable-doodad tags are per command).
            routeShip = commandShips[0];
            routeCommand = commands[0];
            ModEntry.LogOnce("WORLD map route ship fallback (chosen ship has no valid command)");
        }
        var routeSw = Stopwatch.StartNew();
        string pathInfo = ComputeRoute(sim, routeShip, routeCommand, targetVec);
        routeSw.Stop();
        if (_orderTargetValid)
        {
            float distMeters = (routeShip.DetWorldCenter - targetVec).Length;
            _orderTargetLabel = L(KeyPrefix + "OrderTarget") + " " + MapDescriptions.Km(distMeters) + " " + L(KeyPrefix + "UnitKm");
            _labelsDirty = true;
        }
        ModEntry.Log("WORLD map order ships=" + commands.Count.ToString(CultureInfo.InvariantCulture)
            + " target=" + (objectTarget ? "Point" : "Free")
            + " x=" + target.X.ToString("0", CultureInfo.InvariantCulture)
            + " y=" + target.Y.ToString("0", CultureInfo.InvariantCulture)
            + " allow=true pathMs=" + routeSw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)
            + " " + pathInfo);
    }

    private static void AddOrderShip(SimRoot sim, Ship ship, List<Ship> ships)
    {
        if (ship == null || !ship.ExistsInSim(sim) || !ship.Commands.CanExecuteCommandsFromLocalPlayer || ships.Contains(ship))
        {
            return;
        }
        ships.Add(ship);
    }

    private static Ship PickRouteShip(List<Ship> ships, Vector2 target)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (ships[i].IsLocalPlayerShip)
            {
                return ships[i];
            }
        }
        Ship best = ships[0];
        float bestDistance = (best.DetWorldCenter - target).LengthSquared;
        for (int i = 1; i < ships.Count; i++)
        {
            float distance = (ships[i].DetWorldCenter - target).LengthSquared;
            if (distance < bestDistance)
            {
                best = ships[i];
                bestDistance = distance;
            }
        }
        return best;
    }

    private string ComputeRoute(SimRoot sim, Ship ship, Command command, Vector2 target)
    {
        try
        {
            if (sim.Nebulas == null)
            {
                return "path=no-nebulas";
            }
            bool isHuman = ship.IsHumanPlayerShip;
            NebulaTypeRules? dominant = sim.Nebulas.GetDominantInsideType(target, NebulaFeatherType.LogicalFeather, 0f, isHuman)?.TypeRules;
            IReadOnlyCollection<NebulaTypeRules>? treatAsPassable = dominant != null ? new[] { dominant } : null;
            var tris = new List<TriCoord>();
            float distance = sim.Nebulas.FindShortestPath(ship.DetWorldCenter, target, tris, out bool avoided,
                onlyIfExplored: isHuman, treatAsPassable: treatAsPassable, avoidDoodadTags: command.Rules.AvoidableDoodadTags);
            if (float.IsPositiveInfinity(distance) || float.IsNaN(distance))
            {
                return "path=unreachable avoided=" + (avoided ? "true" : "false");
            }
            var raw = new List<WorldVector2>(Math.Min(tris.Count + 2, 512));
            float triangleSize = sim.Nebulas.TriangleSize;
            Vector2 startPos = ship.DetWorldCenter;
            raw.Add(new WorldVector2(startPos.X, startPos.Y));
            // Same as the autopilot (Command.cs:1418-1434): the first triangle in the result is
            // the start triangle, the line starts at the ship itself.
            for (int i = 1; i < tris.Count && i < 510; i++)
            {
                Vector2 center = tris[i].Center * triangleSize;
                raw.Add(new WorldVector2(center.X, center.Y));
            }
            raw.Add(new WorldVector2(target.X, target.Y));
            List<WorldVector2> simplified = MapOrder.SimplifyPath(raw, 1f);
            _routePoints.Clear();
            int maxPoints = 400;
            if (simplified.Count > maxPoints)
            {
                for (int i = 0; i < maxPoints - 1; i++)
                {
                    int index = (int)((long)i * (simplified.Count - 1) / (maxPoints - 1));
                    _routePoints.Add(simplified[index]);
                }
                _routePoints.Add(simplified[simplified.Count - 1]);
            }
            else
            {
                _routePoints.AddRange(simplified);
            }
            return "avoided=" + (avoided ? "true" : "false") + " nodes=" + _routePoints.Count.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map route error: " + ex.GetType().Name + ": " + ex.Message);
            return "path=error";
        }
    }

    private void OnWorldVisibilityMaybeChanged(WorldModel world)
    {
        // Hover is recomputed against the updated world in the same input frame (hit test below);
        // no need to drop it on any visibility hash change.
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
            _inspectorUrgent = true;
            ModEntry.Log("WORLD map select kind=None reason=visibility");
            return;
        }
        HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(_selected.Q, _selected.R), includeUnknown: true);
        bool visible = sector != null && sector.PlayerVisibility == SectorVisibility.Visible;
        _selected = new MapHit(_selected.Kind, _selected.Id, _selected.Q, _selected.R, visible);
        _selectionInfo = info;
        _selectedTitle = BuildTitle(info);
        _inspectorDirty = true;
        _cacheValid = false;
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
        Ship? ship = FindPlayerShip();
        float rot = ship != null ? (float)ship.DetWorldFlightDirection : 0f;
        ModEntry.Log("WORLD map camera ship x=" + player.X.ToString("0", CultureInfo.InvariantCulture)
            + " y=" + player.Y.ToString("0", CultureInfo.InvariantCulture)
            + " zoom=" + camera.Zoom.ToString("0.00", CultureInfo.InvariantCulture)
            + " rot=" + rot.ToString("0.000", CultureInfo.InvariantCulture));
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
        _inspectorUrgent = true;
        // Selection only changes the label layout and dynamic highlight, not the world quads/sprites.
        _labelsDirty = true;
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
        _inspectorUrgent = true;
        _labelsDirty = true;
        ModEntry.Log("WORLD map select kind=None");
    }

    private void SelectPointById(WorldModel world, int pointId)
    {
        StrategicPoint? point = MapSelectionInfo.FindPoint(world, pointId);
        if (point == null)
        {
            return;
        }
        MapSelectionInfo? info = MapSelectionInfo.BuildPointInfo(world, point, GetStrategy());
        if (info == null)
        {
            return;
        }
        ApplySelection(world, new MapHit(MapHitKind.Point, point.Id, info.Q, info.R, true));
    }

    private MapSelectionInfo? BuildInfoForHit(WorldModel world, MapHit hit)
    {
        StrategyState? strategy = GetStrategy();
        switch (hit.Kind)
        {
            case MapHitKind.Sector:
            {
                HexSectorState? sector = HexSectors.FindSector(world, new HexCoord(hit.Q, hit.R), includeUnknown: true);
                return sector == null ? null : MapSelectionInfo.BuildSectorInfo(world, sector, strategy);
            }
            case MapHitKind.Point:
            {
                StrategicPoint? point = MapSelectionInfo.FindPoint(world, hit.Id);
                return point == null ? null : MapSelectionInfo.BuildPointInfo(world, point, strategy);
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
            AddInspectorEvents();
            return;
        }
        AddInspectorLabel(BuildTitle(info), 20, TextMain);
        if (info.StatusKey.Length > 0)
        {
            AddInspectorLabel(L(info.StatusKey), 14, TextAccent);
        }
        if (info.Description != null && info.Description.Key.Length > 0)
        {
            string first = FormatDescription(info.Description.Key, info.Description.Args);
            if (first.Length > 0)
            {
                AddInspectorLabel(first, 16, TextMain);
            }
            if (info.Description.SecondKey.Length > 0)
            {
                string second = FormatDescription(info.Description.SecondKey, info.Description.SecondArgs);
                if (second.Length > 0)
                {
                    AddInspectorLabel(second, 15, TextMain);
                }
            }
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
        if (info.Points.Count > 0)
        {
            AddInspectorLabel(L(KeyPrefix + "SectionPoints"), 14, TextMuted);
            for (int i = 0; i < info.Points.Count; i++)
            {
                MapInfoPointEntry entry = info.Points[i];
                string text = L(entry.KindKey) + ", " + L(entry.FactionKey);
                if (entry.IsKeyPoint)
                {
                    text += L(KeyPrefix + "DescKeyPointSuffix");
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

    private void AddInspectorEvents()
    {
        AddInspectorLabel(L(KeyPrefix + "EventsTitle"), 14, TextMuted);
        StrategyState? strategy = GetStrategy();
        if (strategy == null || strategy.Events.Count == 0)
        {
            AddInspectorLabel(L(KeyPrefix + "EventsEmpty"), 15, TextMuted);
            return;
        }
        int shown = 0;
        for (int i = strategy.Events.Count - 1; i >= 0 && shown < 4; i--)
        {
            // Bugfix (iceman-10 minor): a malformed event formats to "" and must not add an empty line.
            string text = FormatStrategyEvent(strategy.Events[i]);
            if (text.Length == 0)
            {
                continue;
            }
            AddInspectorLabel(text, 15, TextMain);
            shown++;
        }
    }

    private string FormatStrategyEvent(StrategyEvent ev)
    {
        // Pure formatting/argument logic lives in Core (StrategyEventText) and is unit-tested.
        // A malformed event/string must never take the whole inspector down.
        try
        {
            return StrategyEventText.Format(
                ev,
                kind => L(KeyPrefix + "Event" + kind),
                FactionDisplayName);
        }
        catch (Exception ex)
        {
            // T74: never show a raw enum/key to the player; log the failure and skip the line.
            ModEntry.LogOnce("WORLD map event format error: " + ex.GetType().Name + ": " + ex.Message);
            return "";
        }
    }

    private string FactionDisplayName(int factionId)
    {
        return factionId switch
        {
            StrategyFactions.CoalitionA => L(KeyPrefix + "Faction0"),
            StrategyFactions.CoalitionB => L(KeyPrefix + "Faction1"),
            StrategyFactions.Pirates => L(KeyPrefix + "Faction2"),
            StrategyFactions.Traders => L(KeyPrefix + "Faction3"),
            StrategyFactions.MiningCompanies => L(KeyPrefix + "Faction4"),
            StrategyFactions.Mercenaries => L(KeyPrefix + "Faction5"),
            _ => L(KeyPrefix + "FactionNeutral")
        };
    }

    private static string FormatDescription(string key, string[] args)
    {
        if (!Strings.TryGetText(key, out string? template) || string.IsNullOrEmpty(template))
        {
            ModEntry.LogOnce("WORLD map missing description key=" + key);
            return "";
        }
        if (args == null || args.Length == 0)
        {
            return template!;
        }
        object[] resolved = new object[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i] ?? "";
            resolved[i] = arg.Length > 0 && arg[0] == MapDescription.KeyPrefixChar ? L(arg.Substring(1)) : arg;
        }
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, resolved);
        }
        catch (Exception ex)
        {
            // T74 + bugfix (iceman-10 quickwin): a broken template or a missing localized argument
            // (Strings.GetText may throw non-FormatException) must not take the whole inspector down.
            ModEntry.LogOnce("WORLD map description format error key=" + key + ": " + ex.Message);
            return "";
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

    private static Color FactionTextColor(int factionId)
    {
        return factionId switch
        {
            0 => new Color(0.60f, 0.82f, 1f, 1f),
            1 => new Color(1f, 0.66f, 0.58f, 1f),
            2 => new Color(1f, 0.76f, 0.46f, 1f),
            3 => new Color(0.66f, 0.90f, 0.70f, 1f),
            4 => new Color(0.52f, 0.86f, 0.88f, 1f),
            5 => new Color(0.82f, 0.70f, 0.98f, 1f),
            _ => TextMain
        };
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
            double logicalNow = LogicalSeconds();
            int visibilityHash = EnsureVisibilityHash(world, logicalNow);
            int strategyHash = StrategyMapHashCached(GetStrategy());
            var key = new CacheKey(
                uiScreenRect.X, uiScreenRect.Y, uiScreenRect.Width, uiScreenRect.Height,
                camera.CenterX, camera.CenterY, camera.Zoom, camera.ViewportWidth, camera.ViewportHeight,
                world.RadiusMeters, world.Seed, visibilityHash, (int)_layers, CurrentLanguageId());
            if (!_cacheValid || !_cacheKey.Equals(key))
            {
                var swCache = Stopwatch.StartNew();
                RebuildStaticCache(world, uiScreenRect, camera, key);
                swCache.Stop();
                LogSlow("cache", swCache.Elapsed.TotalMilliseconds, "");
            }
            // H4-M3: strategy changes only rebuild the small dynamic layer (visible sector control,
            // radar rings, station/point markers); static world/bodies/fields/labels stay cached.
            var geometryKey = new DynamicGeometryKey(
                uiScreenRect.X, uiScreenRect.Y, uiScreenRect.Width, uiScreenRect.Height,
                camera.CenterX, camera.CenterY, camera.Zoom, camera.ViewportWidth, camera.ViewportHeight,
                world.RadiusMeters, world.Seed, visibilityHash, (int)_layers);
            var dynamicKey = new DynamicCacheKey(geometryKey, strategyHash, _strategyInstanceRevision);
            bool geometryChanged = !_dynamicGeometryValid || !_dynamicGeometryKey.Equals(geometryKey);
            if (!_dynamicCacheValid || geometryChanged || !_dynamicCacheKey.Equals(dynamicKey))
            {
                var swDynCache = Stopwatch.StartNew();
                RebuildDynamicCache(world, uiScreenRect, camera, geometryChanged, dynamicKey);
                _dynamicGeometryKey = geometryKey;
                _dynamicGeometryValid = true;
                swDynCache.Stop();
                LogSlow("dyncache", swDynCache.Elapsed.TotalMilliseconds,
                    "hexes=" + _lastDynamicHexesRebuilt.ToString(CultureInfo.InvariantCulture));
            }
            if (_labelsDirty)
            {
                // Selection/order changes only redo the (cheap) label layout, not the world quads/sprites.
                var swLabels = Stopwatch.StartNew();
                _staticLabels.Clear();
                ApplyLabelLayout(world, uiScreenRect, camera, _pendingLabels);
                _labelsDirty = false;
                swLabels.Stop();
                LogSlow("labels", swLabels.Elapsed.TotalMilliseconds, "");
            }
            using (gfx.PushClipperIntersect(pixelRect))
            {
                DrawBatches(gfx, _backBatches);
                DrawBatches(gfx, _dynamicSectorBatches);
                DrawBatches(gfx, _worldBatches);
                DrawBatches(gfx, _dynamicRadarBatches);
                DrawBatches(gfx, _bodyBatches);
                DrawBatches(gfx, _dynamicMarkerBatches);
                gfx.SetToMaterial(null);
                var swDynamic = Stopwatch.StartNew();
                DrawDynamicLayer(gfx, world, uiScreenRect, camera);
                swDynamic.Stop();
                LogSlow("dynamic", swDynamic.Elapsed.TotalMilliseconds, "");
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
        DisposeStaticCache();
        DisposeDynamicCache();
        _staticLabels.Clear();
        _pendingLabels.Clear();
        _cacheValid = false;
        _labelsDirty = true;
        _sectorQuads = null;
        _sectorVisuals = null;
        _dynamicGeometryValid = false;
        // h5: a new game/load must not reuse visibility hash or inspector timing from the previous world.
        _visibilityHashValid = false;
        _visibilityHashLogical = double.NaN;
        _lastInspectorRebuildLogical = double.NaN;
        _inspectorUrgent = false;
    }

    private void DisposeStaticCache()
    {
        DisposeBatches(_backBatches);
        DisposeBatches(_worldBatches);
        DisposeBatches(_bodyBatches);
    }

    private void DisposeDynamicCache()
    {
        DisposeBatches(_dynamicSectorBatches);
        DisposeBatches(_dynamicRadarBatches);
        DisposeBatches(_dynamicMarkerBatches);
        _dynamicCacheValid = false;
    }

    private static void DisposeBatches(List<Batch> batches)
    {
        for (int i = 0; i < batches.Count; i++)
        {
            batches[i].Quads.Dispose();
        }
        batches.Clear();
    }

    private void AddBatch(List<Batch> target, ISprite? material, List<Quad> quads)
    {
        if (quads.Count == 0)
        {
            return;
        }
        GraphicsArray<Quad> array = App.Graphics.CreateGraphicsArray(quads.ToArray(), PerformanceMode.Immutable);
        target.Add(new Batch(material, array));
    }

    private static void DrawBatches(GraphicsManager gfx, List<Batch> batches)
    {
        for (int i = 0; i < batches.Count; i++)
        {
            Batch batch = batches[i];
            gfx.SetToMaterial(batch.Material);
            gfx.Draw(batch.Quads);
        }
    }

    /// <summary>
    /// H4-M3 static layer: backdrop, starfield, base hexes (Unknown outline/Explored neutral), border,
    /// tunnels, asteroid fields, celestial bodies and all anti-overlap label candidates. The cache key
    /// carries visibility/seed/radius/layers/language/camera but NOT the strategy hash, so sector control
    /// and station ownership changes never repaint this layer.
    /// </summary>
    private void RebuildStaticCache(WorldModel world, Rect rect, MapCamera camera, CacheKey key)
    {
        DisposeStaticCache();
        // h5: never publish the key/valid flag before the rebuild succeeds; an exception mid-build
        // must leave the cache invalid so the next frame retries instead of drawing an empty map.
        _cacheValid = false;

        Vector2 origin = new Vector2(rect.X, rect.Y);
        float scale = camera.ScalePixelsPerMeter;
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        float zoom = camera.Zoom;
        bool showSectors = (_layers & MapLayerFlags.Sectors) != 0;
        bool showTunnels = (_layers & MapLayerFlags.Tunnels) != 0;
        bool showLabels = (_layers & MapLayerFlags.Labels) != 0;
        List<LabelEntry> pendingLabels = _pendingLabels;
        pendingLabels.Clear();

        Vector2 ToScreen(WorldVector2 w)
        {
            WorldVector2 s = camera.WorldToScreen(w);
            return new Vector2(origin.X + s.X, origin.Y + s.Y);
        }

        // 1. Map backdrop.
        var backdrop = new List<Quad>(4);
        AddRect(backdrop, rect.X, rect.Y, rect.Width, rect.Height, MapBackdrop);
        AddBatch(_backBatches, null, backdrop);

        // 2. Starfield (vanilla star.png converted to a soft alpha dot, tiled with parallax).
        ISprite? starSprite = GetStarSprite();
        if (starSprite != null && rect.Width < 6000f && rect.Height < 6000f)
        {
            var stars = new List<Quad>(512);
            uint starSeed = (uint)(world.Seed & 0xFFFFFFFFUL) ^ (uint)(world.Seed >> 32);
            AddStarLayer(stars, rect, camera, starSprite, starSeed, 0.10f, 62f, 9f, 18f, 0.22f, 0.52f, 1);
            AddStarLayer(stars, rect, camera, starSprite, starSeed, 0.24f, 86f, 14f, 30f, 0.38f, 0.85f, 2);
            AddBatch(_backBatches, starSprite, stars);
        }

        // 3. Static world space layer: fog-fixed hexes, border, tunnels, fields.
        // Visible sectors are painted by the dynamic layer (control/ownership live in StrategyState).
        var worldQuads = new List<Quad>(4096);
        if (showSectors)
        {
            for (int i = 0; i < world.Sectors.Count; i++)
            {
                HexSectorState sector = world.Sectors[i];
                if (sector.PlayerVisibility == SectorVisibility.Unknown)
                {
                    AddSectorOutline(ToScreen, sector, hexRadius, worldQuads, new Color(0.38f, 0.46f, 0.58f, 0.085f), 1f);
                }
                else if (sector.PlayerVisibility == SectorVisibility.Explored)
                {
                    // Explored sectors never reveal control (Q17): neutral static style, never strategy-driven.
                    AddSector(ToScreen, sector, hexRadius, worldQuads, null);
                }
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
                pendingLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + radius + 4f), L(KeyPrefix + "FieldTitle"), true, PriorityField));
            }
        }
        AddBatch(_worldBatches, null, worldQuads);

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
                    pendingLabels.Add(new LabelEntry(new Vector2(pos.X + diameter * 0.5f + 5f, pos.Y - 6f), bodyName, false, PriorityBody));
                }
                else
                {
                    pendingLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + diameter * 0.5f + 4f), bodyName, true, PriorityBody));
                }
            }
        }
        for (int i = 0; i < bodyMaterials.Count; i++)
        {
            AddBatch(_bodyBatches, bodyMaterials[i], bodyQuads[bodyMaterials[i]]);
        }

        // 5. Strategic point labels (Visible sectors only). Markers are drawn by the dynamic layer
        // because station ownership follows StrategyState; label text/priority/positions are strategy-free.
        bool labelKeyPoints = showLabels && zoom >= LabelZoomKeyPoints;
        bool labelAllPoints = showLabels && zoom >= LabelZoomAllPoints;
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (!IsSectorVisible(world, point.Position, hexRadius))
            {
                continue;
            }
            if (labelAllPoints || (labelKeyPoints && (point.IsKeyPoint || point.Kind == StrategicPointKind.RadarTower)))
            {
                Vector2 pos = ToScreen(point.Position);
                float size = point.IsKeyPoint ? 5.5f : 4.2f;
                int priority = point.IsKeyPoint || point.Kind == StrategicPointKind.RadarTower ? PriorityKeyPoint : PriorityPoint;
                pendingLabels.Add(new LabelEntry(new Vector2(pos.X, pos.Y + size + 6f), L(MapSelectionInfo.KindKey(point.Kind)), true, priority));
            }
        }
        _staticLabels.Clear();
        ApplyLabelLayout(world, rect, camera, pendingLabels);
        _labelsDirty = false;
        _cacheKey = key;
        _cacheValid = true;
    }

    /// <summary>
    /// H4-M3 dynamic layer: control/ownership of visible sectors, radar rings and point/station markers.
    /// Rebuilt when the strategy hash changes or the map geometry/visibility changes. When only strategy
    /// state changed, per-sector visuals are compared and only changed hexes regenerate their quads.
    /// </summary>
    private void RebuildDynamicCache(WorldModel world, Rect rect, MapCamera camera, bool geometryChanged, DynamicCacheKey key)
    {
        DisposeDynamicCache();
        // h5: key/valid are published only after the whole dynamic layer is built (see static cache).
        _dynamicCacheValid = false;

        // Stage 6: sector control/ownership and station owners live in StrategyState; the static world
        // data is only a fallback when there is no strategy (map must not show stale territories).
        StrategyState? mapStrategy = GetStrategy();
        Dictionary<long, SectorState>? dynamicSectors = null;
        Dictionary<int, StationRecord>? dynamicStations = null;
        if (mapStrategy != null)
        {
            dynamicSectors = new Dictionary<long, SectorState>(mapStrategy.Sectors.Count);
            for (int i = 0; i < mapStrategy.Sectors.Count; i++)
            {
                SectorState s = mapStrategy.Sectors[i];
                dynamicSectors[((long)s.Q << 32) ^ (uint)s.R] = s;
            }
            dynamicStations = new Dictionary<int, StationRecord>();
            for (int i = 0; i < mapStrategy.Stations.Count; i++)
            {
                StationRecord station = mapStrategy.Stations[i];
                if (!station.StrategicPointId.HasValue)
                {
                    continue;
                }
                int pointId = station.StrategicPointId.Value;
                bool alive = station.DestroyedAtTick <= 0 && station.Health > 0f;
                if (!dynamicStations.TryGetValue(pointId, out StationRecord? existing)
                    || (alive && (existing.DestroyedAtTick > 0 || existing.Health <= 0f)))
                {
                    dynamicStations[pointId] = station;
                }
            }
        }

        Vector2 origin = new Vector2(rect.X, rect.Y);
        float scale = camera.ScalePixelsPerMeter;
        float hexRadius = HexSectors.HexRadiusMetersFor(world.RadiusMeters);
        bool showSectors = (_layers & MapLayerFlags.Sectors) != 0;
        bool showRadar = (_layers & MapLayerFlags.Radar) != 0;

        Vector2 ToScreen(WorldVector2 w)
        {
            WorldVector2 s = camera.WorldToScreen(w);
            return new Vector2(origin.X + s.X, origin.Y + s.Y);
        }

        // 1. Visible sector control/ownership (changed hexes only when geometry is unchanged).
        int sectorCount = world.Sectors.Count;
        if (_sectorQuads == null || _sectorQuads.Length != sectorCount || _sectorVisuals == null || _sectorVisuals.Length != sectorCount)
        {
            _sectorQuads = new List<Quad>?[sectorCount];
            _sectorVisuals = new SectorVisual[sectorCount];
            geometryChanged = true;
        }
        List<Quad>?[] sectorQuads = _sectorQuads!;
        SectorVisual[] sectorVisuals = _sectorVisuals!;
        int hexesRebuilt = 0;
        for (int i = 0; i < sectorCount; i++)
        {
            HexSectorState sector = world.Sectors[i];
            SectorState? liveSector = null;
            dynamicSectors?.TryGetValue(((long)sector.Q << 32) ^ (uint)sector.R, out liveSector);
            var visual = new SectorVisual(sector, liveSector);
            if (!geometryChanged && sectorVisuals[i].Equals(visual))
            {
                continue;
            }
            sectorVisuals[i] = visual;
            hexesRebuilt++;
            List<Quad>? quads = null;
            if (showSectors && sector.PlayerVisibility == SectorVisibility.Visible)
            {
                quads = new List<Quad>(20);
                AddSector(ToScreen, sector, hexRadius, quads, liveSector);
            }
            sectorQuads[i] = quads;
        }
        _lastDynamicHexesRebuilt = hexesRebuilt;
        if (showSectors)
        {
            int quadCount = 0;
            for (int i = 0; i < sectorCount; i++)
            {
                List<Quad>? cached = sectorQuads[i];
                if (cached != null)
                {
                    quadCount += cached.Count;
                }
            }
            if (quadCount > 0)
            {
                var sectorLayerQuads = new List<Quad>(quadCount);
                for (int i = 0; i < sectorCount; i++)
                {
                    List<Quad>? cached = sectorQuads[i];
                    if (cached != null)
                    {
                        sectorLayerQuads.AddRange(cached);
                    }
                }
                AddBatch(_dynamicSectorBatches, null, sectorLayerQuads);
            }
        }

        // 2. Player radar rings (station/tower aliveness and faction come from StrategyState).
        if (showRadar)
        {
            var radarQuads = new List<Quad>(64);
            List<GlobalWar.Core.Radar.StaticRadarSource> sources = GlobalWar.Core.Radar.WorldRadarSources.Build(world, mapStrategy);
            for (int i = 0; i < sources.Count; i++)
            {
                GlobalWar.Core.Radar.StaticRadarSource source = sources[i];
                if (!source.IsAlive || source.FactionId != world.PlayerFactionId || source.RangeMeters <= 0f)
                {
                    continue;
                }
                Vector2 pos = ToScreen(source.Position);
                float radius = source.RangeMeters * scale;
                if (radius > 2f)
                {
                    AddCircleOutline(radarQuads, pos, radius, 1.5f, RadarRingColor, CircleSegments(radius));
                }
                AddCircleFilled(radarQuads, pos, 2.5f, RadarRingColor, 8);
            }
            AddBatch(_dynamicRadarBatches, null, radarQuads);
        }

        // 3. Strategic point / station markers (Visible sectors only).
        var markerQuads = new List<Quad>(1024);
        for (int i = 0; i < world.StrategicPoints.Count; i++)
        {
            StrategicPoint point = world.StrategicPoints[i];
            if (!IsSectorVisible(world, point.Position, hexRadius))
            {
                continue;
            }
            Vector2 pos = ToScreen(point.Position);
            int pointFaction = point.FactionId;
            if (dynamicStations != null && dynamicStations.TryGetValue(point.Id, out StationRecord? liveStation))
            {
                // Captured/converted/destroyed stations change owner in strategy; a destroyed station is neutral.
                pointFaction = liveStation.DestroyedAtTick > 0 || liveStation.Health <= 0f ? -1 : liveStation.FactionId;
            }
            Color color = PointColor(pointFaction);
            float size = point.IsKeyPoint ? 5.5f : 4.2f;
            AddPointMarker(markerQuads, pos, point.Kind, size, color);
            if (point.IsKeyPoint)
            {
                AddCircleOutline(markerQuads, pos, size + 4.5f, 1.4f, color, 16);
            }
        }
        AddBatch(_dynamicMarkerBatches, null, markerQuads);
        _dynamicCacheKey = key;
        _dynamicCacheValid = true;
    }

    private void ApplyLabelLayout(WorldModel world, Rect rect, MapCamera camera, List<LabelEntry> pending)
    {
        var candidates = new List<MapLabelCandidate>(pending.Count + 2);
        int selectedIndex = -1;
        int orderIndex = -1;
        _showSelectedLabel = false;
        _showOrderLabel = false;
        if (TryGetSelectedLabel(world, camera, rect, out Vector2 selAnchor, out string selText))
        {
            Vector2 size = MeasureLabel(selText, 13);
            if (LabelTouchesRect(selAnchor, size, rect))
            {
                selectedIndex = candidates.Count;
                candidates.Add(new MapLabelCandidate(selAnchor.X - size.X * 0.5f, selAnchor.Y, size.X, size.Y, PrioritySelected));
            }
        }
        if (TryGetOrderLabel(camera, rect, out Vector2 orderAnchor, out string orderText))
        {
            Vector2 size = MeasureLabel(orderText, 12);
            if (LabelTouchesRect(orderAnchor, size, rect))
            {
                orderIndex = candidates.Count;
                candidates.Add(new MapLabelCandidate(orderAnchor.X - size.X * 0.5f, orderAnchor.Y, size.X, size.Y, PriorityTarget));
            }
        }
        int pendingStart = candidates.Count;
        var visibleEntries = new List<LabelEntry>(pending.Count);
        for (int i = 0; i < pending.Count; i++)
        {
            LabelEntry entry = pending[i];
            Vector2 size = MeasureLabel(entry.Text, 12);
            float x = entry.Centered ? entry.Position.X - size.X * 0.5f : entry.Position.X;
            // Only labels that actually intersect the visible map rect are laid out and drawn;
            // off-screen entries used to cost a DrawText call every frame at high zoom.
            if (x + size.X < rect.Left - 4f || x > rect.Right + 4f || entry.Position.Y + size.Y < rect.Top - 4f || entry.Position.Y > rect.Bottom + 4f)
            {
                continue;
            }
            candidates.Add(new MapLabelCandidate(x, entry.Position.Y, size.X, size.Y, entry.Priority));
            visibleEntries.Add(entry);
        }
        if (candidates.Count == 0)
        {
            return;
        }
        bool[] keep = MapLabelLayout.Choose(candidates, 2f);
        if (selectedIndex >= 0)
        {
            _showSelectedLabel = keep[selectedIndex];
        }
        if (orderIndex >= 0)
        {
            _showOrderLabel = keep[orderIndex];
        }
        // (Offscreen selected/order anchors are never added, so their flags stay false.)
        for (int i = 0; i < visibleEntries.Count; i++)
        {
            if (keep[pendingStart + i])
            {
                _staticLabels.Add(visibleEntries[i]);
            }
        }
    }

    private static bool LabelTouchesRect(Vector2 centeredAnchor, Vector2 size, Rect rect)
    {
        const float margin = 4f;
        float x = centeredAnchor.X - size.X * 0.5f;
        float y = centeredAnchor.Y;
        return x + size.X >= rect.Left - margin && x <= rect.Right + margin
            && y + size.Y >= rect.Top - margin && y <= rect.Bottom + margin;
    }

    private bool TryGetSelectedLabel(WorldModel world, MapCamera camera, Rect rect, out Vector2 anchor, out string text)
    {
        anchor = default;
        text = _selectedTitle;
        if (_selected.IsNone || _selectionInfo == null || _selectedTitle.Length == 0)
        {
            return false;
        }
        if (!TryGetHighlight(world, camera, _selected, out WorldVector2 selLabelPos, out float selLabelRadius))
        {
            return false;
        }
        WorldVector2 screenLocal = camera.WorldToScreen(selLabelPos);
        Vector2 screen = new Vector2(rect.X + screenLocal.X, rect.Y + screenLocal.Y);
        float y = _selected.Kind == MapHitKind.Sector ? screen.Y - 18f : screen.Y - selLabelRadius - 26f;
        anchor = new Vector2(screen.X, y);
        return true;
    }

    private bool TryGetOrderLabel(MapCamera camera, Rect rect, out Vector2 anchor, out string text)
    {
        anchor = default;
        text = _orderTargetLabel;
        if (!_orderTargetValid || _orderTargetLabel.Length == 0)
        {
            return false;
        }
        WorldVector2 screenLocal = camera.WorldToScreen(_orderTarget);
        anchor = new Vector2(rect.X + screenLocal.X, rect.Y + screenLocal.Y + 20f);
        return true;
    }

    private static Vector2 MeasureLabel(string text, int pixelSize)
    {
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
            if (width > maxWidth)
            {
                maxWidth = width;
            }
        }
        return new Vector2(MathF.Max(0f, maxWidth), font.GetLineHeight(pixelSize, FontStyle.Regular));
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
        float shiftY = -camera.CenterY * camera.ScalePixelsPerMeter * parallax;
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

    private static void SectorFactionColors(int faction, out Color fill, out Color edge)
    {
        switch (faction)
        {
            case 0:
                fill = new Color(0.20f, 0.44f, 0.82f, 0.32f);
                edge = new Color(0.36f, 0.62f, 0.98f, 0.52f);
                return;
            case 1:
                fill = new Color(0.80f, 0.27f, 0.26f, 0.32f);
                edge = new Color(0.98f, 0.46f, 0.42f, 0.52f);
                return;
            case 2:
                fill = new Color(0.78f, 0.50f, 0.20f, 0.30f);
                edge = new Color(0.96f, 0.68f, 0.34f, 0.50f);
                return;
            case 3:
                fill = new Color(0.30f, 0.62f, 0.38f, 0.30f);
                edge = new Color(0.48f, 0.82f, 0.56f, 0.50f);
                return;
            case 4:
                fill = new Color(0.22f, 0.58f, 0.62f, 0.30f);
                edge = new Color(0.38f, 0.78f, 0.82f, 0.50f);
                return;
            case 5:
                fill = new Color(0.50f, 0.36f, 0.72f, 0.30f);
                edge = new Color(0.70f, 0.54f, 0.92f, 0.50f);
                return;
            default:
                fill = new Color(0.36f, 0.42f, 0.44f, 0.22f);
                edge = new Color(0.52f, 0.60f, 0.62f, 0.36f);
                return;
        }
    }

    private static void AddSector(Func<WorldVector2, Vector2> toScreen, HexSectorState sector, float hexRadius, List<Quad> quads, SectorState? live = null)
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
            SectorClass sectorClass;
            int faction;
            if (live != null)
            {
                if (live.OwnerFactionId >= 0 && live.OwnerFactionId <= 5)
                {
                    sectorClass = SectorClass.Controlled;
                    faction = live.OwnerFactionId;
                }
                else
                {
                    faction = -1;
                    sectorClass = live.ControlA / 100f >= SectorControlRules.ContestedThreshold
                        && live.ControlB / 100f >= SectorControlRules.ContestedThreshold
                        ? SectorClass.Contested
                        : SectorClass.Neutral;
                }
            }
            else
            {
                sectorClass = HexSectors.Classify(sector);
                faction = sectorClass == SectorClass.Controlled ? HexSectors.ControllingFaction(sector) : -1;
            }
            if (sectorClass == SectorClass.Controlled)
            {
                SectorFactionColors(faction, out fill, out edge);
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
        return factionId switch
        {
            0 => new Color(0.52f, 0.80f, 1f, 1f),
            1 => new Color(1f, 0.56f, 0.50f, 1f),
            2 => new Color(1f, 0.68f, 0.30f, 1f),
            3 => new Color(0.58f, 0.86f, 0.62f, 1f),
            4 => new Color(0.42f, 0.80f, 0.82f, 1f),
            5 => new Color(0.76f, 0.62f, 0.95f, 1f),
            _ => new Color(0.84f, 0.86f, 0.90f, 1f)
        };
    }

    private static string BodyDisplayName(CelestialBody body)
    {
        string key = MapSelectionInfo.PlanetKeyForRuleId(body.RuleId);
        return key.Length > 0 ? L(key) : L(KeyPrefix + "BodyTitle");
    }

    /// <summary>
    /// Warms the font atlas with every glyph used by canvas labels at map open, so the first zoom
    /// that reveals many labels does not stall on glyph rasterization.
    /// </summary>
    private void PreloadLabelGlyphs()
    {
        try
        {
            var chars = new HashSet<char>();
            void Add(string? text)
            {
                if (string.IsNullOrEmpty(text))
                {
                    return;
                }
                foreach (char c in text!)
                {
                    chars.Add(c);
                }
            }
            Add("0123456789.,- ");
            Add(L(KeyPrefix + "FieldTitle"));
            Add(L(KeyPrefix + "OrderTarget"));
            Add(L(KeyPrefix + "UnitKm"));
            Add(L(KeyPrefix + "SectorTitle"));
            Add(L(KeyPrefix + "TunnelTitle"));
            Add(L(KeyPrefix + "BodyTitle"));
            foreach (StrategicPointKind kind in Enum.GetValues(typeof(StrategicPointKind)))
            {
                Add(L(MapSelectionInfo.KindKey(kind)));
            }
            WorldModel? world = GetWorld();
            if (world != null)
            {
                for (int i = 0; i < world.CelestialBodies.Count; i++)
                {
                    Add(BodyDisplayName(world.CelestialBodies[i]));
                }
            }
            if (chars.Count == 0)
            {
                return;
            }
            Font.Default.PreloadCharacters(chars, 12, FontStyle.Regular);
            Font.Default.PreloadCharacters(chars, 13, FontStyle.Regular);
            // T20: inspector labels also use 14/15/16/20 px; warm them too so the first open does not hitch.
            Font.Default.PreloadCharacters(chars, 14, FontStyle.Regular);
            Font.Default.PreloadCharacters(chars, 15, FontStyle.Regular);
            Font.Default.PreloadCharacters(chars, 16, FontStyle.Regular);
            Font.Default.PreloadCharacters(chars, 20, FontStyle.Regular);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map preload error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- dynamic layer

    private void DrawDynamicLayer(GraphicsManager gfx, WorldModel world, Rect rect, MapCamera camera)
    {
        Vector2 origin = new Vector2(rect.X, rect.Y);
        float t = (float)LogicalSeconds();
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

        // Player marker (heading = ship nose direction; game world and Quad angles share the same Y-down frame).
        // T23: without a local ship (Observer / no ship yet) do not draw a fake marker at the home spawn.
        Ship? playerShip = FindPlayerShip();
        if (playerShip != null)
        {
            Vector2 player = playerShip.DetWorldCenter;
            float heading = (float)playerShip.DetWorldFlightDirection;
            Vector2 playerScreen = ToScreen(new WorldVector2(player.X, player.Y));
            if (playerScreen.X > rect.Left - 24f && playerScreen.X < rect.Right + 24f && playerScreen.Y > rect.Top - 24f && playerScreen.Y < rect.Bottom + 24f)
            {
                if (_ftlShipSprite != null)
                {
                    gfx.SetToMaterial(_ftlShipSprite);
                    Quad marker = new Quad(Rect.CenteredOn(playerScreen, new Vector2(22f, 22f)), heading, _ftlShipSprite);
                    marker.SetColor(PlayerMarkerColor);
                    gfx.Draw(in marker);
                    gfx.SetToMaterial(null);
                }
                else
                {
                    gfx.SetToMaterial(null);
                    DrawDiscImmediate(gfx, playerScreen, 8f, new Color(0.96f, 0.96f, 0.96f, 1f));
                    Vector2 nose = new Vector2(playerScreen.X + MathF.Cos(heading) * 14f, playerScreen.Y + MathF.Sin(heading) * 14f);
                    DrawLineImmediate(gfx, playerScreen, nose, 2f, new Color(0.96f, 0.96f, 0.96f, 1f));
                }
            }
        }

        // Autopilot route preview and order target marker (always visible, independent of the Labels toggle).
        if (_orderTargetValid)
        {
            if (_routePoints.Count > 1)
            {
                gfx.SetToMaterial(null);
                Vector2 prev = ToScreen(_routePoints[0]);
                for (int i = 1; i < _routePoints.Count; i++)
                {
                    Vector2 next = ToScreen(_routePoints[i]);
                    DrawLineImmediate(gfx, prev, next, 1.5f, RouteLineColor);
                    prev = next;
                }
            }
            Vector2 targetScreen = ToScreen(_orderTarget);
            gfx.SetToMaterial(null);
            DrawCircleOutlineImmediate(gfx, targetScreen, 8f, 1.6f, OrderMarkerColor, 16);
            DrawLineImmediate(gfx, new Vector2(targetScreen.X - 12f, targetScreen.Y), new Vector2(targetScreen.X - 4f, targetScreen.Y), 1.6f, OrderMarkerColor);
            DrawLineImmediate(gfx, new Vector2(targetScreen.X + 4f, targetScreen.Y), new Vector2(targetScreen.X + 12f, targetScreen.Y), 1.6f, OrderMarkerColor);
            DrawLineImmediate(gfx, new Vector2(targetScreen.X, targetScreen.Y - 12f), new Vector2(targetScreen.X, targetScreen.Y - 4f), 1.6f, OrderMarkerColor);
            DrawLineImmediate(gfx, new Vector2(targetScreen.X, targetScreen.Y + 4f), new Vector2(targetScreen.X, targetScreen.Y + 12f), 1.6f, OrderMarkerColor);
        }

        if (!showLabels)
        {
            return;
        }

        // Static labels prepared and filtered by the cache (anti-overlap).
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

        // Order target label (hidden when it overlaps the higher-priority selection label).
        if (_showOrderLabel && TryGetOrderLabel(camera, rect, out Vector2 orderAnchor, out string orderText))
        {
            DrawCenteredLabel(gfx, orderText, orderAnchor, OrderMarkerColor, 12);
        }

        // Selection label.
        if (_showSelectedLabel && TryGetSelectedLabel(world, camera, rect, out Vector2 selAnchor, out string selText))
        {
            DrawCenteredLabel(gfx, selText, selAnchor, new Color(1f, 0.93f, 0.80f, 1f), 13);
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
        float width = MeasureLabel(text, pixelSize).X;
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

    /// <summary>
    /// Global War only: the vanilla top-bar map button (40x40, galaxy map icon, ToggleMap hotkey) is
    /// re-purposed for the war map by <see cref="WarMapPatches"/>; here we only update its tooltip.
    /// </summary>
    public static void Install(GameRoot game)
    {
        try
        {
            // NetManager == null is treated as single-player everywhere (WarMapPatches, LOD, spawner).
            if (game == null || game.Gui == null || (game.NetManager != null && (game.NetManager.IsViewingReplay || (game.NetManager.IsMultiplayer && game.LocalPlayerIndex < 0))))
            {
                return;
            }
            if (InstalledButtons.TryGetValue(game.Gui, out _))
            {
                return;
            }
            ToggledImageButton? button = game.Gui.ToggleMapButton;
            if (button == null)
            {
                ModEntry.Log("WORLD map install error: ToggleMapButton is null");
                return;
            }
            ITextProvider tooltip = Strings.KeyString(KeyPrefix + "Title");
            button.ToolTips.TextProvider = tooltip;
            button.ToolTips.Text = L(KeyPrefix + "Title");
            button.ToolTips.InputDisabledText = L(KeyPrefix + "Title");
            InstalledButtons.Add(game.Gui, button);
            ModEntry.Log("WORLD map button installed (top bar, GlobalWar only)");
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
        public readonly int Priority;

        public LabelEntry(Vector2 position, string text, bool centered, int priority)
        {
            Position = position;
            Text = text;
            Centered = centered;
            Priority = priority;
        }
    }

    /// <summary>
    /// Visual inputs of one sector's dynamic hex: visibility and the live strategy state that chooses
    /// fill/edge colors. Used to skip unchanged hexes when only the strategy changed.
    /// </summary>
    private readonly struct SectorVisual : IEquatable<SectorVisual>
    {
        private readonly bool _valid;
        private readonly int _visibility;
        private readonly bool _hasLive;
        private readonly int _owner;
        private readonly int _controlABits;
        private readonly int _controlBBits;

        public SectorVisual(HexSectorState sector, SectorState? live)
        {
            _valid = true;
            _visibility = (int)sector.PlayerVisibility;
            if (live != null)
            {
                _hasLive = true;
                _owner = live.OwnerFactionId;
                _controlABits = BitConverter.SingleToInt32Bits(live.ControlA);
                _controlBBits = BitConverter.SingleToInt32Bits(live.ControlB);
            }
        }

        public bool Equals(SectorVisual other)
        {
            return _valid == other._valid && _visibility == other._visibility && _hasLive == other._hasLive
                && _owner == other._owner && _controlABits == other._controlABits && _controlBBits == other._controlBBits;
        }

        public override bool Equals(object? obj) => obj is SectorVisual other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(_valid, _visibility, _hasLive, _owner, _controlABits, _controlBBits);
        }
    }

    private readonly struct DynamicGeometryKey : IEquatable<DynamicGeometryKey>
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

        public DynamicGeometryKey(float x, float y, float w, float h, float centerX, float centerY, float zoom,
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

        public bool Equals(DynamicGeometryKey other)
        {
            return _x == other._x && _y == other._y && _w == other._w && _h == other._h
                && _centerX == other._centerX && _centerY == other._centerY && _zoom == other._zoom
                && _viewW == other._viewW && _viewH == other._viewH && _worldRadius == other._worldRadius
                && _seed == other._seed && _visibilityHash == other._visibilityHash && _layers == other._layers;
        }

        public override bool Equals(object? obj) => obj is DynamicGeometryKey other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(_x, _y, _w, _h, _centerX, _centerY, _zoom,
                HashCode.Combine(_viewW, _viewH, _worldRadius, _seed, _visibilityHash, _layers));
        }
    }

    private readonly struct DynamicCacheKey : IEquatable<DynamicCacheKey>
    {
        private readonly DynamicGeometryKey _geometry;
        private readonly int _strategyHash;
        private readonly int _strategyRevision;

        public DynamicCacheKey(DynamicGeometryKey geometry, int strategyHash, int strategyRevision)
        {
            _geometry = geometry;
            _strategyHash = strategyHash;
            _strategyRevision = strategyRevision;
        }

        public bool Equals(DynamicCacheKey other)
        {
            return _strategyHash == other._strategyHash && _strategyRevision == other._strategyRevision
                && _geometry.Equals(other._geometry);
        }

        public override bool Equals(object? obj) => obj is DynamicCacheKey other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(_geometry, _strategyHash, _strategyRevision);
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
        private readonly string _language;

        public CacheKey(float x, float y, float w, float h, float centerX, float centerY, float zoom,
            float viewW, float viewH, float worldRadius, ulong seed, int visibilityHash, int layers, string language)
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
            _language = language ?? "";
        }

        public bool Equals(CacheKey other)
        {
            return _x == other._x && _y == other._y && _w == other._w && _h == other._h
                && _centerX == other._centerX && _centerY == other._centerY && _zoom == other._zoom
                && _viewW == other._viewW && _viewH == other._viewH && _worldRadius == other._worldRadius
                && _seed == other._seed && _visibilityHash == other._visibilityHash
                && _layers == other._layers
                && string.Equals(_language, other._language, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => obj is CacheKey other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(_x, _y, _w, _h, _centerX, _centerY, _zoom,
                HashCode.Combine(_viewW, _viewH, _worldRadius, _seed, _visibilityHash, _layers, _language));
        }
    }
}
