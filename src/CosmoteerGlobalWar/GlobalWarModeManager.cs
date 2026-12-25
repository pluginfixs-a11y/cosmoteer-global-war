using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Cosmoteer;
using Cosmoteer.GalaxyMap;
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

    public GlobalWarSaveState State { get; private set; }

    public new GlobalWarInit Init => (GlobalWarInit)(base.Init ?? throw new InvalidDataException("Global War save has no init block"));

    public GlobalWarGameModeManager(GameRoot game, GlobalWarInit init)
        : base(game, init)
    {
        State = GlobalWarStateRules.CreateNew(init.RandSeed, init.Difficulty, init.WorldRadiusMeters, init.PlayMode);
        Limits.SetWorldRadius(State.WorldRadiusMeters, "new game");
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
        Limits.SetWorldRadius(State.WorldRadiusMeters, "load save");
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

    public override SimModeManager CreateSimMode(SimRoot sim, MapNode mapNode)
    {
        return new GlobalWarSimModeManager(sim);
    }

    private void RepairLegacySimMode()
    {
        if (Game == null || Game.Sim == null)
        {
            return;
        }
        try
        {
            SimModeManager current = Game.Sim.Mode;
            if (current is GlobalWarSimModeManager)
            {
                return;
            }
            FieldInfo? modeField = typeof(SimRoot).GetField("<Mode>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            if (modeField == null)
            {
                throw new MissingFieldException(typeof(SimRoot).FullName, "<Mode>k__BackingField");
            }
            var replacement = new GlobalWarSimModeManager(Game.Sim);
            modeField.SetValue(Game.Sim, replacement);
            ModEntry.Log("SIM legacy mode repaired: old=" + current.GetType().Name + " new=" + replacement.GetType().Name);
        }
        catch (Exception ex)
        {
            ModEntry.Log("SIM legacy repair error: " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    public override void OnGameStarting(bool loaded)
    {
        RepairLegacySimMode();
        base.OnGameStarting(loaded);
        SyncProfileFromGame();
        ModEntry.Log("MODE START loaded=" + loaded
            + " mode=" + State.PlayMode
            + " seed=" + State.Seed
            + " schemaVersion=" + State.SchemaVersion
            + " profile=" + ProfileSummary());
    }

    public override void CreateModeSpecificGui()
    {
        base.CreateModeSpecificGui();
    }

    public override void Update()
    {
        base.Update();
        SyncProfileFromGame();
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
        return new GlobalWarSettingsTab();
    }
}
