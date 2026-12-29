using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer.Gui;
using Cosmoteer.Gui.SettingsConfig;
using Cosmoteer.Input;
using Cosmoteer.Localization;
using Halfling;
using Halfling.Geometry;
using Halfling.Gui;
using Halfling.Gui.Components.Hierarchy;
using Halfling.Gui.Dialogs;
using Halfling.Graphics.Text;

namespace GlobalWar;

internal sealed class GlobalWarSettingsPanel
{
    private GlobalWarConfig? _draft;
    private FloatEditField? _chargeSeconds;
    private FloatEditField? _baseMultiplier;
    private FloatEditField? _bonusPerSuperEngine;
    private FloatEditField? _maxMultiplier;
    private FloatEditField? _smallShipMassTonnes;
    private FloatEditField? _hugeShipMassTonnes;
    private FloatEditField? _hugeShipSizeScale;
    private FloatEditField? _chargeMaxSpeedFactor;
    private FloatEditField? _activeTurnRateFactor;
    private FloatEditField? _recoverySeconds;
    private FloatEditField? _recoverySmallScale;
    private FloatEditField? _recoveryHugeScale;
    private TextEditField? _hotkey;
    private ToggleButton? _aiBoost;
    private FloatEditField? _rwrMinAlpha;
    private TextEditField? _radarModeHotkey;
    private TextEditField? _radarPassiveHotkey;
    private TextEditField? _radarLockHotkey;
    private ToggleButton? _forceUnlimited;
    private Label? _restartHint;

    public void Build(LayoutBox<Widget, Widget> parent, GlobalWarConfig draft)
    {
        _draft = draft;
        AddSection(parent, "GlobalWar/SettingsSectionLive");

        _chargeSeconds = AddFloat(parent, draft.Boost.ChargeSeconds, 0.1f, 120f, "ChargeSeconds");
        _baseMultiplier = AddFloat(parent, draft.Boost.BaseMultiplier, 1f, 100f, "BaseMultiplier");
        _bonusPerSuperEngine = AddFloat(parent, draft.Boost.BonusPerSuperEngine, 0f, 50f, "BonusPerSuperEngine");
        _maxMultiplier = AddFloat(parent, draft.Boost.MaxMultiplier, 1f, 100f, "MaxMultiplier");
        _smallShipMassTonnes = AddFloat(parent, draft.Boost.SmallShipMassTonnes, 1f, 1_000_000f, "SmallShipMassTonnes");
        _hugeShipMassTonnes = AddFloat(parent, draft.Boost.HugeShipMassTonnes, 2f, 10_000_000f, "HugeShipMassTonnes");
        _hugeShipSizeScale = AddFloat(parent, draft.Boost.HugeShipSizeScale, 0.01f, 1f, "HugeShipSizeScale");
        _chargeMaxSpeedFactor = AddFloat(parent, draft.Boost.ChargeMaxSpeedFactor, 0.01f, 1f, "ChargeMaxSpeedFactor");
        _activeTurnRateFactor = AddFloat(parent, draft.Boost.ActiveTurnRateFactor, 0.01f, 1f, "ActiveTurnRateFactor");
        _recoverySeconds = AddFloat(parent, draft.Boost.RecoverySeconds, 0.1f, 120f, "RecoverySeconds");
        _recoverySmallScale = AddFloat(parent, draft.Boost.RecoverySmallScale, 0.01f, 10f, "RecoverySmallScale");
        _recoveryHugeScale = AddFloat(parent, draft.Boost.RecoveryHugeScale, 0.01f, 10f, "RecoveryHugeScale");

        _hotkey = new TextEditField(TextEditField.DefaultSingleLine);
        _hotkey.MaxTextLength = 16;
        _hotkey.Text = draft.Boost.Hotkey;
        _hotkey.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/HotkeyTip");
        parent.AddChild(UITools.WrapInLabeledBox(_hotkey, Strings.KeyString("GlobalWar/Settings/Hotkey"), 55f));

        _aiBoost = new ToggleButton(ToggleButton.Style.Check);
        _aiBoost.Height = 32f;
        _aiBoost.TextProvider = Strings.KeyString("GlobalWar/Settings/AiBoostEnabled");
        _aiBoost.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/AiBoostEnabledTip");
        _aiBoost.IsSelected = draft.Boost.AiBoostEnabled;
        parent.AddChild(_aiBoost);

        AddSection(parent, "GlobalWar/SettingsSectionRadar");

        _rwrMinAlpha = AddFloat(parent, draft.Radar.RwrMinAlpha, 0.2f, 1f, "RwrMinAlpha");

        _radarModeHotkey = new TextEditField(TextEditField.DefaultSingleLine);
        _radarModeHotkey.MaxTextLength = 16;
        _radarModeHotkey.Text = draft.Radar.ModeHotkey;
        _radarModeHotkey.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/RadarModeHotkeyTip");
        parent.AddChild(UITools.WrapInLabeledBox(_radarModeHotkey, Strings.KeyString("GlobalWar/Settings/RadarModeHotkey"), 55f));

        _radarPassiveHotkey = new TextEditField(TextEditField.DefaultSingleLine);
        _radarPassiveHotkey.MaxTextLength = 16;
        _radarPassiveHotkey.Text = draft.Radar.PassiveHotkey;
        _radarPassiveHotkey.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/RadarPassiveHotkeyTip");
        parent.AddChild(UITools.WrapInLabeledBox(_radarPassiveHotkey, Strings.KeyString("GlobalWar/Settings/RadarPassiveHotkey"), 55f));

        _radarLockHotkey = new TextEditField(TextEditField.DefaultSingleLine);
        _radarLockHotkey.MaxTextLength = 16;
        _radarLockHotkey.Text = draft.Radar.LockHotkey;
        _radarLockHotkey.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/RadarLockHotkeyTip");
        parent.AddChild(UITools.WrapInLabeledBox(_radarLockHotkey, Strings.KeyString("GlobalWar/Settings/RadarLockHotkey"), 55f));

        AddSection(parent, "GlobalWar/SettingsSectionRestart");

        _forceUnlimited = new ToggleButton(ToggleButton.Style.Check);
        _forceUnlimited.Height = 32f;
        _forceUnlimited.TextProvider = Strings.KeyString("GlobalWar/Settings/ForceUnlimited");
        _forceUnlimited.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/ForceUnlimitedTip");
        _forceUnlimited.IsSelected = draft.Limits.ForceUnlimitedLinearVelocity;
        parent.AddChild(_forceUnlimited);

        _restartHint = new Label();
        _restartHint.TextProvider = Strings.KeyString("GlobalWar/SettingsRestartHint");
        _restartHint.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        _restartHint.TextRenderer.OversizeMode = OversizeMode.Wrap;
        _restartHint.TextRenderer.XmlFormatting = false;
        _restartHint.TextRenderer.Padding = new Borders(0f, 6f, 0f, 0f);
        _restartHint.SelfActive = false;
        parent.AddChild(_restartHint);

        UpdateRestartHint();
    }

    private static void AddSection(LayoutBox<Widget, Widget> parent, string key)
    {
        Label label = new Label();
        label.TextProvider = Strings.KeyString(key);
        label.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        label.TextRenderer.FontSize = 20;
        label.TextRenderer.Padding = new Borders(0f, 6f, 0f, 2f);
        label.TextRenderer.XmlFormatting = false;
        parent.AddChild(label);
    }

    private static FloatEditField AddFloat(LayoutBox<Widget, Widget> parent, double current, float min, float max, string name)
    {
        FloatEditField field = new FloatEditField();
        field.MinValue = min;
        field.MaxValue = max;
        field.Value = (float)current;
        field.ToolTips.TextProvider = Strings.KeyString("GlobalWar/Settings/" + name + "Tip");
        parent.AddChild(UITools.WrapInLabeledBox(field, Strings.KeyString("GlobalWar/Settings/" + name), 55f));
        return field;
    }

    public void CommitWidgets()
    {
        if (_draft == null)
        {
            return;
        }
        if (_chargeSeconds != null) _draft.Boost.ChargeSeconds = _chargeSeconds.Value;
        if (_baseMultiplier != null) _draft.Boost.BaseMultiplier = _baseMultiplier.Value;
        if (_bonusPerSuperEngine != null) _draft.Boost.BonusPerSuperEngine = _bonusPerSuperEngine.Value;
        if (_maxMultiplier != null) _draft.Boost.MaxMultiplier = _maxMultiplier.Value;
        if (_smallShipMassTonnes != null) _draft.Boost.SmallShipMassTonnes = _smallShipMassTonnes.Value;
        if (_hugeShipMassTonnes != null) _draft.Boost.HugeShipMassTonnes = _hugeShipMassTonnes.Value;
        if (_hugeShipSizeScale != null) _draft.Boost.HugeShipSizeScale = _hugeShipSizeScale.Value;
        if (_chargeMaxSpeedFactor != null) _draft.Boost.ChargeMaxSpeedFactor = _chargeMaxSpeedFactor.Value;
        if (_activeTurnRateFactor != null) _draft.Boost.ActiveTurnRateFactor = _activeTurnRateFactor.Value;
        if (_recoverySeconds != null) _draft.Boost.RecoverySeconds = _recoverySeconds.Value;
        if (_recoverySmallScale != null) _draft.Boost.RecoverySmallScale = _recoverySmallScale.Value;
        if (_recoveryHugeScale != null) _draft.Boost.RecoveryHugeScale = _recoveryHugeScale.Value;
        if (_hotkey != null) _draft.Boost.Hotkey = _hotkey.Text;
        if (_aiBoost != null) _draft.Boost.AiBoostEnabled = _aiBoost.IsSelected;
        if (_rwrMinAlpha != null) _draft.Radar.RwrMinAlpha = _rwrMinAlpha.Value;
        if (_radarModeHotkey != null) _draft.Radar.ModeHotkey = _radarModeHotkey.Text;
        if (_radarPassiveHotkey != null) _draft.Radar.PassiveHotkey = _radarPassiveHotkey.Text;
        if (_radarLockHotkey != null) _draft.Radar.LockHotkey = _radarLockHotkey.Text;
        if (_forceUnlimited != null) _draft.Limits.ForceUnlimitedLinearVelocity = _forceUnlimited.IsSelected;
    }

    public void UpdateRestartHint()
    {
        if (_restartHint == null || _draft == null)
        {
            return;
        }
        bool valid = CollectErrors(_draft).Count == 0;
        _restartHint.SelfActive = valid && LimitsDifferFromApplied(_draft);
    }

    public static GlobalWarConfig LoadConfigForUi(string context, out string? error)
    {
        error = null;
        try
        {
            return GlobalWarConfigIO.LoadOrCreate(ModEntry.ConfigPath, ModEntry.Log);
        }
        catch (Exception ex)
        {
            // T14: the dialog gets a localized generic text; raw exception details stay in the log only.
            ModEntry.Log("CONFIG load error (" + context + "): " + ex.GetType().Name + ": " + ex.Message);
            error = Strings.GetText("GlobalWar/SettingsLoadError");
            return new GlobalWarConfig();
        }
    }

    public static void ShowError(string message)
    {
        try
        {
            // The message is already player-facing localized text (SettingsLoadError).
            _ = OneButtonDialog.Show(message);
        }
        catch (Exception ex)
        {
            ModEntry.Log("CONFIG error dialog failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static List<string> CollectErrors(GlobalWarConfig draft)
    {
        var errors = GlobalWarConfigIO.ValidateAll(draft);
        if (draft.Boost != null && !GlobalWarHotkey.TryParse(draft.Boost.Hotkey, out _))
        {
            // The validator hook reports the hotkey error in English; the settings dialog shows one
            // localized message for it instead of two lines for the same mistake.
            errors.RemoveAll(e => e.StartsWith("Boost.Hotkey ", StringComparison.Ordinal));
            errors.Add(Strings.FormatText("GlobalWar/SettingsHotkeyInvalidFmt", draft.Boost.Hotkey));
        }
        if (draft.Radar != null)
        {
            errors.RemoveAll(e => e.StartsWith("Radar.ModeHotkey ", StringComparison.Ordinal));
            errors.RemoveAll(e => e.StartsWith("Radar.PassiveHotkey ", StringComparison.Ordinal));
            errors.RemoveAll(e => e.StartsWith("Radar.LockHotkey ", StringComparison.Ordinal));
            if (!RadarHotkey.IsValid(draft.Radar.ModeHotkey))
            {
                errors.Add(Strings.FormatText("GlobalWar/SettingsRadarModeHotkeyInvalidFmt", draft.Radar.ModeHotkey ?? ""));
            }
            if (!RadarHotkey.IsValid(draft.Radar.PassiveHotkey))
            {
                errors.Add(Strings.FormatText("GlobalWar/SettingsRadarPassiveHotkeyInvalidFmt", draft.Radar.PassiveHotkey ?? ""));
            }
            if (!RadarHotkey.IsValid(draft.Radar.LockHotkey))
            {
                errors.Add(Strings.FormatText("GlobalWar/SettingsRadarLockHotkeyInvalidFmt", draft.Radar.LockHotkey ?? ""));
            }
        }
        return errors;
    }

    public static bool LimitsDifferFromApplied(GlobalWarConfig config)
    {
        // ShipPhysics applies ForceUnlimitedLinearVelocity only at construction, so this setting is
        // the only one that still needs a game restart (compared against the startup value, not the
        // live flag updated by ApplyLiveConfig for newly spawned ships).
        return config.Limits.ForceUnlimitedLinearVelocity != Limits.StartupForceUnlimitedLinearVelocity;
    }

    public static bool ApplyDraft(GlobalWarConfig draft)
    {
        // T06: live config apply in multiplayer would desync boost tuning/radar rules between peers.
        if (ModEntry.IsMultiplayerGame())
        {
            ModEntry.Log("CONFIG apply blocked: multiplayer session");
            _ = OneButtonDialog.Show(Strings.GetText("GlobalWar/SettingsMultiplayerLocked"));
            return false;
        }
        var errors = CollectErrors(draft);
        if (errors.Count > 0)
        {
            // T14: player sees one localized message; the detailed validation errors stay in the log.
            string joined = string.Join("; ", errors);
            ModEntry.Log("CONFIG invalid: " + joined);
            _ = OneButtonDialog.Show(Strings.GetText("GlobalWar/SettingsInvalidGeneric"));
            return false;
        }
        try
        {
            GlobalWarConfigIO.Save(ModEntry.ConfigPath, draft, ModEntry.Log);
            ModEntry.ApplyLiveConfig(GlobalWarConfigIO.Clone(draft));
            ModEntry.Log("CONFIG apply ok: base=" + draft.Boost.BaseMultiplier.ToString(CultureInfo.InvariantCulture) + " hotkey=" + draft.Boost.Hotkey);
            return true;
        }
        catch (Exception ex)
        {
            ModEntry.Log("CONFIG apply error: " + ex.GetType().Name + ": " + ex.Message);
            // Never show raw exception text (usually English) to the player; details stay in the log.
            _ = OneButtonDialog.Show(Strings.GetText("GlobalWar/SettingsApplyError"));
            return false;
        }
    }
}

internal sealed class GlobalWarSettingsTab : SettingsTab
{
    private readonly GlobalWarSettingsPanel _panel = new();
    private GlobalWarConfig _saved;
    private GlobalWarConfig _draft;
    private ScrollBox? _page;
    private bool _pageHooked;
    private string? _pendingConfigError;

    public GlobalWarSettingsTab()
    {
        _saved = GlobalWarSettingsPanel.LoadConfigForUi("settings tab", out string? error);
        _pendingConfigError = error;
        _draft = GlobalWarConfigIO.Clone(_saved);
    }

    private void ShowPendingConfigError()
    {
        if (_pendingConfigError == null)
        {
            return;
        }
        string message = _pendingConfigError;
        _pendingConfigError = null;
        GlobalWarSettingsPanel.ShowError(message);
    }

    public override bool HasChanges()
    {
        _panel.CommitWidgets();
        return !string.Equals(GlobalWarConfigIO.Serialize(_draft), GlobalWarConfigIO.Serialize(_saved), StringComparison.Ordinal);
    }

    private bool IsDraftValid(out List<string> errors)
    {
        _panel.CommitWidgets();
        errors = GlobalWarSettingsPanel.CollectErrors(_draft);
        return errors.Count == 0;
    }

    public override bool RequiresRestart
    {
        get
        {
            _panel.CommitWidgets();
            if (GlobalWarSettingsPanel.LimitsDifferFromApplied(_saved))
            {
                return true;
            }
            return IsDraftValid(out _) && GlobalWarSettingsPanel.LimitsDifferFromApplied(_draft);
        }
    }

    public override void ApplySettings()
    {
        _panel.CommitWidgets();
        if (!HasChanges())
        {
            return;
        }
        if (!GlobalWarSettingsPanel.ApplyDraft(_draft))
        {
            return;
        }
        _saved = GlobalWarConfigIO.Clone(_draft);
        _panel.UpdateRestartHint();
    }

    public override void RevertSettings()
    {
        GlobalWarConfig loaded = GlobalWarSettingsPanel.LoadConfigForUi("settings revert", out string? error);
        if (error != null)
        {
            // Never push a dialog from RevertSettings: SettingsDialog.OnCancelClicked pops itself right after.
            _pendingConfigError = error;
            return;
        }
        _saved = loaded;
        _draft = GlobalWarConfigIO.Clone(_saved);
        if (_page != null)
        {
            _page.Children.Clear();
            BuildPage();
        }
    }

    public override void CreateSettingsGui(ScrollBox page)
    {
        _page = page;
        if (!_pageHooked)
        {
            ((IFrameEvents)page).BeforeFrameInput += (_, _) =>
            {
                if (ReferenceEquals(_page, page))
                {
                    _panel.CommitWidgets();
                    _panel.UpdateRestartHint();
                    ShowPendingConfigError();
                }
            };
            _pageHooked = true;
        }
        page.Children.Clear();
        BuildPage();
    }

    private void BuildPage()
    {
        if (_page == null)
        {
            return;
        }
        LayoutBox box = CreateCategoryBox(_page, Strings.KeyString("GlobalWar/SettingsTitle"));
        _panel.Build(box, _draft);
    }
}

internal sealed class GlobalWarSettingsDialog : DialogBase
{
    private readonly GlobalWarSettingsPanel _panel = new();
    private GlobalWarConfig _saved;
    private GlobalWarConfig _draft;
    private string? _pendingConfigError;

    public GlobalWarSettingsDialog()
    {
        _saved = GlobalWarSettingsPanel.LoadConfigForUi("settings dialog", out string? error);
        _pendingConfigError = error;
        _draft = GlobalWarConfigIO.Clone(_saved);

        ToolTipBox toolTipBox = new ToolTipBox();
        AddDropTarget(toolTipBox);
        ToolTipDisplay = toolTipBox;

        LayoutBox layout = new LayoutBox(WidgetRules.Instance.MaskedLayoutBox);
        layout.AnchorRect = AnchorPresets.Center;
        layout.Left = -320f;
        layout.Right = 320f;
        layout.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        layout.AutoSize.Anchor = new Vector2(0.5f, 0.5f);
        layout.Children.BorderPadding = new Borders(10f);
        layout.Children.WidgetPadding = new Vector2(10f, 10f);
        layout.Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        AddChild(layout);

        Label title = new Label();
        title.TextProvider = Strings.KeyString("GlobalWar/SettingsTitle");
        title.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        title.TextRenderer.FontSize = 24;
        title.TextRenderer.Padding = new Borders(10f);
        title.TextRenderer.XmlFormatting = false;
        layout.AddChild(title);

        ScrollBox scroll = new ScrollBox();
        scroll.NineSlice.Flags = NineSliceFlags.None;
        scroll.Height = 560f;
        scroll.ScrollBarController.ShowVertical = ScrollBarShowMode.WhenNeeded;
        scroll.Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        scroll.Children.WidgetPadding = new Vector2(10f, 8f);
        layout.AddChild(scroll);
        _panel.Build(scroll, _draft);

        LayoutBox buttons = new LayoutBox();
        buttons.NineSlice.Flags = NineSliceFlags.None;
        buttons.Height = 40f;
        buttons.Children.LayoutAlgorithm = LayoutAlgorithms.StretchLeftToRight;
        buttons.Children.WidgetPadding = new Vector2(10f, 0f);
        layout.AddChild(buttons);

        Button applyButton = new Button(WidgetRules.Instance.OkayButton);
        applyButton.PercentileWidth = 50f;
        applyButton.TextProvider = Strings.KeyString("GlobalWar/SettingsApply");
        applyButton.Clicked += (_, _) => OnApplyClicked();
        buttons.AddChild(applyButton);

        Button closeButton = new Button();
        closeButton.PercentileWidth = 50f;
        closeButton.TextProvider = Strings.KeyString("GlobalWar/SettingsClose");
        closeButton.Hotkey = Inputs.General.Cancel;
        closeButton.Clicked += (_, _) => App.Director.PopState(this);
        buttons.AddChild(closeButton);

        ((IFrameEvents)this).BeforeFrameInput += (_, _) =>
        {
            _panel.CommitWidgets();
            _panel.UpdateRestartHint();
            if (_pendingConfigError != null)
            {
                string message = _pendingConfigError;
                _pendingConfigError = null;
                GlobalWarSettingsPanel.ShowError(message);
            }
        };

        WidgetRules.AddDialogTweens(this);
        WidgetRules.AddBlur(layout);
    }

    private void OnApplyClicked()
    {
        _panel.CommitWidgets();
        if (string.Equals(GlobalWarConfigIO.Serialize(_draft), GlobalWarConfigIO.Serialize(_saved), StringComparison.Ordinal))
        {
            ModEntry.Log("CONFIG apply skipped: no changes");
            return;
        }
        if (!GlobalWarSettingsPanel.ApplyDraft(_draft))
        {
            return;
        }
        _saved = GlobalWarConfigIO.Clone(_draft);
        _panel.UpdateRestartHint();
    }
}
