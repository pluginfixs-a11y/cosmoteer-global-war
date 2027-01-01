using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Cosmoteer.Gui;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Company;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.Graphics;
using Halfling.Graphics.Text;
using Halfling.Gui;
using Halfling.Gui.Components.Hierarchy;
using Halfling.Gui.Components.Rects;
using Halfling.Gui.Components.Status;
using Halfling.Gui.Components.Text;

namespace GlobalWar;

/// <summary>
/// 036 (b10): mod-owned communications ("communications" button) for Global War Main mode.
/// Global War is a custom GameModeManager, so the vanilla Career CommsToolbox/CommWindow (which
/// hard-casts CareerSimModeManager/CareerGameModeManager) is never created there. This layer restores
/// the same ship-GUI tool button with a station contact panel (station info + super-engine market).
/// Single-player Main only; Observer/DevShow/multiplayer get no button.
/// </summary>
internal static class GlobalWarCommsGui
{
    private sealed class Installed
    {
        public ToggledImageButton Button = null!;
        public GlobalWarCommsToolbox Toolbox = null!;
    }

    private static readonly ConditionalWeakTable<GameGui, Installed> InstalledByGui = new ConditionalWeakTable<GameGui, Installed>();

    public static void Install(GameRoot? game, GlobalWarGameModeManager? manager)
    {
        try
        {
            if (game == null || manager == null || game.Gui == null || game.Gui.ShipGui == null)
            {
                return;
            }
            if (manager.State == null || manager.State.PlayMode != GlobalWarPlayMode.Main)
            {
                return;
            }
            if (game.NetManager != null && (game.NetManager.IsMultiplayer || game.NetManager.IsViewingReplay))
            {
                return;
            }
            if (InstalledByGui.TryGetValue(game.Gui, out _))
            {
                return;
            }
            var rules = GameApp.Rules?.CareerMode?.Gui?.Comms;
            if (rules == null || rules.ToolIcon == null)
            {
                ModEntry.LogOnce("COMMS install skipped reason=no-comms-rules");
                return;
            }
            ToggledImageButton button = new ToggledImageButton(rules.ToolIcon, ShipGui.SHIP_UI_MODE_BUTTON);
            button.ToolTips.TextProvider = Strings.KeyString("CareerMode/CommsTip");
            button.InputStateController.Hotkey = Inputs.Comms.OpenClose;
            GlobalWarCommsToolbox toolbox = new GlobalWarCommsToolbox(game, manager);
            game.Gui.ShipGui.AddToolbox(game.Gui, button, toolbox);
            InstalledByGui.Add(game.Gui, new Installed { Button = button, Toolbox = toolbox });
            ModEntry.Log("COMMS installed mode=Main");
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("COMMS install error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    internal static string L(string key, string fallback)
    {
        return Strings.TryGetText(key, out string? text) && !string.IsNullOrEmpty(text) ? text : fallback;
    }

    internal static string F(string key, string fallback, params object[] args)
    {
        try
        {
            return string.Format(CultureInfo.InvariantCulture, L(key, fallback), args);
        }
        catch
        {
            return fallback;
        }
    }

    internal static string RelationText(StrategyState? strategy, int stationId, Ship ship)
    {
        bool enemy;
        try
        {
            enemy = ship.IsEnemiesWithLocalPlayer;
        }
        catch
        {
            enemy = false;
        }
        if (enemy) return L("GlobalWar/Comms/RelationEnemy", "hostile");
        if (strategy != null)
        {
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord? record = strategy.Stations[i];
                if (record != null && record.Id == stationId)
                {
                    if (record.FactionId == 0) return L("GlobalWar/Comms/RelationOwn", "your faction");
                    break;
                }
            }
        }
        return L("GlobalWar/Comms/RelationNeutral", "neutral");
    }

    /// <summary>Same range + visibility rule as the Career comms check, without any Career cast.</summary>
    internal static bool CanShipCallShip(Ship? caller, Ship? callee)
    {
        try
        {
            if (caller == null || callee == null || ReferenceEquals(caller, callee)) return false;
            if (caller.IsDisposed || callee.IsDisposed) return false;
            if (!caller.IsHumanPlayerShip || !caller.Commands.CanExecuteCrewCommandsFromLocalPlayer) return false;
            SimRoot? sim = callee.Sim;
            if (sim == null || !callee.ExistsInSim(sim)) return false;
            if (!caller.Sensors.DetWorldCommsCircle.IntersectsWith(callee.DetWorldBoundingCircle)) return false;
            int callerPlayer = caller.Metadata.PlayerIndex;
            return caller.IsEnemiesWith(callee)
                ? callee.IsWithinSightOfPlayer(callerPlayer)
                : callee.IsWithinRadarOfPlayer(callerPlayer);
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Bottom-left communications panel: callable stations inside the comms range of selected ships.</summary>
internal sealed class GlobalWarCommsToolbox : WindowBox, IShipToolbox
{
    private sealed class StationRow : LayoutBox
    {
        private readonly GlobalWarCommsToolbox _toolbox;
        private readonly Label _name;
        private readonly Label _info;
        public int StationId { get; }

        public StationRow(GlobalWarCommsToolbox toolbox, int stationId, Ship station)
        {
            _toolbox = toolbox;
            StationId = stationId;
            Height = 40f;
            NineSlice.Flags = NineSliceFlags.None;
            DockedChildren.WidgetPadding = new Vector2(5f);
            _name = new Label();
            _name.TextRenderer.FontSize = 20;
            _name.TextRenderer.HAlignment = HAlignment.Left;
            _name.TextRenderer.VAlignment = VAlignment.Bottom;
            _name.TextRenderer.FontStyle = FontStyle.Bold;
            _name.TextRenderer.OversizeMode = OversizeMode.Ellipses;
            _name.AnchorRect = new Rect(0f, 0f, 1f, 0.5f);
            _name.Y = 1f;
            _name.Left = 10f;
            _name.Right = -10f;
            AddChild(_name);
            _info = new Label();
            _info.TextRenderer.FontSize = 14;
            _info.TextRenderer.HAlignment = HAlignment.Left;
            _info.TextRenderer.VAlignment = VAlignment.Top;
            _info.TextRenderer.OversizeMode = OversizeMode.Ellipses;
            _info.AnchorRect = new Rect(0f, 0.5f, 1f, 0.5f);
            _info.Y = 1f;
            _info.Left = 10f;
            _info.Right = -10f;
            AddChild(_info);
            ImageButton call = new ImageButton(toolbox.HailIcon);
            call.TextProvider = Strings.KeyString("CommsBox/Hail");
            call.DockMode = DockMode.Right;
            call.AutoSize.AutoWidthMode = AutoSizeMode.Enable;
            call.AutoSize.Anchor = new Vector2(1f, 0f);
            call.AutoSize.MinWidth = 100f;
            call.AutoSize.WidthPadding = 20f;
            call.ImageRectController.InnerRectSize = new Vector2(24f, 24f);
            call.ImageRectController.InnerRectMode = InnerRectMode.Left;
            call.ImageRectController.BorderPadding = new Borders(5f, 0f, 0f, 0f);
            call.ImageRectController.RemainderPadding = new Borders(-5f, 0f, 0f, 0f);
            call.ImageSprite.ScaleMode = SpriteScaleMode.FitMaintainAspect;
            call.Clicked += OnCallClicked;
            DockedChildren.Add(call);
            SetStation(station);
        }

        public void SetStation(Ship station)
        {
            try
            {
                _name.Text = station.Metadata.PlainShipName;
                _info.Text = _toolbox.RelationFor(StationId, station);
            }
            catch
            {
                _name.Text = "";
                _info.Text = "";
            }
        }

        private void OnCallClicked(object? sender, EventArgs e)
        {
            _toolbox.Hail(StationId);
        }
    }

    private readonly GameRoot _game;
    private readonly GlobalWarGameModeManager _manager;
    private readonly Label _empty;
    private readonly List<StationRow> _rows = new List<StationRow>();
    private readonly List<int> _stationIds = new List<int>();
    private readonly List<int> _shownIds = new List<int>();
    private readonly List<Ship> _selected = new List<Ship>();

    public ISprite? HailIcon { get; }

    Widget IShipToolbox.PrimaryWidget => this;
    bool IShipToolbox.ShowShipCardWhenVisible => true;

    public GlobalWarCommsToolbox(GameRoot game, GlobalWarGameModeManager manager)
        : base(WidgetRules.Instance.FixedWindowBox)
    {
        _game = game;
        _manager = manager;
        HailIcon = GameApp.Rules?.CareerMode?.Gui?.Comms?.HailIcon;
        TitleTextProvider = Strings.KeyString("CommsBox/Title");
        AnchorRect = AnchorPresets.BottomLeft;
        X = 10f;
        Height = 214f;
        Y = -129f - Height;
        Width = 450f;
        ResizeController.SelfActive = false;
        DragController.SelfActive = false;
        ScrollBarController.ShowVertical = ScrollBarShowMode.WhenNeeded;
        ScrollBarController.ShowHorizontal = ScrollBarShowMode.Never;
        RaiseController.SelfActive = false;
        CloseButton.Hotkey = Inputs.Comms.OpenClose;
        SelfActive = false;
        Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        Children.BorderPadding = new Borders(10f);
        Children.WidgetPadding = new Vector2(10f);
        ChildMask.CopySettingsFrom(WidgetRules.Instance.MaskedLayoutBox.ChildMask);
        TitleBox.DockedChildren.BorderPadding = new Borders(2f, 0f, 2f, 0f);
        _empty = new Label();
        _empty.TextProvider = Strings.KeyString("GlobalWar/Comms/NoStations");
        _empty.AnchorRect = AnchorPresets.Fill;
        _empty.SelfActive = false;
        DockedChildren.Add(_empty);
        RenderSettings.TransformAnchor = new Vector2(0f, 1f);
        ((IFrameEvents)this).BeforeFrameInput += OnUpdating;
    }

    internal string RelationFor(int stationId, Ship station)
    {
        return GlobalWarCommsGui.RelationText(_manager.State?.Strategy, stationId, station);
    }

    public void Hail(int stationId)
    {
        try
        {
            GlobalWarCommWindow.Open(_game, _manager, stationId);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("COMMS hail error station=S" + stationId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void OnUpdating(object? sender, EventArgs e)
    {
        try
        {
            if (!SelfActive) return;
            SimRoot? sim = _game.Sim;
            StrategyState? strategy = _manager.State?.Strategy;
            if (sim == null || strategy == null) return;
            _stationIds.Clear();
            _selected.Clear();
            foreach (Ship selectedShip in sim.PlayerInput.SelectedShips)
            {
                if (selectedShip != null) _selected.Add(selectedShip);
            }
            bool hasCaller = false;
            for (int i = 0; i < _selected.Count; i++)
            {
                Ship s = _selected[i];
                if (s != null && !s.IsDisposed && s.IsHumanPlayerShip && s.Commands.CanExecuteCrewCommandsFromLocalPlayer)
                {
                    hasCaller = true;
                    break;
                }
            }
            if (hasCaller)
            {
                for (int i = 0; i < strategy.Stations.Count; i++)
                {
                    StationRecord station = strategy.Stations[i];
                    if (station == null || station.DestroyedAtTick > 0 || station.Health <= 0f) continue;
                    if (!_manager.TryGetStationShip(station.Id, out Ship? stationShip) || stationShip == null) continue;
                    for (int c = 0; c < _selected.Count; c++)
                    {
                        if (GlobalWarCommsGui.CanShipCallShip(_selected[c], stationShip))
                        {
                            _stationIds.Add(station.Id);
                            break;
                        }
                    }
                }
            }
            if (SameIds(_stationIds, _shownIds))
            {
                _empty.SelfActive = _rows.Count == 0;
                RefreshRows();
                return;
            }
            _shownIds.Clear();
            _shownIds.AddRange(_stationIds);
            for (int i = 0; i < _rows.Count; i++)
            {
                Children.Remove(_rows[i]);
            }
            _rows.Clear();
            for (int i = 0; i < _shownIds.Count; i++)
            {
                int id = _shownIds[i];
                if (!_manager.TryGetStationShip(id, out Ship? stationShip) || stationShip == null) continue;
                var row = new StationRow(this, id, stationShip);
                AddChild(row);
                _rows.Add(row);
            }
            _empty.SelfActive = _rows.Count == 0;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("COMMS list error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void RefreshRows()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            StationRow row = _rows[i];
            if (_manager.TryGetStationShip(row.StationId, out Ship? ship) && ship != null)
            {
                row.SetStation(ship);
            }
        }
    }

    private static bool SameIds(List<int> a, List<int> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }
        return true;
    }
}

/// <summary>Station contact window opened from the communications panel.</summary>
internal sealed class GlobalWarCommWindow : WindowBox
{
    private sealed class Holder
    {
        public GlobalWarCommWindow? Window;
    }

    private static readonly ConditionalWeakTable<GameGui, Holder> OpenByGui = new ConditionalWeakTable<GameGui, Holder>();

    private readonly GameRoot _game;
    private readonly GlobalWarGameModeManager _manager;
    private readonly int _stationId;
    private readonly Label _info;
    private readonly Label _market;
    private readonly Label _stock;
    private readonly Label _result;
    private readonly ImageButton _buy;
    private readonly ImageButton _sell;
    private bool _centered;

    public static void Open(GameRoot game, GlobalWarGameModeManager manager, int stationId)
    {
        if (game?.Gui == null || manager?.State?.Strategy == null) return;
        StationRecord? station = FindStation(manager.State.Strategy, stationId);
        if (station == null || station.DestroyedAtTick > 0 || station.Health <= 0f) return;
        if (!manager.TryGetStationShip(stationId, out Ship? ship) || ship == null) return;
        Holder holder = OpenByGui.GetOrCreateValue(game.Gui);
        if (holder.Window != null && holder.Window.Parent != null) return;
        holder.Window = null;
        var window = new GlobalWarCommWindow(game, manager, stationId);
        holder.Window = window;
        game.Gui.FloatingWindows.AddChild(window);
        ModEntry.Log("COMMS open station=S" + stationId.ToString(CultureInfo.InvariantCulture));
    }

    private GlobalWarCommWindow(GameRoot game, GlobalWarGameModeManager manager, int stationId)
        : base(WidgetRules.Instance.FixedWindowBox)
    {
        _game = game;
        _manager = manager;
        _stationId = stationId;
        Size = new Vector2(560f, 360f);
        ResizeController.MinSize = new Vector2(420f, 240f);
        Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        Children.BorderPadding = new Borders(10f);
        Children.WidgetPadding = new Vector2(8f);
        TitleText = StationName(stationId);
        _info = AddLabel();
        _market = AddLabel();
        _stock = AddLabel();
        _buy = AddButton("GlobalWar/Comms/BuyEngine");
        _buy.Clicked += OnBuyClicked;
        _sell = AddButton("GlobalWar/Comms/SellEngine");
        _sell.Clicked += OnSellClicked;
        _result = AddLabel();
        ((IFrameEvents)this).BeforeFrameInput += OnUpdating;
        ((IWidgetStatus)this).RenderingDeactivated += (_, _) => CloseSelf();
        WidgetRules.AddDialogTweens(this);
        WidgetRules.AddBlur(this);
        Refresh();
    }

    private Label AddLabel()
    {
        Label label = new Label();
        label.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        label.TextRenderer.OversizeMode = OversizeMode.Wrap;
        label.TextRenderer.XmlFormatting = false;
        AddChild(label);
        return label;
    }

    private ImageButton AddButton(string key)
    {
        ImageButton button = new ImageButton(GameApp.Rules?.CareerMode?.Gui?.Comms?.HailIcon);
        button.Height = 34f;
        button.TextProvider = Strings.KeyString(key);
        button.ImageSprite.ScaleMode = SpriteScaleMode.FitMaintainAspect;
        button.ImageRectController.InnerRectSize = new Vector2(22f, 22f);
        button.ImageRectController.InnerRectMode = InnerRectMode.Left;
        button.ImageRectController.BorderPadding = new Borders(5f, 0f, 0f, 0f);
        button.ImageRectController.RemainderPadding = new Borders(-5f, 0f, 0f, 0f);
        AddChild(button);
        return button;
    }

    private string StationName(int stationId)
    {
        if (_manager.TryGetStationShip(stationId, out Ship? ship) && ship != null)
        {
            try
            {
                return ship.Metadata.PlainShipName;
            }
            catch
            {
                // fall through to the generic title
            }
        }
        return "S" + stationId.ToString(CultureInfo.InvariantCulture);
    }

    private static StationRecord? FindStation(StrategyState strategy, int stationId)
    {
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            StationRecord? station = strategy.Stations[i];
            if (station != null && station.Id == stationId) return station;
        }
        return null;
    }

    private string KindKey(StrategicPointKind kind)
    {
        switch (kind)
        {
            case StrategicPointKind.Base: return "GlobalWar/WarMap/KindBase";
            case StrategicPointKind.Shipyard: return "GlobalWar/WarMap/KindShipyard";
            case StrategicPointKind.Hub: return "GlobalWar/WarMap/KindHub";
            case StrategicPointKind.Deposit: return "GlobalWar/WarMap/KindDeposit";
            case StrategicPointKind.RadarTower: return "GlobalWar/WarMap/KindRadarTower";
            default: return "GlobalWar/WarMap/KindStation";
        }
    }

    private string FactionKey(int factionId)
    {
        return factionId >= 0 && factionId <= 5 ? "GlobalWar/WarMap/Faction" + factionId.ToString(CultureInfo.InvariantCulture) : "GlobalWar/WarMap/FactionNeutral";
    }

    private string RelationText(StationRecord station, Ship ship)
    {
        return GlobalWarCommsGui.RelationText(_manager.State?.Strategy, station.Id, ship);
    }

    private string PhaseText(MarketPhase phase)
    {
        switch (phase)
        {
            case MarketPhase.Middle: return GlobalWarCommsGui.L("GlobalWar/Comms/PhaseMiddle", "middle");
            case MarketPhase.Late: return GlobalWarCommsGui.L("GlobalWar/Comms/PhaseLate", "late");
            default: return GlobalWarCommsGui.L("GlobalWar/Comms/PhaseEarly", "early");
        }
    }

    private string ReasonText(string reason)
    {
        switch (reason)
        {
            case StationMarket.ReasonEarlyPhase: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonEarlyPhase", "early phase");
            case StationMarket.ReasonLowReputation: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonLowReputation", "low reputation");
            case StationMarket.ErrNoMoney: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonNoMoney", "not enough money");
            case StationMarket.ErrNoSuperEngine: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonNoSuperEngine", "no super engine");
            case StationMarket.ErrBadAmount: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonBadAmount", "invalid amount");
            default: return GlobalWarCommsGui.L("GlobalWar/Comms/ReasonNotAllowed", "not allowed");
        }
    }

    private void Refresh()
    {
        try
        {
            StrategyState? strategy = _manager.State?.Strategy;
            if (strategy == null) return;
            StationRecord? station = FindStation(strategy, _stationId);
            if (station == null) return;
            if (!_manager.TryGetStationShip(_stationId, out Ship? ship) || ship == null)
            {
                _result.Text = GlobalWarCommsGui.L("GlobalWar/Comms/StationGone", "Station is no longer available");
                return;
            }
            string kind = GlobalWarCommsGui.L(KindKey(station.Kind), station.Kind.ToString());
            string faction = GlobalWarCommsGui.L(FactionKey(station.FactionId), "Faction " + station.FactionId.ToString(CultureInfo.InvariantCulture));
            string relation = RelationText(station, ship);
            _info.Text = GlobalWarCommsGui.F("GlobalWar/Comms/StationInfoFmt", "Station {0}: {1}, {2}, {3}",
                station.Id.ToString(CultureInfo.InvariantCulture), kind, faction, relation);
            StrategyTuning tuning = strategy.Tuning ?? new StrategyTuning();
            List<StationMarketOffer> offers = StationMarket.Build(strategy, _manager.State.World!, station, tuning);
            int goods = 0;
            string superText = GlobalWarCommsGui.L("GlobalWar/Comms/Available", "available");
            for (int i = 0; i < offers.Count; i++)
            {
                StationMarketOffer o = offers[i];
                if (!o.IsPart)
                {
                    if (o.Available) goods++;
                    continue;
                }
                if (o.Available)
                {
                    superText = GlobalWarCommsGui.F("GlobalWar/Comms/SuperEngineAvailableFmt", "{0} (available)",
                        o.BuyPrice.ToString("0", CultureInfo.InvariantCulture));
                }
                else
                {
                    superText = GlobalWarCommsGui.F("GlobalWar/Comms/SuperEngineUnavailableFmt", "unavailable ({0})", ReasonText(o.Reason));
                }
            }
            _market.Text = GlobalWarCommsGui.F("GlobalWar/Comms/MarketFmt", "Market phase: {0}. Goods: {1}. Super engine: {2}.",
                PhaseText(StationMarket.PhaseFor(strategy, tuning)), goods.ToString(CultureInfo.InvariantCulture), superText);
            CompanyState? company = strategy.Company;
            _stock.Text = GlobalWarCommsGui.F("GlobalWar/Comms/EngineOwnedFmt", "Super engines in stock: {0}",
                (company != null ? company.SuperEnginesOwned : 0).ToString(CultureInfo.InvariantCulture));
            _buy.SelfInputActive = company != null && (_game.NetManager == null || !_game.NetManager.IsMultiplayer);
            _sell.SelfInputActive = _buy.SelfInputActive;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("COMMS refresh error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void OnBuyClicked(object? sender, EventArgs e)
    {
        RunTrade("buy-engine");
    }

    private void OnSellClicked(object? sender, EventArgs e)
    {
        RunTrade("sell-engine");
    }

    private void RunTrade(string op)
    {
        try
        {
            var cmd = new CompanyCommand { Op = op, Station = _stationId, Amount = 1f };
            CompanyCommandResult res = _manager.TryExecuteCompanyCommand(_game, _manager.State, cmd);
            if (res.Ok)
            {
                string amount = res.Amount.ToString("0", CultureInfo.InvariantCulture);
                _result.Text = op == "buy-engine"
                    ? GlobalWarCommsGui.F("GlobalWar/Comms/BoughtFmt", "Bought: -{0}", amount)
                    : GlobalWarCommsGui.F("GlobalWar/Comms/SoldFmt", "Sold: +{0}", amount);
            }
            else
            {
                _result.Text = GlobalWarCommsGui.F("GlobalWar/Comms/TradeErrorFmt", "Failed: {0}", ReasonText(res.Error));
            }
            ModEntry.Log("COMMS trade op=" + op + " station=S" + _stationId.ToString(CultureInfo.InvariantCulture) + " ok=" + (res.Ok ? "true" : "false"));
            Refresh();
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("COMMS trade error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public override void OnCloseClicked(object? sender, EventArgs? args)
    {
        CloseSelf();
    }

    private void CloseSelf()
    {
        try
        {
            if (_game.Gui != null && OpenByGui.TryGetValue(_game.Gui, out Holder holder) && ReferenceEquals(holder.Window, this))
            {
                holder.Window = null;
            }
        }
        catch
        {
            // ignore holder lookup errors
        }
        try
        {
            if (Parent != null)
            {
                this.Unparent();
            }
        }
        catch
        {
            // already unparented
        }
    }

    private void OnUpdating(object? sender, EventArgs e)
    {
        try
        {
            if (Parent == null) return;
            if (!SelfActive)
            {
                CloseSelf();
                return;
            }
            if (!_centered)
            {
                // Centered inside FloatingWindows, same as the vanilla CommWindow placement.
                ScreenRect = Rect.CenteredOn(Parent.RectProvider.ScreenRect.Size / 2f, Size);
                BoundsProvider = Parent.RectProvider;
                _centered = true;
            }
            StrategyState? strategy = _manager.State?.Strategy;
            if (strategy == null)
            {
                CloseSelf();
                return;
            }
            StationRecord? station = FindStation(strategy, _stationId);
            if (station == null || station.DestroyedAtTick > 0 || station.Health <= 0f
                || !_manager.TryGetStationShip(_stationId, out Ship? ship) || ship == null)
            {
                CloseSelf();
                return;
            }
            SimRoot? sim = _game.Sim;
            if (sim == null || !ship.ExistsInSim(sim))
            {
                CloseSelf();
            }
        }
        catch
        {
            CloseSelf();
        }
    }
}
