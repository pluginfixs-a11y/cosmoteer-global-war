using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cosmoteer;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Cosmoteer.Gui;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Cosmoteer.Modes;
using Cosmoteer.Modes.Career;
using Cosmoteer.Modes.Creative;
using Cosmoteer.Ships;
using Halfling;
using Halfling.Events;
using Halfling.Geometry;
using Halfling.Graphics;
using Halfling.Graphics.Text;
using Halfling.Gui;
using Halfling.Gui.Components.Hierarchy;
using Halfling.Input;
using Halfling.Performance;
using HarmonyLib;

namespace GlobalWar;

internal static class BoostGui
{
    private static readonly ConditionalWeakTable<GameGui, InstalledWidgets> Installed = new ConditionalWeakTable<GameGui, InstalledWidgets>();
    private static Texture? _iconTexture;
    private static Sprite? _iconSprite;
    private static bool _languageSubscribed;

    // T73: the listener is a process-lifetime singleton (no GameGui captured); WeakEventHandler drops
    // the subscription only if the target dies, which for this singleton never happens while loaded.
    private sealed class LanguageListener
    {
        public void OnLanguageChanged(object? sender, EventArgs e)
        {
            RefreshHotkey();
        }
    }

    private static readonly LanguageListener Listener = new LanguageListener();

    private sealed class InstalledWidgets
    {
        public ToggledImageButton Button = null!;
    }

    public static void Patch(Harmony harmony, PatchReport report)
    {
        try
        {
            MethodBase? target = AccessTools.DeclaredMethod(typeof(GameModeManager), "CreateModeSpecificGui", Type.EmptyTypes);
            if (target == null)
            {
                throw new MissingMethodException("GameModeManager.CreateModeSpecificGui not found");
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(BoostGui), nameof(CreateModeSpecificGuiPostfix)) { priority = 600 });
            report.Ok("gui.CreateModeSpecificGui");
            if (!_languageSubscribed)
            {
                _languageSubscribed = true;
                WeakEventHandler.SubscribeStatic<EventArgs>(typeof(Strings), "LanguageLoaded", Listener.OnLanguageChanged);
            }
        }
        catch (Exception ex)
        {
            report.Fail("gui.CreateModeSpecificGui", ex);
        }
    }

    private static void CreateModeSpecificGuiPostfix(GameModeManager __instance)
    {
        try
        {
            // T06-fix (score A): the tracked game is only needed by the Global War settings dialog; tracking
            // Career/Creative multiplayer games left a stale "multiplayer" lock in the main menu after exit
            // (only GlobalWarGameModeManager.Dispose calls ClearCurrentGame).
            if (__instance is GlobalWarGameModeManager)
            {
                ModEntry.SetCurrentGame(__instance.Game);
            }
            if (__instance is not CareerGameModeManager && __instance is not CreativeGameModeManager && __instance is not GlobalWarGameModeManager)
            {
                return;
            }
            GameRoot game = __instance.Game;
            // T05-fix: Creative uses the sentinel LocalPlayerIndex = -4 for every human AND observer;
            // require that the local player id actually resolves to a human index (an observer has only
            // an observer index, so TryGetHumanPlayerIndex returns false and gets no boost GUI).
            bool creativeSentinel = __instance is CreativeGameModeManager && game != null && game.NetManager != null
                && game.LocalPlayerIndex == BoostNetRules.CreativePlayerIndex
                && game.TryGetHumanPlayerIndex(game.NetManager.LocalPlayerID, out int selfIndex)
                && selfIndex == BoostNetRules.CreativePlayerIndex;
            if (game == null || game.Gui == null || game.Gui.ShipGui == null || game.NetManager == null || game.NetManager.IsViewingReplay
                || (game.NetManager.IsMultiplayer && game.LocalPlayerIndex < 0 && !creativeSentinel))
            {
                return;
            }
            if (Installed.TryGetValue(game.Gui, out _))
            {
                return;
            }
            Install(game);
            ModEntry.Log("GUI installed for " + __instance.GetType().Name);
        }
        catch (Exception ex)
        {
            ModEntry.Log("GUI install error: " + ex);
        }
    }

    private static Sprite LoadIcon()
    {
        if (_iconSprite != null)
        {
            return _iconSprite;
        }
        using Stream stream = typeof(BoostGui).Assembly.GetManifestResourceStream("GlobalWar.boost_icon.png")
            ?? throw new InvalidOperationException("Missing embedded resource GlobalWar.boost_icon.png");
        TextureData data = TextureData.LoadFrom(stream);
        try
        {
            _iconTexture = App.Graphics.Textures.Create(data, TextureSampleMode.Linear, TextureUVMode.Clamp, TextureUVMode.Clamp, PerformanceMode.Immutable, null);
            _iconSprite = new Sprite(_iconTexture);
            return _iconSprite;
        }
        finally
        {
            data.Dispose();
        }
    }

    private static CustomInput CreateHotkey()
    {
        string configured = BoostManager.Cfg.Hotkey;
        if (!GlobalWarHotkey.TryParse(configured, out ViKey key))
        {
            throw new InvalidOperationException("BOOST hotkey error: '" + configured + "' is not a valid key name");
        }
        return new CustomInput(InputContexts.SHIP_CONTROL, key);
    }

    private static string BuildTooltip()
    {
        return F("GlobalWar/BoostTooltip", "<b>Super Boost</b>\n\nFlight at enormous speed at the cost of shields and weapons. Hotkey: {0}.", BoostManager.Cfg.Hotkey);
    }

    internal static void RefreshHotkey()
    {
        try
        {
            string keyName = BoostManager.Cfg.Hotkey.Trim();
            int count = 0;
            foreach (KeyValuePair<GameGui, InstalledWidgets> entry in Installed)
            {
                ToggledImageButton button = entry.Value.Button;
                button.Hotkey = CreateHotkey();
                string tooltip = BuildTooltip();
                button.ToolTips.Text = tooltip;
                button.ToolTips.InputDisabledText = tooltip;
                count++;
            }
            ModEntry.Log("GUI hotkey updated to " + keyName + " (" + count + " gui)");
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("GUI hotkey error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string L(string key, string fallback)
    {
        return Strings.TryGetText(key, out string? text) && !string.IsNullOrEmpty(text) ? text : fallback;
    }

    private static string F(string key, string fallback, params object[] args)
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

    private static void Install(GameRoot game)
    {
        ToggledImageButton button = new ToggledImageButton(LoadIcon(), ShipGui.SHIP_COMMAND_SWITCH);
        button.Hotkey = CreateHotkey();
        string tooltip = BuildTooltip();
        button.ToolTips.Text = tooltip;
        button.ToolTips.InputDisabledText = tooltip;
        game.Gui.ShipGui.ShipsCard._commandsBox.AddChild(button);
        Installed.Add(game.Gui, new InstalledWidgets { Button = button });

        Label indicator = new Label
        {
            AnchorRect = AnchorPresets.TopCenter,
            X = -420f,
            Y = 150f,
            Size = new Vector2(840f, 64f),
            SelfInputActive = false
        };
        indicator.TextRenderer.Font = WidgetRules.Instance.ShadowGlowFont;
        indicator.TextRenderer.FontSize = 22;
        indicator.TextRenderer.HAlignment = HAlignment.Center;
        indicator.TextRenderer.OversizeMode = OversizeMode.Wrap;
        indicator.TextRenderer.XmlFormatting = false;
        game.Gui.RootWidget.AddChild(indicator);

        ProgressBar bar = new ProgressBar(WidgetRules.Instance.ThinProgressBarGood)
        {
            AnchorRect = AnchorPresets.TopCenter,
            X = -220f,
            Y = 214f,
            Size = new Vector2(440f, 10f),
            EmptyValue = 0f,
            FullValue = 1f,
            SelfActive = false
        };
        game.Gui.RootWidget.AddChild(bar);

        button.Clicked += (_, _) =>
        {
            try
            {
                var ships = new List<Ship>();
                foreach (Ship ship in game.Sim.PlayerInput.SelectedCommandableShips)
                {
                    if (IsOwnedByLocal(game, ship) && BoostManager.IsEligible(ship))
                    {
                        ships.Add(ship);
                    }
                }
                if (ships.Count == 0)
                {
                    Ship? single = game.Sim.PlayerInput.GetSingleSelectedShip(true);
                    if (single != null && IsOwnedByLocal(game, single) && BoostManager.IsEligible(single))
                    {
                        ships.Add(single);
                    }
                }
                if (ships.Count > 0)
                {
                    BoostNetwork.RequestToggle(game, ships);
                }
            }
            catch (Exception ex)
            {
                ModEntry.Log("GUI click error: " + ex.GetType().Name + ": " + ex.Message);
            }
        };

        ((IFrameEvents)game.Gui).BeforeFrameInput += (_, _) =>
        {
            try
            {
                UpdateFrame(game, button, indicator, bar);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("GUI update error: " + ex.GetType().Name + ": " + ex.Message);
            }
        };
    }

    /// <summary>
    /// T05-fix: Creative ships carry Metadata.PlayerIndex 0 while the local human index is the
    /// sentinel -4, so ownership there follows vanilla CommandManager.IsCommandableBy(-4) (any ship).
    /// </summary>
    private static bool IsOwnedByLocal(GameRoot game, Ship? ship)
    {
        if (ship == null)
        {
            return false;
        }
        bool creativeSentinel = game.Mode is CreativeGameModeManager
            && game.LocalPlayerIndex == BoostNetRules.CreativePlayerIndex
            && game.NetManager != null
            && game.TryGetHumanPlayerIndex(game.NetManager.LocalPlayerID, out int self)
            && self == BoostNetRules.CreativePlayerIndex;
        return BoostNetRules.IsShipOwnedByLocal(
            creativeSentinel, game.LocalPlayerIndex, ship.Metadata.PlayerIndex, ship.Commands.IsCommandableBy(game.LocalPlayerIndex));
    }

    private static void Hide(BoostGuiWidgets widgets)
    {
        widgets.Button.IsSelected = false;
        widgets.Indicator.Text = "";
        widgets.Bar.SelfActive = false;
        widgets.Bar.Value = 0f;
    }

    private struct BoostGuiWidgets
    {
        public ToggledImageButton Button;
        public Label Indicator;
        public ProgressBar Bar;
    }

    private static void UpdateFrame(GameRoot game, ToggledImageButton button, Label indicator, ProgressBar bar)
    {
        var widgets = new BoostGuiWidgets { Button = button, Indicator = indicator, Bar = bar };
        Ship? single = game.Sim.PlayerInput.GetSingleSelectedShip(true);
        bool owned = single != null && IsOwnedByLocal(game, single);
        bool eligible = owned && BoostManager.IsEligible(single);
        button.SelfActive = eligible;
        button.SelfInputActive = eligible;

        if (!eligible)
        {
            Hide(widgets);
            return;
        }

        BoostManager.TryGetState(single!, out ShipBoostState? state);
        BoostPhase phase = state != null ? state.Timers.Phase : BoostPhase.Idle;
        if (phase == BoostPhase.Idle)
        {
            // Idle (including just after Recovery): no indicators and no hints at all.
            Hide(widgets);
            return;
        }

        double now = (double)game.Sim.LogicalTime;
        button.IsSelected = phase == BoostPhase.Charging || phase == BoostPhase.Active;
        if (phase == BoostPhase.Active)
        {
            // Active: no persistent banner; speed and the selected button are enough.
            indicator.Text = "";
            bar.SelfActive = false;
            bar.Value = 0f;
            return;
        }

        string status;
        float barValue;
        bool good = true;
        if (phase == BoostPhase.Charging)
        {
            double remaining = Math.Max(0.0, BoostManager.Cfg.ChargeSeconds - (now - state!.Timers.PhaseStart));
            status = F("GlobalWar/BoostCharging", "BOOST: CHARGING {0:0} s", remaining);
            barValue = (float)state.Timers.PhaseFraction(now);
        }
        else
        {
            double remaining = Math.Max(0.0, state!.Timers.RecoveryDuration - (now - state.Timers.PhaseStart));
            status = F("GlobalWar/BoostRecovery", "BOOST: BRAKING {0:0} s", remaining);
            barValue = (float)state.Timers.PhaseFraction(now);
            good = false;
        }
        indicator.Text = status;
        indicator.TextRenderer.Color = good ? WidgetRules.Instance.GoodTextColor : WidgetRules.Instance.BadTextColor;
        bar.SelfActive = true;
        bar.Value = Math.Clamp(barValue, 0f, 1f);
    }
}
