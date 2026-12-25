using System;
using System.Globalization;
using System.IO;
using Cosmoteer;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Gui;
using Cosmoteer.Gui.SettingsConfig;
using Cosmoteer.Localization;
using Cosmoteer.Modes;
using Cosmoteer.Modes.Career;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using Halfling;
using Halfling.Geometry;
using Halfling.Gui;
using Halfling.Gui.Components.Text;
using Halfling.Graphics.Text;
using Halfling.Serialization;
using Halfling.Serialization.Generic;

namespace GlobalWar;

[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GlobalWarMode")]
internal sealed class GlobalWarGameModeManager : GameModeManager
{
    [Serialize(Optional = true)]
    public string? StateJson;

    private Label? _profileLabel;

    public GlobalWarSaveState State { get; private set; }

    public new GlobalWarInit Init => (GlobalWarInit)(base.Init ?? throw new InvalidDataException("Global War save has no init block"));

    public GlobalWarGameModeManager(GameRoot game, GlobalWarInit init)
        : base(game, init)
    {
        State = GlobalWarStateRules.CreateNew(init.RandSeed, init.Difficulty, init.WorldRadiusMeters, init.PlayMode);
        ModEntry.Log("MODE new: seed=" + init.RandSeed
            + " difficulty=" + init.Difficulty
            + " worldRadius=" + init.WorldRadiusMeters.ToString(CultureInfo.InvariantCulture)
            + " playMode=" + init.PlayMode
            + " init={" + InitSummary() + "} profile=" + ProfileSummary());
    }

    [GenericConstructor]
    private GlobalWarGameModeManager(GenericSerialReader reader)
        : base(reader)
    {
        if (string.IsNullOrWhiteSpace(StateJson))
        {
            State = GlobalWarStateRules.CreateNew(Init.RandSeed, Init.Difficulty, Init.WorldRadiusMeters, Init.PlayMode);
            ModEntry.Log("STATE missing in save: recreated from Init " + InitSummary());
        }
        else
        {
            try
            {
                State = GlobalWarStateCodec.Deserialize(StateJson);
            }
            catch (Exception ex)
            {
                ModEntry.Log("STATE load error: " + ex.GetType().Name + ": " + ex.Message);
                throw;
            }
        }
        ModEntry.Log("MODE loaded: schemaVersion=" + State.SchemaVersion
            + " seed=" + State.Seed
            + " difficulty=" + State.Difficulty
            + " worldRadius=" + State.WorldRadiusMeters.ToString(CultureInfo.InvariantCulture)
            + " playMode=" + State.PlayMode
            + " init={" + InitSummary() + "} profile=" + ProfileSummary());
    }

    private string InitSummary()
    {
        return "difficulty=" + Init.Difficulty
            + ",worldRadius=" + Init.WorldRadiusMeters.ToString(CultureInfo.InvariantCulture)
            + ",playMode=" + Init.PlayMode;
    }

    private string ProfileSummary()
    {
        GlobalWarProfile p = State.Profile;
        return "owner=" + p.Owner + " money=" + p.Money + " reputation=" + p.Reputation + " shipSlots=" + p.ShipSlots + " fleetSlots=" + p.FleetSlots;
    }

    public override void WriteTo(GenericSerialWriter writer)
    {
        SyncProfileFromGame();
        StateJson = GlobalWarStateCodec.Serialize(State);
        base.WriteTo(writer);
    }

    public override void FinishInitNewGame()
    {
        base.FinishInitNewGame();
        if (State.PlayMode == GlobalWarPlayMode.Observer)
        {
            Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true).Money = 0;
            State.Profile.Money = 0;
            ModEntry.Log("OBSERVER mode: no player ship");
            return;
        }
        Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true).Money = State.Profile.Money;
        SpawnStarterShip();
        if (State.PlayMode == GlobalWarPlayMode.DevShow)
        {
            ModEntry.Log("DEV SHOW (skeleton): world/fleets in stages 4-7/12c");
        }
    }

    private void SpawnStarterShip()
    {
        StarterShipRules[] starters = GameApp.Rules.CareerMode.StarterShips;
        if (starters == null || starters.Length <= 2)
        {
            throw new InvalidOperationException("Career starter ships are missing (expected Model-S at index 2)");
        }
        ShipFile shipFile = starters[2].Ship;
        string shipName = shipFile.ShipName;
        byte[] bytes = Ship.LoadBytes(shipFile.FilePath);
        Vector2 spawnPoint = Vector2.Zero;
        using (Sim.Stasis.ForceSpawnsNear(spawnPoint))
        {
            Ship ship = Ship.Load(bytes, shipName, 0, blueprintsOnly: false, centerOnZero: false, spawnWithCrew: true, initializeToMax: false, builtByPlayer: true, Sim.Rand.UInt64());
            ship.WorldCenter = ShipSpawner.GetSpawnLocation(Sim, spawnPoint, ship.WorldBoundingRadius, Sim.Rand);
            Sim.Ships.Add(ship);
            ship.InitializeToMax();
            ship.Metadata.AddControlGroupForCommandablePlayers(0, Init.MPPlayers, this);
            if (ship.IsLocalPlayerShip)
            {
                Sim.Camera.WorldLocation = ship.WorldCenter;
            }
            PlayerState playerState = Game.GetPlayerState(ship.Metadata.PlayerIndex, deterministic: true);
            playerState.Money = State.Profile.Money;
            ModEntry.Log("NEWGAME spawned ship=" + ship.UniqueID
                + " name=\"" + shipName + "\""
                + " pos=(" + ship.WorldCenter.X.ToString("0.#", CultureInfo.InvariantCulture) + "," + ship.WorldCenter.Y.ToString("0.#", CultureInfo.InvariantCulture) + ")"
                + " profile=" + ProfileSummary());
        }
    }

    public override void OnGameStarting(bool loaded)
    {
        base.OnGameStarting(loaded);
        SyncProfileFromGame();
        UpdateProfileHud(force: true);
        ModEntry.Log("MODE START loaded=" + loaded
            + " mode=" + State.PlayMode
            + " seed=" + State.Seed
            + " schemaVersion=" + State.SchemaVersion
            + " profile=" + ProfileSummary());
    }

    public override void CreateModeSpecificGui()
    {
        base.CreateModeSpecificGui();
        try
        {
            Label label = new Label
            {
                AnchorRect = AnchorPresets.TopLeft,
                X = 10f,
                Y = 10f,
                Size = new Vector2(960f, 48f),
                SelfInputActive = false
            };
            label.TextRenderer.Font = WidgetRules.Instance.ShadowGlowFont;
            label.TextRenderer.FontSize = 18;
            label.TextRenderer.HAlignment = HAlignment.Left;
            label.TextRenderer.OversizeMode = OversizeMode.Wrap;
            label.TextRenderer.XmlFormatting = false;
            Game.Gui.RootWidget.AddChild(label);
            label.Text = ProfileHudText();
            _profileLabel = label;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("MODE hud create error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public override void Update()
    {
        base.Update();
        SyncProfileFromGame();
        UpdateProfileHud();
    }

    private void SyncProfileFromGame()
    {
        if (Game == null || Game.Sim == null)
        {
            return;
        }
        try
        {
            PlayerState playerState = Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true);
            State.Profile.Money = playerState.Money;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("MODE profile sync error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void UpdateProfileHud(bool force = false)
    {
        if (_profileLabel == null)
        {
            return;
        }
        string text = ProfileHudText();
        if (force || !string.Equals(_profileLabel.Text, text, StringComparison.Ordinal))
        {
            _profileLabel.Text = text;
        }
    }

    private string ProfileHudText()
    {
        try
        {
            string modeKey = State.PlayMode switch
            {
                GlobalWarPlayMode.Observer => "GlobalWar/ModeNameObserver",
                GlobalWarPlayMode.DevShow => "GlobalWar/ModeNameDevShow",
                _ => "GlobalWar/ModeNameMain"
            };
            string modeName = Strings.GetText(modeKey);
            return Strings.FormatText("GlobalWar/ProfileHudFmt", State.Profile.Money, State.Profile.Reputation, State.Profile.ShipSlots, State.Profile.FleetSlots, modeName);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("MODE hud error: " + ex.GetType().Name + ": " + ex.Message);
            return "HUD error: " + ex.GetType().Name;
        }
    }

    public override void FillSaveHeaderInfo(GameSaveHandler.SaveHeaderInfo saveHeaderInfo)
    {
        SyncProfileFromGame();
        saveHeaderInfo.Credits = State.Profile.Money;
        saveHeaderInfo.Fame = State.Profile.Reputation;
    }

    public override void GetIntegrityHash(IntegrityHash iHash)
    {
        base.GetIntegrityHash(iHash);
        iHash.AddHash(GlobalWarStateCodec.IntegrityHash(State));
    }

    public override SettingsTab? GetCurrentGameSettingsTab()
    {
        return new GlobalWarSettingsTab(this);
    }
}
