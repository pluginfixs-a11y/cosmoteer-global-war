using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Simulation;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.War;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// 7.7 G2 scenario hook (temporary: lives until 7.8 acceptance, removed after). Activated ONLY by
/// gw-scene.json in the mod directory; with no such file it does nothing and logs nothing.
/// Scenes: normal, heavy, stasis100, battle15, battle25, battle50, observer.
/// </summary>
internal sealed class G2Scenario : IDisposable
{
    private readonly string _scene;
    private readonly int _repeats;
    private readonly double _seconds;
    private readonly ulong _seed;
    private readonly Stopwatch _clock = new Stopwatch();
    private readonly StrategyRuntime _runtime;
    private readonly RadarRuntime _radar;
    private int _repeat;
    private int _phase;
    private double _phaseStartMs;
    private bool _done;
    private IDisposable? _root;
    private int _baseline;
    private int _observerRetries;
    private WorldVector2 _anchor;

    private G2Scenario(string scene, int repeats, double seconds, ulong seed, StrategyRuntime runtime, RadarRuntime radar)
    {
        _scene = scene;
        _repeats = Math.Max(1, repeats);
        _seconds = seconds > 0.0 ? seconds : 30.0;
        _seed = seed;
        _runtime = runtime;
        _radar = radar;
        _clock.Start();
    }

    public static G2Scenario? TryLoad(StrategyRuntime runtime, RadarRuntime radar)
    {
        try
        {
            string path = Path.Combine(ModEntry.ModDir, "gw-scene.json");
            if (!File.Exists(path))
            {
                return null;
            }
            string text = File.ReadAllText(path);
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement root = doc.RootElement;
            string scene = root.TryGetProperty("scene", out JsonElement sceneEl) ? (sceneEl.GetString() ?? "") : "";
            if (scene.Length == 0)
            {
                ModEntry.Log("SCENE error reason=missing-scene");
                return null;
            }
            int repeats = root.TryGetProperty("repeats", out JsonElement repEl) && repEl.TryGetInt32(out int r) ? r : 1;
            double seconds = root.TryGetProperty("seconds", out JsonElement secEl) && secEl.TryGetDouble(out double s) ? s : 30.0;
            ulong seed = root.TryGetProperty("seed", out JsonElement seedEl) && seedEl.TryGetUInt64(out ulong sd) ? sd : 123456789UL;
            return new G2Scenario(scene, repeats, seconds, seed, runtime, radar);
        }
        catch (Exception ex)
        {
            ModEntry.Log("SCENE error reason=parse " + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    public void Dispose()
    {
        try { _root?.Dispose(); } catch { }
        _root = null;
    }

    public void Tick(GameRoot game, GlobalWarSaveState state, StrategyState strategy)
    {
        if (_done || game == null || game.Sim == null || state.World == null)
        {
            return;
        }
        _lastStateForLog = state;
        double elapsedMs = _clock.Elapsed.TotalMilliseconds - _phaseStartMs;
        try
        {
            if (_repeat >= _repeats)
            {
                LogState("ALLDONE");
                _done = true;
                return;
            }
            switch (_scene)
            {
                case "normal":
                    TickNormal(game, state, strategy, elapsedMs);
                    break;
                case "heavy":
                    TickHeavy(game, state, strategy, elapsedMs);
                    break;
                case "stasis100":
                    TickStasis100(game, state, strategy, elapsedMs);
                    break;
                case "battle15":
                    TickBattle(game, state, strategy, elapsedMs, 15);
                    break;
                case "battle25":
                    TickBattle(game, state, strategy, elapsedMs, 25);
                    break;
                case "battle50":
                    TickBattle(game, state, strategy, elapsedMs, 50);
                    break;
                case "observer":
                    TickObserver(game, state, strategy, elapsedMs);
                    break;
                default:
                    ModEntry.Log("SCENE error reason=unknown-scene " + _scene);
                    _done = true;
                    break;
            }
        }
        catch (Exception ex)
        {
            // 7.7-prep (05-B5): fail closed on a deterministic phase exception instead of stalling
            // the scene with a per-frame caught throw.
            ModEntry.Log("SCENE error reason=tick phase=" + _phase.ToString(CultureInfo.InvariantCulture)
                + " " + ex.GetType().Name + ": " + ex.Message);
            _done = true;
        }
    }

    private void SetPhase(int phase)
    {
        _phase = phase;
        _phaseStartMs = _clock.Elapsed.TotalMilliseconds;
    }

    private bool ShipTagged(Ship ship, bool includeStations = true)
    {
        if (ship.Tags == null || ship.Tags.Count == 0)
        {
            return false;
        }
        foreach (ID<SimObjectSpawner> tag in ship.Tags)
        {
            string text = tag.ToString();
            if (StrategyAdapter.TryParseTag(text, out _)
                || (includeStations && StrategyAdapter.TryParseStationTag(text, out _)))
            {
                return true;
            }
        }
        return false;
    }

    private int CountLiveShips(GameRoot game, out int stasis, out float maxDistFromAnchor)
    {
        int live = 0;
        stasis = 0;
        maxDistFromAnchor = 0f;
        foreach (Ship ship in game.Sim.Ships)
        {
            // 7.7-prep (01-B77-03): only fleet/convoy ships count as live combat ships;
            // a materialized station must not satisfy live>=30 / live>=100 readiness gates.
            if (ship == null || ship.IsDisposed || !ShipTagged(ship, includeStations: false))
            {
                continue;
            }
            bool inStasis = false;
            try { inStasis = game.Sim.Stasis.IsObjectIDInStasis(ship.UniqueID); } catch { }
            if (inStasis)
            {
                stasis++;
                continue;
            }
            live++;
            try
            {
                Vector2 c = ship.WorldCenter;
                float dx = c.X - _anchor.X;
                float dy = c.Y - _anchor.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > maxDistFromAnchor) maxDistFromAnchor = dist;
            }
            catch { }
        }
        return live;
    }

    private void TickNormal(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double elapsedMs)
    {
        if (_phase == 0)
        {
            ModEntry.Log("SCENE start scene=normal repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture));
            _baseline = WorldPerfProbe.CompletedCount("normal");
            SetPhase(1);
            return;
        }
        if (_phase == 1)
        {
            if (elapsedMs >= 5000.0)
            {
                WorldPerfProbe.BeginLong("normal", state.World!.RadiusMeters, _seconds, 120);
                SetPhase(2);
            }
            return;
        }
        if (_phase == 2 && WorldPerfProbe.CompletedCount("normal") > _baseline)
        {
            _radar.FlushPerf("scene");
            FinishRepeat(game, state, "normal");
        }
    }

    private void TickHeavy(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double elapsedMs)
    {
        if (_phase == 0)
        {
            SetupScene(game, state, "heavy");
            ModEntry.Log("SCENE start scene=heavy repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture));
            SetPhase(1);
            return;
        }
        if (_phase == 1)
        {
            int live = CountLiveShips(game, out int stasis, out _);
            if (live >= 1)
            {
                ModEntry.Log("SCENE ready scene=heavy live=" + live.ToString(CultureInfo.InvariantCulture)
                    + " stasis=" + stasis.ToString(CultureInfo.InvariantCulture));
                SetPhase(2);
            }
            else if (elapsedMs >= 20000.0)
            {
                ModEntry.Log("SCENE timeout scene=heavy wait-live");
                FinishRepeat(game, state, "heavy");
            }
            return;
        }
        if (_phase == 2)
        {
            if (elapsedMs >= 5000.0)
            {
                _baseline = WorldPerfProbe.CompletedCount("heavy");
                WorldPerfProbe.BeginLong("heavy", state.World!.RadiusMeters, _seconds, 120);
                SetPhase(3);
            }
            return;
        }
        if (_phase == 3 && WorldPerfProbe.CompletedCount("heavy") > _baseline)
        {
            _radar.FlushPerf("scene");
            FinishRepeat(game, state, "heavy");
        }
    }

    private void TickStasis100(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double elapsedMs)
    {
        if (_phase == 0)
        {
            SetupScene(game, state, "stasis100");
            ModEntry.Log("SCENE start scene=stasis100 repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture));
            SetPhase(1);
            return;
        }
        if (_phase == 1)
        {
            int live = CountLiveShips(game, out int stasis, out float maxDist);
            if (live >= 100)
            {
                ModEntry.Log("SCENE ready scene=stasis100 live=" + live.ToString(CultureInfo.InvariantCulture)
                    + " stasis=" + stasis.ToString(CultureInfo.InvariantCulture)
                    + " maxDistM=" + maxDist.ToString("0.0", CultureInfo.InvariantCulture)
                    + " liveRange=2500 preloadRange=3750");
                SetPhase(2);
            }
            else if (elapsedMs >= 60000.0)
            {
                ModEntry.Log("SCENE timeout scene=stasis100 wait-live live=" + live.ToString(CultureInfo.InvariantCulture));
                FinishRepeat(game, state, "stasis100");
            }
            return;
        }
        if (_phase == 2)
        {
            if (elapsedMs >= 5000.0)
            {
                _baseline = WorldPerfProbe.CompletedCount("stasis100");
                WorldPerfProbe.BeginLong("stasis100", state.World!.RadiusMeters, _seconds, 120);
                SetPhase(3);
            }
            return;
        }
        if (_phase == 3 && WorldPerfProbe.CompletedCount("stasis100") > _baseline)
        {
            _radar.FlushPerf("scene");
            FinishRepeat(game, state, "stasis100");
        }
    }

    private void TickBattle(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double elapsedMs, int shipsPerSide)
    {
        if (_phase == 0)
        {
            SetupBattleScene(game, state, shipsPerSide);
            ModEntry.Log("SCENE start scene=" + _scene + " repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture));
            _baseline = WorldPerfProbe.CompletedCount("battle");
            SetPhase(1);
            return;
        }
        if (_phase == 1)
        {
            if (WorldPerfProbe.CompletedCount("battle") > _baseline)
            {
                _radar.FlushPerf("scene");
                FinishRepeat(game, state, _scene);
            }
            else if (elapsedMs >= 1300000.0)
            {
                ModEntry.Log("SCENE timeout scene=" + _scene + " probe=battle");
                WorldPerfProbe.Cancel("battle");
                _radar.FlushPerf("scene");
                FinishRepeat(game, state, _scene);
            }
        }
    }

    private void TickObserver(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double elapsedMs)
    {
        if (_phase == 0)
        {
            SetupBattleScene(game, state, 15);
            ModEntry.Log("SCENE start scene=observer repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture));
            _baseline = WorldPerfProbe.CompletedCount("battle");
            SetPhase(1);
            return;
        }
        if (_phase == 1)
        {
            // Wait until both sides are fully materialized and the battle probe is active (real battle
            // at the camera), then let them actually fight (first loss) before leaving the 35 km zone.
            int live = CountLiveShips(game, out _, out _);
            if (WorldPerfProbe.IsActive("battle") && live >= 30)
            {
                ModEntry.Log("SCENE observer combat start live=" + live.ToString(CultureInfo.InvariantCulture));
                SetPhase(2);
            }
            else if (WorldPerfProbe.CompletedCount("battle") > _baseline || elapsedMs >= 90000.0)
            {
                ObserverRetry(game, state, "no-battle");
            }
            return;
        }
        if (_phase == 2)
        {
            if (WorldPerfProbe.CompletedCount("battle") > _baseline)
            {
                ObserverRetry(game, state, "battle-ended-early");
                return;
            }
            int live = CountLiveShips(game, out _, out _);
            // Real combat evidence: at least one ship of the pair was lost while the camera watched.
            if (live < 30 || elapsedMs >= 120000.0)
            {
                ModEntry.Log("SCENE observer combat hit live=" + live.ToString(CultureInfo.InvariantCulture)
                    + " waitedMs=" + elapsedMs.ToString("0", CultureInfo.InvariantCulture));
                SetPhase(3);
            }
            return;
        }
        if (_phase == 3)
        {
            if (WorldPerfProbe.CompletedCount("battle") > _baseline)
            {
                ObserverRetry(game, state, "battle-ended-early");
                return;
            }
            if (elapsedMs >= 3000.0)
            {
                if (!HasAnyPending(strategy))
                {
                    ObserverRetry(game, state, "no-pending");
                    return;
                }
                try
                {
                    game.Sim.Camera.WorldLocation = new Vector2(_anchor.X + 45000f, _anchor.Y);
                }
                catch (Exception ex)
                {
                    ModEntry.Log("SCENE observer camera error: " + ex.GetType().Name + ": " + ex.Message);
                }
                ModEntry.Log("SCENE observer camera-out pending=" + strategy.PendingPairs.Count.ToString(CultureInfo.InvariantCulture));
                SetPhase(4);
            }
            return;
        }
        if (_phase == 4)
        {
            if (WorldPerfProbe.CompletedCount("battle") > _baseline)
            {
                _radar.FlushPerf("scene");
                SetPhase(5);
            }
            else if (elapsedMs >= 240000.0)
            {
                ModEntry.Log("SCENE timeout scene=observer probe=battle pending=" + strategy.PendingPairs.Count.ToString(CultureInfo.InvariantCulture));
                WorldPerfProbe.Cancel("battle");
                _radar.FlushPerf("scene");
                SetPhase(5);
            }
            return;
        }
        if (_phase == 5)
        {
            // 7.6 transition completion: after the break and dematerialization the abstract layer
            // resolves the pair (BattleResolved) once the 120-tick cooldown expires.
            bool resolved = false;
            for (int i = 0; i < strategy.Events.Count; i++)
            {
                if (strategy.Events[i].Kind == StrategyEventKind.BattleResolved)
                {
                    resolved = true;
                    break;
                }
            }
            if (resolved || elapsedMs >= 190000.0)
            {
                ModEntry.Log("SCENE observer autobattle=" + (resolved ? "1" : "0"));
                FinishRepeat(game, state, "observer");
            }
        }
    }

    private static bool HasAnyPending(StrategyState strategy)
    {
        return strategy.PendingPairs != null && strategy.PendingPairs.Count > 0;
    }

    private void ObserverRetry(GameRoot game, GlobalWarSaveState state, string reason)
    {
        if (_observerRetries >= 5)
        {
            // 7.7-prep (02-B6): do not drop an active battle probe silently on giveup.
            if (WorldPerfProbe.IsActive("battle"))
            {
                WorldPerfProbe.Cancel("battle");
            }
            ModEntry.Log("SCENE observer giveup reason=" + reason);
            FinishRepeat(game, state, "observer");
            return;
        }
        _observerRetries++;
        if (WorldPerfProbe.IsActive("battle"))
        {
            WorldPerfProbe.Cancel("battle");
        }
        ModEntry.Log("SCENE observer retry reason=" + reason + " n=" + _observerRetries.ToString(CultureInfo.InvariantCulture));
        SetPhase(0);
    }

    private void FinishRepeat(GameRoot game, GlobalWarSaveState state, string scene)
    {
        bool probesClosed = !WorldPerfProbe.IsActive("battle")
            && !WorldPerfProbe.IsActive("normal")
            && !WorldPerfProbe.IsActive("heavy")
            && !WorldPerfProbe.IsActive("stasis100");
        LogState("done");
        ModEntry.Log("SCENE done scene=" + scene + " repeat=" + (_repeat + 1).ToString(CultureInfo.InvariantCulture)
            + " probesClosed=" + (probesClosed ? "1" : "0"));
        _repeat++;
        _observerRetries = 0;
        try { _root?.Dispose(); } catch { }
        _root = null;
        SetPhase(0);
    }

    private void LogState(string what)
    {
        int stateJsonChars = -1;
        long stateBytes = 0;
        long protectedBytes = 0;
        try
        {
            if (_lastStateForLog != null)
            {
                stateJsonChars = GlobalWarStateCodec.Serialize(_lastStateForLog).Length;
                StrategyState? s = _lastStateForLog.Strategy;
                if (s != null)
                {
                    var pendingKeys = new HashSet<long>();
                    for (int i = 0; i < s.PendingPairs.Count; i++)
                    {
                        if (StrategySim.TryParsePairKey(s.PendingPairs[i], out StrategyRecordKind ka, out int ia, out StrategyRecordKind kb, out int ib))
                        {
                            pendingKeys.Add(MaterializationPlanner.Key(ka, ia));
                            pendingKeys.Add(MaterializationPlanner.Key(kb, ib));
                        }
                    }
                    for (int f = 0; f < s.Fleets.Count; f++)
                    {
                        FleetRecord fleet = s.Fleets[f];
                        AccumulateBytes(fleet.Ships, fleet.Id, StrategyRecordKind.Fleet, fleet.FactionId, s, pendingKeys, ref stateBytes, ref protectedBytes);
                    }
                    for (int c = 0; c < s.Convoys.Count; c++)
                    {
                        ConvoyRecord convoy = s.Convoys[c];
                        AccumulateBytes(convoy.Ships, convoy.Id, StrategyRecordKind.Convoy, convoy.FactionId, s, pendingKeys, ref stateBytes, ref protectedBytes);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("SCENE state log error: " + ex.GetType().Name + ": " + ex.Message);
        }
        ModEntry.Log("SCENE " + what + " scene=" + _scene + " repeat=" + Math.Min(_repeat + 1, _repeats).ToString(CultureInfo.InvariantCulture)
            + " stateJsonChars=" + stateJsonChars.ToString(CultureInfo.InvariantCulture)
            + " stateBytes=" + stateBytes.ToString(CultureInfo.InvariantCulture)
            + " protectedBytes=" + protectedBytes.ToString(CultureInfo.InvariantCulture));
    }

    private static void AccumulateBytes(List<ShipRecord> ships, int id, StrategyRecordKind kind, int factionId, StrategyState s, HashSet<long> pendingKeys, ref long total, ref long protectedTotal)
    {
        long unit = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            string? bytes = ships[i].StateBytes;
            if (!string.IsNullOrEmpty(bytes)) unit += bytes!.Length;
        }
        total += unit;
        if (unit == 0)
        {
            return;
        }
        bool priority = StrategyRules.IsCritical(factionId);
        bool protectedRecord = StrategyRuntimeRules.IsProtectedFromPrune(StrategySim.IsPinned(ships), pendingKeys.Contains(MaterializationPlanner.Key(kind, id)), priority);
        if (protectedRecord)
        {
            protectedTotal += unit;
        }
    }

    private GlobalWarSaveState? _lastStateForLog;
    private HashSet<ObjectID>? _baselineShipIds;

    /// <summary>7.7 G2: every repeat starts from the same baseline — original untagged ships of the
    /// loaded save; scenario-spawned ships, wrecks and debris from previous repeats are removed.</summary>
    private void RemoveNonBaselineShips(GameRoot game)
    {
        if (game.Sim == null || _baselineShipIds == null)
        {
            return;
        }
        var current = new List<Ship>(game.Sim.Ships);
        for (int i = 0; i < current.Count; i++)
        {
            Ship ship = current[i];
            if (ship == null || _baselineShipIds.Contains(ship.UniqueID))
            {
                continue;
            }
            try
            {
                if (ship.ExistsInSim(game.Sim))
                {
                    game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("SCENE remove ship error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private void SetupBattleScene(GameRoot game, GlobalWarSaveState state, int shipsPerSide)
    {
        SetupScene(game, state, "battle" + shipsPerSide.ToString(CultureInfo.InvariantCulture));
        StrategyState s = state.Strategy!;
        string bpA = BlueprintCatalog.Pick("imperium", ShipClass.Medium, _seed);
        string bpB = BlueprintCatalog.Pick("cabal", ShipClass.Medium, _seed + 1UL);
        // Positions: A west, B east of HomeSpawn (4 km apart < 8 km contact range).
        FleetRecord a = BuildFleet(s, 90001, 0, new WorldVector2(_anchor.X - 2000f, _anchor.Y), shipsPerSide, bpA, ShipClass.Medium, 92001);
        FleetRecord b = BuildFleet(s, 90002, 1, new WorldVector2(_anchor.X + 2000f, _anchor.Y), shipsPerSide, bpB, ShipClass.Medium, 92002);
        s.Fleets.Add(a);
        s.Fleets.Add(b);
        ModEntry.Log("SCENE ships scene=" + _scene + " perSide=" + shipsPerSide.ToString(CultureInfo.InvariantCulture)
            + " a=" + bpA + " b=" + bpB);
        LogValidate(state);
    }

    private void SetupScene(GameRoot game, GlobalWarSaveState state, string scene)
    {
        _lastStateForLog = state;
        if (_baselineShipIds == null)
        {
            _baselineShipIds = new HashSet<ObjectID>();
            foreach (Ship ship in game.Sim.Ships)
            {
                if (ship != null && !ship.IsDisposed && !ShipTagged(ship))
                {
                    _baselineShipIds.Add(ship.UniqueID);
                }
            }
        }
        WorldPerfProbe.ResetAll();
        _runtime.ResetForScenario(game, state);
        RemoveNonBaselineShips(game);
        StrategyState s = state.Strategy!;
        s.Fleets.Clear();
        s.Convoys.Clear();
        s.Stations.Clear();
        s.PendingPairs.Clear();
        s.PendingGrace?.Clear();
        s.PendingBreaks?.Clear();
        s.Events.Clear();
        s.LastEventId = 0;
        s.Tick = 1;
        s.NextFleetId = 90100;
        s.NextConvoyId = 91100;
        s.NextStationId = 92010;
        s.NextShipId = 960000;
        WorldModel world = state.World!;
        // 7.7-prep (01-B77-02): neutralize donor-save war/sector/faction/tuning state so a scene is
        // reproducible from scene+seed. Version and Seed stay bound to the save (ValidateStrategy).
        s.Sectors.Clear();
        foreach (HexSectorState ws in world.Sectors)
        {
            s.Sectors.Add(new SectorState { Q = ws.Q, R = ws.R, OwnerFactionId = FactionModel.Neutral });
        }
        s.Sectors.Sort((a, b) => a.Q != b.Q ? a.Q.CompareTo(b.Q) : a.R.CompareTo(b.R));
        s.Factions = FactionState.CreateInitial();
        s.War = new WarState();
        s.Tuning = new StrategyTuning();
        ModEntry.Log("SCENE neutral state preserved=version,seed,world sectors=" + s.Sectors.Count.ToString(CultureInfo.InvariantCulture));
        _anchor = world.HomeSpawn;
        float maxR = world.RadiusMeters * StrategyInitializer.MaxPositionFraction;
        try { game.Sim.Camera.WorldLocation = new Vector2(_anchor.X, _anchor.Y); } catch { }
        WorldVector2 far = StrategyInitializer.ClampToDisk(_anchor + new WorldVector2(80_000f, 80_000f), maxR * 0.99f);
        s.Stations.Add(BuildStation(92001, 0, far));
        s.Stations.Add(BuildStation(92002, 1, far));
        try
        {
            _root?.Dispose();
            _root = game.Sim.Stasis.ForceSpawnsNear(new Vector2(_anchor.X, _anchor.Y));
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("SCENE stasis root error: " + ex.GetType().Name + ": " + ex.Message);
        }
        if (scene == "heavy")
        {
            FleetRecord fleet = BuildFleet(s, 90001, 0, _anchor, 1, "globalwar.heavy_grid", ShipClass.Large, 92001);
            s.Fleets.Add(fleet);
            LogValidate(state);
        }
        else if (scene == "stasis100")
        {
            string bp = BlueprintCatalog.Pick("imperium", ShipClass.Medium, _seed);
            FleetRecord fleet = BuildFleet(s, 90001, 0, _anchor, 100, bp, ShipClass.Medium, 92001);
            s.Fleets.Add(fleet);
            ModEntry.Log("SCENE ships scene=stasis100 count=100 blueprint=" + bp + " radiusM=2500 preloadRangeM=3750");
            LogValidate(state);
        }
    }

    private void LogValidate(GlobalWarSaveState state)
    {
        List<string> errors = GlobalWarStateRules.ValidateState(state);
        ModEntry.Log("SCENE validate scene=" + _scene + " errors=" + errors.Count.ToString(CultureInfo.InvariantCulture));
    }

    private static StationRecord BuildStation(int id, int faction, WorldVector2 pos)
    {
        return new StationRecord
        {
            Id = id,
            StrategicPointId = null,
            Kind = StrategicPointKind.Station,
            FactionId = faction,
            Position = pos,
            RadiusMeters = 500f,
            Health = 1f,
            Defense = 1f,
            Inventory = new SortedDictionary<string, float>(StringComparer.Ordinal)
        };
    }

    private static FleetRecord BuildFleet(StrategyState s, int id, int faction, WorldVector2 pos, int shipCount, string blueprint, ShipClass shipClass, int homeStationId)
    {
        var fleet = new FleetRecord
        {
            Id = id,
            FactionId = faction,
            Kind = shipCount >= 12 ? FleetKind.Large : FleetKind.Medium,
            Position = pos,
            PatrolCenter = pos,
            HomeStationId = homeStationId,
            TargetPosition = null,
            State = FleetState.Patrol,
            NextBattleTick = 0,
            LastOrderTick = s.Tick
        };
        for (int i = 0; i < shipCount; i++)
        {
            fleet.Ships.Add(new ShipRecord
            {
                Id = s.NextShipId++,
                BlueprintId = blueprint,
                Role = ShipRole.Combat,
                FactionId = faction,
                Class = shipClass,
                Position = pos,
                HealthFraction = 1f,
                Crew = -1,
                Supplies = 100f,
                Ammo = 100f,
                Fuel = 100f,
                Energy = 100f
            });
        }
        return fleet;
    }
}
