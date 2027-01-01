using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Cosmoteer;
using Cosmoteer.GalaxyMap;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Game.Multiplayer.MPInputs;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Gui;
using Cosmoteer.Gui.SettingsConfig;
using Cosmoteer.Localization;
using Cosmoteer.Modes;
using Cosmoteer.Modes.Career;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Company;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.Gui;
using Halfling.Gui.Components.Text;
using Halfling.Graphics.Text;
using Halfling.Network;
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

    /// <summary>Current mode manager of this process: lets the sim-mode hostility check see war state (capitulation).</summary>
    internal static GlobalWarGameModeManager? Active { get; private set; }

    public new GlobalWarInit Init => (GlobalWarInit)(base.Init ?? throw new InvalidDataException("Global War save has no init block"));

    private readonly StrategyRuntime _strategy = new StrategyRuntime();
    private readonly RadarRuntime _radar = new RadarRuntime();
    private readonly List<GlobalWar.Core.World.WorldVector2> _visibilityAnchors = new List<GlobalWar.Core.World.WorldVector2>();
    private int _cachedMoney;
    private int _cachedReputation;

    public GlobalWarGameModeManager(GameRoot game, GlobalWarInit init)
        : base(game, init)
    {
        State = GlobalWarStateRules.CreateNew(init.RandSeed, init.Difficulty, init.WorldRadiusMeters, init.PlayMode);
        Limits.SetWorldRadius(State.WorldRadiusMeters, "new game");
        _cachedMoney = State.Profile.Money;
        _cachedReputation = State.Profile.Reputation;
        _strategy.Bind(State);
        _radar.BindStrategy(_strategy);
        Active = this;
        ModEntry.SetCurrentGame(game);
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
            // T11/T15: fail closed. Silently recreating the state from Init would drop the whole
            // world/profile/strategy and overwrite the player's save on the next save.
            ModEntry.Log("STATE missing in save (init={" + InitSummary() + "}): aborting load instead of recreating the world");
            throw new InvalidDataException("Global War save has no StateJson (state block missing); refusing to silently reset the save");
        }
        else
        {
            try
            {
                State = GlobalWarStateCodec.Deserialize(StateJson, out int originalSchemaVersion);
                if (originalSchemaVersion < GlobalWarStateCodec.CurrentSchemaVersion)
                {
                    ModEntry.Log("STATE migrated v" + originalSchemaVersion + "->v" + GlobalWarStateCodec.CurrentSchemaVersion
                        + " world=" + (originalSchemaVersion < 2 ? "generated" : "kept")
                        + " strategy=" + (originalSchemaVersion < 3 ? "init" : "backfill")
                        + " economy=" + (originalSchemaVersion < 6 ? "init" : "kept")
                        + " spawn=" + (State.WorldSpawned ? "true" : "false"));
                }
            }
            catch (Exception ex)
            {
                ModEntry.Log("STATE load error: " + ex.GetType().Name + ": " + ex.Message);
                throw;
            }
        }
        // 018 (F16): validate/format Init BEFORE mutating global statics, WorldRadius or Active:
        // a broken save dragged onto a running game must not poison the current session.
        string initSummary = InitSummary();
        Limits.SetWorldRadius(State.WorldRadiusMeters, "load save");
        _cachedMoney = State.Profile.Money;
        _cachedReputation = State.Profile.Reputation;
        _strategy.Bind(State);
        _radar.BindStrategy(_strategy);
        Active = this;
        ModEntry.SetCurrentGame(Game);
        ModEntry.Log("MODE loaded: schemaVersion=" + State.SchemaVersion
            + " seed=" + State.Seed
            + " difficulty=" + State.Difficulty
            + " worldRadius=" + State.WorldRadiusMeters.ToString(CultureInfo.InvariantCulture)
            + " playMode=" + State.PlayMode
            + " init={" + initSummary + "} profile=" + ProfileSummary());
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
        // Save runs on a background thread (GameSaveHandler Task.Run): only use main-thread caches
        // and wait for the background serialization started by PrepareStrategySaveCache.
        StateJson = _strategy.EnsureSaveJson();
        base.WriteTo(writer);
    }

    public void PrepareStrategySaveCache()
    {
        // Called on the main thread from the TrySaveAsAsync prefix right before Task.Run.
        // Fail closed: never write the previous snapshot over the player's save when the current
        // state fails validation/serialization; the save must abort instead.
        try
        {
            _hashCacheValid = false;
            _strategy.PrepareSaveAsync(Game, State);
        }
        catch (Exception ex)
        {
            ModEntry.Log("STRAT cache fail (save aborted): " + ex.GetType().Name + ": " + ex.Message);
            // T31: never let a later direct SaveTo reuse the previous snapshot after a failed save.
            _strategy.InvalidateSaveCache();
            throw;
        }
    }

    public override void FinishInitNewGame()
    {
        _lastVisibilityUpdateSeconds = -1000.0;
        WorldPatches.ApplyRuntimeRules(globalWarActive: true);
        base.FinishInitNewGame();
        if (!State.WorldSpawned)
        {
            WorldSpawner.Spawn(Game, State);
            State.WorldSpawned = true;
        }
        _radar.OnGameStarting(Game, State, loaded: false);
        if (State.PlayMode == GlobalWarPlayMode.Observer)
        {
            ForceObserverEconomy();
            if (Game.Sim != null)
            {
                Game.Sim.Camera.WorldLocation = HomeSpawnVector();
            }
            ModEntry.Log("OBSERVER mode: no player ship");
            WorldPerfProbe.Begin("startup", State.WorldRadiusMeters);
            return;
        }
        Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true).Money = State.Profile.Money;
        SpawnStarterShip();
        if (State.PlayMode == GlobalWarPlayMode.DevShow)
        {
            ForceObserverEconomy();
            ModEntry.Log("DEV SHOW: observer world with fleets/stations/war (stages 4-6, 7.1-7.4)");
        }
        WorldPerfProbe.Begin("startup", State.WorldRadiusMeters);
    }

    private Vector2 HomeSpawnVector()
    {
        if (State.World == null)
        {
            throw new InvalidDataException("State.World is null");
        }
        return new Vector2(State.World.HomeSpawn.X, State.World.HomeSpawn.Y);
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
        Vector2 spawnPoint = HomeSpawnVector();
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

    /// <summary>
    /// The base GameModeManager does not allow ship-edit/repair MP inputs in single player, so
    /// BaseSPManager.EnqueueInput silently dropped every MPUpdateShipInput (owner bug 27.12.2026:
    /// "cannot modify or repair own ship"). Career allows these inputs explicitly; mirror that here.
    /// </summary>
    public override bool AllowMPInput(MPInput mpInput, int sourcePlayerIndex, MessengerID sourcePlayerID)
    {
        if (mpInput == null)
        {
            throw new ArgumentNullException(nameof(mpInput));
        }
        if (base.AllowMPInput(mpInput, sourcePlayerIndex, sourcePlayerID))
        {
            return true;
        }
        if (mpInput is MPUpdateShipInput || mpInput is MPUpdatePaintInput)
        {
            return true;
        }
        // Stage 13 scope: spawning a ship through MPNewShipInput is allowed only in single player
        // (editor/repair); in multiplayer any client could otherwise spawn any faction anywhere.
        if (mpInput is MPNewShipInput)
        {
            return Game?.NetManager == null || !Game.NetManager.IsMultiplayer;
        }
        return false;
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
        _hashCacheValid = false;
        _lastVisibilityUpdateSeconds = -1000.0;
        TunnelManager.Reset();
        WorldPatches.ApplyRuntimeRules(globalWarActive: true);
        RepairLegacySimMode();
        base.OnGameStarting(loaded);
        if (Game.Sim != null)
        {
            WorldPatches.PathfinderSelfCheck(Game.Sim, State.WorldRadiusMeters);
            if (loaded)
            {
                if (!State.WorldSpawned)
                {
                    ModEntry.Log("WORLD legacy spawn skipped (world model only) radius=" + State.WorldRadiusMeters.ToString("0", CultureInfo.InvariantCulture)
                        + " doodads=" + Game.Sim.Doodads.Count + " ships=" + Game.Sim.Ships.Count);
                }
                else
                {
                    ModEntry.Log("WORLD loaded radius=" + State.WorldRadiusMeters.ToString("0", CultureInfo.InvariantCulture)
                        + " doodads=" + Game.Sim.Doodads.Count
                        + " ships=" + Game.Sim.Ships.Count
                        + " sectors=" + (State.World != null ? State.World.Sectors.Count : 0));
                }
            }
        }
        SyncProfileFromGame();
        // A loaded Observer save must not leak player money into the observer profile (new games
        // already zero it in FinishInitNewGame; loading goes through SyncProfileFromGame).
        ForceObserverEconomy();
        // 8.4: the company wallet is zero in non-Main modes too (adopted from PlayerState.Money in Main).
        ForceObserverCompany();
        if (loaded && State.WorldSpawned)
        {
            WorldPerfProbe.Begin("startup", State.WorldRadiusMeters);
        }
        _asteroidLod.OnGameStarting();
        _strategy.OnGameStarting(Game, State, loaded);
        _radar.OnGameStarting(Game, State, loaded);
        if (Game.Sim != null)
        {
            foreach (Ship ship in Game.Sim.Ships)
            {
                if (ship.IsLocalPlayerShip)
                {
                    ModEntry.LogOnce("MODE player ship=" + ship.UniqueID + " playerIndex=" + ship.Metadata.PlayerIndex + " isLocal=" + ship.IsLocalPlayerShip);
                    break;
                }
            }
        }
        ModEntry.Log("MODE START loaded=" + loaded
            + " mode=" + State.PlayMode
            + " seed=" + State.Seed
            + " schemaVersion=" + State.SchemaVersion
            + " profile=" + ProfileSummary());
    }

    public override void CreateModeSpecificGui()
    {
        base.CreateModeSpecificGui();
        WarMapGui.Install(Game);
        RadarGui.Install(Game, _radar);
        GlobalWarCommsGui.Install(Game, this);
    }

    /// <summary>036 (comms): materialized station ship for a strategy station record (null when not live).</summary>
    public bool TryGetStationShip(int stationId, out Ship? ship)
    {
        return _strategy.TryGetMaterializedStationShip(stationId, out ship);
    }

    /// <summary>8.4: minimal company command adapter for the future UI 9/12 (Main + single-player only).</summary>
    public CompanyCommandResult TryExecuteCompanyCommand(GameRoot game, GlobalWarSaveState state, CompanyCommand cmd)
    {
        return _strategy.TryExecuteCompanyCommand(game, state, cmd);
    }

    public override void Update()
    {
        base.Update();
        try
        {
            SyncProfileFromGame();
            WorldPerfProbe.Tick(Game);
            UpdateWorldVisibility();
            _asteroidLod.Tick(Game, State);
            // 8.6b: push GateUpkeep/cooldown/limit config into the persisted strategy tuning.
            TunnelManager.ApplyToStrategy(State?.Strategy);
            _strategy.Update(Game, State);
            // 8.4: the strategy runtime settles the player company delta into PlayerState.Money (036: NPC
            // economy counters no longer move the wallet), so the cached save-header money is refreshed
            // after it (not only before it).
            _cachedMoney = Math.Max(0, State.Profile.Money);
            _radar.Update(Game, State);
        }
        catch (Exception ex)
        {
            // 018 (F64): one unexpected exception must not break the mode update loop forever.
            ModEntry.LogOnce("MODE update error: " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            // 8.4: never keep a stale save-header money when the strategy update threw mid-frame.
            if (State?.Profile != null) _cachedMoney = Math.Max(0, State.Profile.Money);
        }
    }

    private readonly AsteroidFieldLod _asteroidLod = new AsteroidFieldLod();

    private double _lastVisibilityUpdateSeconds = -1000.0;

    private void UpdateWorldVisibility()
    {
        if (Game == null || Game.Sim == null || State.World == null)
        {
            return;
        }
        WorldModel world = State.World;
        double now = Game.Sim.LogicalTime.Seconds;
        if (now - _lastVisibilityUpdateSeconds < 1.0)
        {
            return;
        }
        _lastVisibilityUpdateSeconds = now;
        // Same anchor rule as asteroid LOD and strategy materialization (Observer = camera,
        // otherwise all local player ships, camera fallback).
        WorldAnchors.Collect(Game, State.PlayMode, _visibilityAnchors);
        HexSectors.UpdatePlayerVisibility(
            world,
            _visibilityAnchors,
            0.12f * world.RadiusMeters,
            _radar.FriendlyCoverage(),
            State.Strategy);
    }

    /// <summary>T12: non-Main modes (Observer, DevShow) own no economy: keep money zero on new game, load and update.</summary>
    private void ForceObserverEconomy()
    {
        if (State.PlayMode == GlobalWarPlayMode.Main)
        {
            return;
        }
        try
        {
            if (Game != null)
            {
                Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true).Money = 0;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("MODE observer money error: " + ex.GetType().Name + ": " + ex.Message);
        }
        State.Profile.Money = 0;
        _cachedMoney = 0;
        if (State.Strategy?.Company != null) State.Strategy.Company.Money = 0;
    }

    /// <summary>8.4: non-Main modes keep the company wallet at 0 (called on start and after ticks).</summary>
    private void ForceObserverCompany()
    {
        if (State.PlayMode == GlobalWarPlayMode.Main)
        {
            return;
        }
        if (State.Strategy?.Company != null)
        {
            State.Strategy.Company.Money = 0;
        }
    }

    private void SyncProfileFromGame()
    {
        if (Game == null || Game.Sim == null)
        {
            return;
        }
        try
        {
            // Money is owned by the game (PlayerState.Money); reputation is a mod profile field with
            // no vanilla source yet, so it is only cached for the background save header.
            PlayerState playerState = Game.GetPlayerState(Game.LocalPlayerIndex, deterministic: true);
            if (State.PlayMode != GlobalWarPlayMode.Main)
            {
                // T12: Observer/DevShow own no ship and must keep money zero for the whole session, not
                // only at new game/load: anything that changes PlayerState.Money must not leak into the save.
                if (playerState.Money != 0)
                {
                    playerState.Money = 0;
                }
                State.Profile.Money = 0;
                _cachedMoney = 0;
                if (State.Strategy?.Company != null) State.Strategy.Company.Money = 0;
                _cachedReputation = State.Profile.Reputation;
                return;
            }
            // 8.4: Main player money is clamped >= 0 and mirrored into the profile cache.
            if (playerState.Money < 0) playerState.Money = 0;
            State.Profile.Money = playerState.Money;
            _cachedMoney = Math.Max(0, State.Profile.Money);
            _cachedReputation = State.Profile.Reputation;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("MODE profile sync error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public override void FillSaveHeaderInfo(GameSaveHandler.SaveHeaderInfo saveHeaderInfo)
    {
        // Called on the background save thread too: use the main-thread profile cache.
        saveHeaderInfo.Credits = _cachedMoney;
        saveHeaderInfo.Fame = _cachedReputation;
    }

    private bool _hashCacheValid;
    private string _hashCacheKey = "";
    private int _hashCacheValue;

    public override void GetIntegrityHash(IntegrityHash iHash)
    {
        base.GetIntegrityHash(iHash);
        // H4-M4: avoid recomputing the 2 MB StrategyHash JSON on every call when nothing changed.
        string key = (State.WorldSpawned ? "1" : "0") + "|" + State.Seed.ToString(CultureInfo.InvariantCulture)
            + "|" + (int)State.Difficulty + "|" + (int)State.PlayMode + "|" + State.WorldRadiusMeters.ToString("R", CultureInfo.InvariantCulture)
            + "|" + (State.World == null ? 0 : GlobalWar.Core.World.WorldGenerator.StaticHash(State.World))
            + "|" + (State.Strategy == null ? -1 : State.Strategy.Tick) + "|" + (State.Strategy == null ? -1 : State.Strategy.LastEventId)
            + "|" + _strategy.LiveRevision;
        if (!_hashCacheValid || !string.Equals(key, _hashCacheKey, StringComparison.Ordinal))
        {
            _hashCacheValue = GlobalWarStateCodec.IntegrityHash(State);
            _hashCacheKey = key;
            _hashCacheValid = true;
        }
        iHash.AddHash(_hashCacheValue);
    }

    public override SettingsTab? GetCurrentGameSettingsTab()
    {
        return new GlobalWarSettingsTab();
    }

    public override void Dispose()
    {
        TunnelManager.Reset();
        // H6-5: never keep a stale strategy pointer from a previous session/mode.
        if (ReferenceEquals(Active, this))
        {
            Active = null;
        }
        // T06-fix: a disposed multiplayer game must not keep the settings dialog locked in the main menu.
        ModEntry.ClearCurrentGame(Game);
        base.Dispose();
    }
}
