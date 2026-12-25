using System;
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
    private readonly float[] _sizeRadii = GlobalWarStateRules.WorldRadiusPresets;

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
        _worldSize.ListBox.Children.BindToData(_sizeRadii, radius =>
        {
            ListItem item = new ListItem();
            item.TextProvider = Strings.KeyString(SizeKeyFor(radius));
            item.ToolTips.TextProvider = Strings.KeyString("GlobalWar/WorldSizeTip");
            return item;
        });
        int defaultSizeIndex = IndexOfRadius(GlobalWarStateRules.DefaultWorldRadiusMeters);
        _worldSize.ListBox.Children[defaultSizeIndex].IsSelected = true;
        SPModeConfigGui.WrapInLabeledBox(_worldSize, this, Strings.KeyString("GlobalWar/WorldSizeLabel"), 45f);

        Label hint = new Label();
        hint.TextProvider = Strings.KeyString("GlobalWar/WorldSizeFixedHint");
        hint.AutoSize.AutoHeightMode = AutoSizeMode.Enable;
        hint.TextRenderer.OversizeMode = OversizeMode.Wrap;
        hint.TextRenderer.XmlFormatting = false;
        hint.TextRenderer.Padding = new Borders(0f, 0f, 0f, 6f);
        AddChild(hint);

        Button settingsButton = new Button();
        settingsButton.Height = 32f;
        settingsButton.TextProvider = Strings.KeyString("GlobalWar/SettingsButton");
        settingsButton.Clicked += (_, _) =>
        {
            try
            {
                App.Director.PushState(new GlobalWarSettingsDialog());
            }
            catch (Exception ex)
            {
                ModEntry.Log("CONFIG dialog open error: " + ex.GetType().Name + ": " + ex.Message);
            }
        };
        AddChild(settingsButton);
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

    private static string SizeKeyFor(float radius)
    {
        if (radius == GlobalWarStateRules.WorldRadiusPresets[0]) return "GlobalWar/SizeCompact";
        if (radius == GlobalWarStateRules.WorldRadiusPresets[1]) return "GlobalWar/SizeStandard";
        if (radius == GlobalWarStateRules.WorldRadiusPresets[2]) return "GlobalWar/SizeLarge";
        throw new InvalidOperationException("Unknown world radius preset: " + FormatMeters(radius));
    }

    private int IndexOfRadius(float radius)
    {
        for (int i = 0; i < _sizeRadii.Length; i++)
        {
            if (_sizeRadii[i] == radius)
            {
                return i;
            }
        }
        throw new InvalidOperationException("World radius default is not in presets: " + FormatMeters(radius));
    }

    private static int SelectedIndex(DropList list)
    {
        var selected = list.SelectedWidget;
        int index = selected == null ? -1 : list.ListBox.Children.IndexOf(selected);
        if (index < 0)
        {
            throw new InvalidOperationException("No selected item in DropList");
        }
        return index;
    }

    private static string FormatMeters(float meters)
    {
        return meters.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public override GameRoot CreateGame()
    {
        int sizeIndex = SelectedIndex(_worldSize);
        if (sizeIndex >= _sizeRadii.Length)
        {
            throw new InvalidOperationException("World size index out of range: " + sizeIndex);
        }
        float radius = _sizeRadii[sizeIndex];
        int playModeIndex = SelectedIndex(_playMode);
        int difficultyIndex = SelectedIndex(_difficulty);
        ulong seed = _seed.Value;
        var init = new GlobalWarInit(null, seed, difficultyIndex, radius, playModeIndex);
        ModEntry.Log("NEWGAME request seed=" + seed
            + " difficulty=" + init.Difficulty
            + " worldRadius=" + FormatMeters(radius)
            + " playMode=" + init.PlayMode);
        return init.CreateGame(SPManager.Create);
    }
}
