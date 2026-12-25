using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Gui;
using Cosmoteer.Localization;
using Cosmoteer.Modes;
using Halfling;
using Halfling.Geometry;
using Halfling.Graphics;
using Halfling.Graphics.Text;
using Halfling.Gui;
using Halfling.Gui.Components.DataBinding;
using Halfling.Gui.Components.Hierarchy;
using Halfling.Gui.Components.Selection;
using Halfling.Performance;

namespace GlobalWar;

[SPGameModeConfig("GlobalWarMode", "GlobalWar/ModeName", "GlobalWar/ModeDescription", "LargeIcon", SortOrder = 0)]
internal sealed class GlobalWarSPModeConfigGui : SPModeConfigGui
{
    private static ISprite? _largeIcon;

    private readonly DropList _playMode;
    private readonly DropList _difficulty;
    private readonly ULongEditField _seed;
    private readonly DropList _worldSize;
    private readonly Label _worldHint;
    private List<float> _sizeRadii = new List<float>();
    private bool _suppressSizeEvents;
    private string? _pendingConfigError;

    public static ISprite LargeIcon
    {
        get
        {
            if (_largeIcon != null)
            {
                return _largeIcon;
            }
            using Stream stream = typeof(GlobalWarSPModeConfigGui).Assembly.GetManifestResourceStream("GlobalWar.mode_large.png")
                ?? throw new InvalidOperationException("Missing embedded resource GlobalWar.mode_large.png");
            TextureData data = TextureData.LoadFrom(stream);
            Texture texture;
            try
            {
                texture = App.Graphics.Textures.Create(data, TextureSampleMode.Linear, TextureUVMode.Clamp, TextureUVMode.Clamp, PerformanceMode.Immutable, null);
            }
            finally
            {
                data.Dispose();
            }
            _largeIcon = new Sprite(texture);
            return _largeIcon;
        }
    }

    public override bool CanStartNewGame => SelectedRadius() == Limits.WorldRadius;

    public GlobalWarSPModeConfigGui()
    {
        Children.LayoutAlgorithm = LayoutAlgorithms.StretchTopToBottom;
        Children.BorderPadding = new Borders(10f);
        Children.WidgetPadding = new Vector2(10f, 10f);

        _playMode = new DropList();
        _playMode.ToolTips.TextProvider = Strings.KeyString("GlobalWar/PlayModeTip");
        _playMode.ListBox.Children.BindToData(new[] { GlobalWarPlayMode.Main, GlobalWarPlayMode.Observer, GlobalWarPlayMode.DevShow }, mode =>
        {
            ListItem item = new ListItem();
            item.TextProvider = Strings.KeyString(ModeKey(mode));
            return item;
        });
        _playMode.ListBox.Children[0].IsSelected = true;
        SPModeConfigGui.WrapInLabeledBox(_playMode, this, Strings.KeyString("GlobalWar/PlayModeLabel"), 45f);

        _difficulty = new DropList();
        _difficulty.ToolTips.TextProvider = Strings.KeyString("GlobalWar/DifficultyTip");
        _difficulty.ListBox.Children.BindToData(new[] { GlobalWarDifficulty.Easy, GlobalWarDifficulty.NormalPlus, GlobalWarDifficulty.Hard }, difficulty =>
        {
            ListItem item = new ListItem();
            item.TextProvider = Strings.KeyString(DifficultyKey(difficulty));
            return item;
        });
        _difficulty.ListBox.Children[(int)GlobalWarDifficulty.NormalPlus].IsSelected = true;
        SPModeConfigGui.WrapInLabeledBox(_difficulty, this, Strings.KeyString("GlobalWar/DifficultyLabel"), 45f);

        _seed = new ULongEditField();
        _seed.Value = App.Rand.UInt64();
        _seed.ToolTips.TextProvider = Strings.KeyString("GlobalWar/SeedTip");
        SPModeConfigGui.WrapInLabeledBox(_seed, this, Strings.KeyString("GlobalWar/SeedLabel"), 45f);

        _worldSize = new DropList();
        _worldSize.ToolTips.TextProvider = Strings.KeyString("GlobalWar/WorldSizeTip");
        SPModeConfigGui.WrapInLabeledBox(_worldSize, this, Strings.KeyString("GlobalWar/WorldSizeLabel"), 45f);
        ((ISelectionManager)_worldSize.ListBox.SelectionManager).WidgetSelected += (_, _) => OnWorldSizeChanged();

        _worldHint = new Label();
        _worldHint.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        _worldHint.TextRenderer.OversizeMode = OversizeMode.Wrap;
        _worldHint.TextRenderer.XmlFormatting = false;
        _worldHint.TextRenderer.Padding = new Borders(0f, 0f, 0f, 6f);
        AddChild(_worldHint);

        RebuildWorldSizeOptions();

        Button settingsButton = new Button();
        settingsButton.Height = 32f;
        settingsButton.TextProvider = Strings.KeyString("GlobalWar/SettingsButton");
        settingsButton.Clicked += (_, _) =>
        {
            try
            {
                App.Director.PushState(new GlobalWarSettingsDialog(OnSettingsApplied));
            }
            catch (Exception ex)
            {
                ModEntry.Log("CONFIG dialog open error: " + ex.GetType().Name + ": " + ex.Message);
            }
        };
        AddChild(settingsButton);
        ((IFrameEvents)this).BeforeFrameInput += (_, _) => ShowPendingConfigError();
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

    private static string ModeKey(GlobalWarPlayMode mode)
    {
        return mode switch
        {
            GlobalWarPlayMode.Observer => "GlobalWar/ModeNameObserver",
            GlobalWarPlayMode.DevShow => "GlobalWar/ModeNameDevShow",
            _ => "GlobalWar/ModeNameMain"
        };
    }

    private static string DifficultyKey(GlobalWarDifficulty difficulty)
    {
        return difficulty switch
        {
            GlobalWarDifficulty.Easy => "GlobalWar/DifficultyEasy",
            GlobalWarDifficulty.Hard => "GlobalWar/DifficultyHard",
            _ => "GlobalWar/DifficultyNormalPlus"
        };
    }

    private static string SizeKeyFor(float radius, float applied, float configured)
    {
        if (radius == GlobalWarStateRules.WorldRadiusPresets[0]) return "GlobalWar/SizeCompact";
        if (radius == GlobalWarStateRules.WorldRadiusPresets[1]) return "GlobalWar/SizeStandard";
        if (radius == GlobalWarStateRules.WorldRadiusPresets[2]) return "GlobalWar/SizeLarge";
        if (radius == applied && applied != configured) return "GlobalWar/SizeAppliedCustomFmt";
        return "GlobalWar/SizeConfigCustomFmt";
    }

    private static int IndexOfRadius(List<float> radii, float radius)
    {
        for (int i = 0; i < radii.Count; i++)
        {
            if (radii[i] == radius)
            {
                return i;
            }
        }
        return -1;
    }

    private void RebuildWorldSizeOptions()
    {
        GlobalWarConfig cfg = GlobalWarSettingsPanel.LoadConfigForUi("new game form", out string? error);
        if (error != null)
        {
            _pendingConfigError = error;
        }
        float applied = Limits.WorldRadius;
        float configured = cfg.Limits.WorldRadiusMeters;
        List<float> radii = new List<float>(GlobalWarStateRules.WorldRadiusPresets);
        if (IndexOfRadius(radii, applied) < 0)
        {
            radii.Add(applied);
        }
        if (IndexOfRadius(radii, configured) < 0)
        {
            radii.Add(configured);
        }
        _sizeRadii = radii;
        _suppressSizeEvents = true;
        try
        {
            _worldSize.ListBox.Children.Clear();
            _worldSize.ListBox.Children.BindToData(_sizeRadii, radius =>
            {
                ListItem item = new ListItem();
                string key = SizeKeyFor(radius, applied, configured);
                if (key.EndsWith("Fmt", StringComparison.Ordinal))
                {
                    item.TextProvider = Strings.KeyStringFmt(key, FormatMeters(radius));
                }
                else
                {
                    item.TextProvider = Strings.KeyString(key);
                }
                item.ToolTips.TextProvider = Strings.KeyString("GlobalWar/WorldSizeTip");
                return item;
            });
            int index = IndexOfRadius(_sizeRadii, configured);
            if (index < 0)
            {
                index = IndexOfRadius(_sizeRadii, applied);
            }
            if (index < 0)
            {
                index = 0;
            }
            _worldSize.ListBox.Children[index].IsSelected = true;
        }
        finally
        {
            _suppressSizeEvents = false;
        }
        UpdateWorldHint();
    }

    private float SelectedRadius()
    {
        int index = _worldSize.ListBox.Children.IndexOf(_worldSize.SelectedWidget);
        if (index >= 0 && index < _sizeRadii.Count)
        {
            return _sizeRadii[index];
        }
        return Limits.WorldRadius;
    }

    private void OnWorldSizeChanged()
    {
        if (_suppressSizeEvents)
        {
            return;
        }
        float selected = SelectedRadius();
        float applied = Limits.WorldRadius;
        try
        {
            GlobalWarConfig cfg = GlobalWarConfigIO.Load(ModEntry.ConfigPath);
            if (selected == applied)
            {
                if (cfg.Limits.WorldRadiusMeters != applied)
                {
                    cfg.Limits.WorldRadiusMeters = applied;
                    GlobalWarConfigIO.Save(ModEntry.ConfigPath, cfg, ModEntry.Log);
                    ModEntry.Log("WORLD size restored to applied " + FormatMeters(applied) + " in " + ModEntry.ConfigPath);
                }
            }
            else
            {
                if (cfg.Limits.WorldRadiusMeters != selected)
                {
                    cfg.Limits.WorldRadiusMeters = selected;
                    GlobalWarConfigIO.Save(ModEntry.ConfigPath, cfg, ModEntry.Log);
                }
                ModEntry.Log("WORLD size pending restart: selected=" + FormatMeters(selected) + " applied=" + FormatMeters(applied));
            }
        }
        catch (Exception ex)
        {
            string message = "WORLD size save error: " + ex.GetType().Name + ": " + ex.Message;
            ModEntry.Log(message);
            _pendingConfigError = message;
            RebuildWorldSizeOptions();
            InvokeCanStartNewGameRefreshed();
            return;
        }
        UpdateWorldHint();
        InvokeCanStartNewGameRefreshed();
    }

    private void OnSettingsApplied()
    {
        try
        {
            RebuildWorldSizeOptions();
            InvokeCanStartNewGameRefreshed();
        }
        catch (Exception ex)
        {
            ModEntry.Log("CONFIG form refresh error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string FormatMeters(float meters)
    {
        return meters.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private void UpdateWorldHint()
    {
        float applied = Limits.WorldRadius;
        float selected = SelectedRadius();
        if (selected == applied)
        {
            _worldHint.Text = Strings.FormatText("GlobalWar/WorldSizeAppliedHint", FormatMeters(applied));
        }
        else
        {
            _worldHint.Text = Strings.FormatText("GlobalWar/WorldSizeRestartHint", FormatMeters(selected), FormatMeters(applied));
        }
    }

    public override GameRoot CreateGame()
    {
        float radius = SelectedRadius();
        if (radius != Limits.WorldRadius)
        {
            throw new InvalidOperationException("World size " + FormatMeters(radius) + " is not applied yet; restart the game first");
        }
        int playModeIndex = _playMode.ListBox.Children.IndexOf(_playMode.SelectedWidget);
        if (playModeIndex < 0)
        {
            playModeIndex = (int)GlobalWarPlayMode.Main;
        }
        int difficultyIndex = _difficulty.ListBox.Children.IndexOf(_difficulty.SelectedWidget);
        if (difficultyIndex < 0)
        {
            difficultyIndex = (int)GlobalWarDifficulty.NormalPlus;
        }
        ulong seed = _seed.Value;
        var init = new GlobalWarInit(null, seed, difficultyIndex, radius, playModeIndex);
        ModEntry.Log("NEWGAME request seed=" + seed
            + " difficulty=" + init.Difficulty
            + " worldRadius=" + FormatMeters(radius)
            + " playMode=" + init.PlayMode);
        return init.CreateGame(SPManager.Create);
    }
}
