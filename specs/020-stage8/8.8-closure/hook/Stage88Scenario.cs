using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Cosmoteer.Game;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Simulation;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Factions;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Tunnels;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// 8.8 TEMPORARY dev hook: drives the stage-8 in-game checkpoint scenario (.test-run only).
/// Configured by gw88.json in ModEntry.ModDir (silent when the file is absent). Mutates the
/// loaded save state explicitly and logs every mutation as GW88 dev ...; removed from src/ before
/// the final build (source archived in specs/020-stage8/8.8-closure/hook/).
/// </summary>
internal static class Stage88Scenario
{
    private static bool _configured;
    private static bool _active;
    private static bool _done;
    private static int _money = 100000;

    private static int _stage;
    private static long _stageTick;
    private static long _startTick = -1;
    private static long _lastEventId;

    private static StationRecord? _econStation;
    private static StationRecord? _killStation;
    private static StationRecord? _tradeFrom;
    private static StationRecord? _tradeTo;
    private static StationRecord? _marketStation;
    private static int _convoyId;
    private static int _robBefore;
    private static int _arrivedBefore;
    private static bool _convoyNudgedLoad;
    private static bool _convoyNudgedUnload;
    private static bool _convoyRobLogged;
    private static bool _convoyNudgeTo;
    private static bool _convoyNudgeFrom;
    private static ConvoyState _lastConvoyState = (ConvoyState)(-1);

    private static Ship? _probe;
    private static TunnelPair? _tunnelPair;
    private static double _tunnelStartSim = -1;
    private static double _tunnelLastLog = -1;
    private static double _tunnelMaxSpeed;
    private static bool _tunnelSawDrag;
    private static double _tunnelMaxScale;
    private static double _tunnelMaxSuper;
    private static int _tunnelId = -1;
    private static int _tunnelDir;
    private static WorldVector2 _tunA;
    private static WorldVector2 _tunB;

    public static void Tick(GlobalWarGameModeManager mgr, GameRoot? game, GlobalWarSaveState? state)
    {
        try
        {
            if (_done) return;
            if (game?.Sim == null || state?.Strategy == null || state.World == null) return;
            if (!_configured)
            {
                _configured = true;
                string path = Path.Combine(ModEntry.ModDir, "gw88.json");
                if (!File.Exists(path)) return;
                try
                {
                    string json = File.ReadAllText(path);
                    using JsonDocument doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("money", out JsonElement m) && m.TryGetInt32(out int money) && money > 0) _money = money;
                }
                catch (Exception ex)
                {
                    ModEntry.Log("GW88 config error: " + ex.GetType().Name + ": " + ex.Message);
                }
                _active = true;
                ModEntry.Log("GW88 dev loaded mode=scenario money=" + _money.ToString(CultureInfo.InvariantCulture));
            }
            if (!_active) return;
            StrategyState s = state.Strategy;
            long tick = s.Tick;
            if (_startTick < 0)
            {
                if (tick <= 0) return;
                if (s.Tick < 6) { _startTick = 0; return; }
                _startTick = tick;
                _stageTick = tick;
                _lastEventId = s.LastEventId;
                ModEntry.Log("GW88 start tick=" + tick.ToString(CultureInfo.InvariantCulture)
                    + " playMode=" + state.PlayMode
                    + " stations=" + s.Stations.Count.ToString(CultureInfo.InvariantCulture)
                    + " convoys=" + s.Convoys.Count.ToString(CultureInfo.InvariantCulture)
                    + " wrecks=" + (s.Wrecks != null ? s.Wrecks.Count.ToString(CultureInfo.InvariantCulture) : "null"));
                return;
            }
            LogEvents(s);
            switch (_stage)
            {
                case 0: StageMainAndEcon(game, state, s, tick); break;
                case 1: StageEconCheck(game, state, s, tick); break;
                case 2: StageRebuildCheck(game, state, s, tick); break;
                case 3: StageConvoyAndMarket(mgr, game, state, s, tick); break;
                case 4: StageConvoyWait(game, state, s, tick); break;
                case 5: StageTunnel(game, state, s, tick); break;
                default: break;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("GW88 error stage=" + _stage + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void LogEvents(StrategyState s)
    {
        if (s.Events == null) return;
        for (int i = 0; i < s.Events.Count; i++)
        {
            StrategyEvent ev = s.Events[i];
            if (ev == null || ev.Id <= _lastEventId) continue;
            _lastEventId = ev.Id;
            if (ev.Kind == StrategyEventKind.StationDestroyed || ev.Kind == StrategyEventKind.StationBuilt
                || ev.Kind == StrategyEventKind.ConvoyRobbed || ev.Kind == StrategyEventKind.ConvoyArrived
                || ev.Kind == StrategyEventKind.TunnelActivated || ev.Kind == StrategyEventKind.TunnelDeactivated)
            {
                ModEntry.Log("GW88 event kind=" + ev.Kind + " tick=" + ev.Tick.ToString(CultureInfo.InvariantCulture)
                    + " a=" + ev.FactionA.ToString(CultureInfo.InvariantCulture) + " b=" + ev.FactionB.ToString(CultureInfo.InvariantCulture)
                    + " " + ev.Summary);
            }
        }
        if (s.LastEventId < _lastEventId) _lastEventId = s.LastEventId;
    }

    private static void StageMainAndEcon(GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        state.PlayMode = GlobalWarPlayMode.Main;
        int playerBefore = 0;
        try { playerBefore = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true).Money; } catch { }
        try { game.GetPlayerState(game.LocalPlayerIndex, deterministic: true).Money = _money; } catch { }
        state.Profile.Money = _money;
        s.Company ??= new CompanyState();
        s.Company.Money = CompanyMoneyRules.AdoptFromPlayer(s.Company.Money, _money);
        ModEntry.Log("GW88 dev force mode=Main money=" + _money.ToString(CultureInfo.InvariantCulture)
            + " playerBefore=" + playerBefore.ToString(CultureInfo.InvariantCulture)
            + " companyMoney=" + s.Company.Money.ToString(CultureInfo.InvariantCulture));
        var live = new List<StationRecord>();
        for (int i = 0; i < s.Stations.Count; i++)
        {
            StationRecord st = s.Stations[i];
            if (st == null || st.DestroyedAtTick > 0 || st.Health <= 0f) continue;
            live.Add(st);
        }
        live.Sort((a, b) => a.Id.CompareTo(b.Id));
        var allowed = new List<StationRecord>();
        for (int i = 0; i < live.Count; i++)
        {
            if (CompanyRules.IsAllowedStation(s, live[i])) allowed.Add(live[i]);
        }
        var aStations = new List<StationRecord>();
        for (int i = 0; i < allowed.Count; i++)
        {
            if (allowed[i].FactionId == FactionModel.CoalitionA) aStations.Add(allowed[i]);
        }
        ModEntry.Log("GW88 stations live=" + live.Count.ToString(CultureInfo.InvariantCulture)
            + " allowed=" + allowed.Count.ToString(CultureInfo.InvariantCulture)
            + " a=" + aStations.Count.ToString(CultureInfo.InvariantCulture));
        if (aStations.Count >= 2)
        {
            _econStation = aStations[0];
            for (int i = 1; i < aStations.Count; i++)
            {
                if (aStations[i].Kind == StrategicPointKind.Station) { _killStation = aStations[i]; break; }
            }
            if (_killStation == null) _killStation = aStations[1];
            _tradeFrom = aStations[0];
            _tradeTo = aStations[1];
        }
        else if (aStations.Count == 1)
        {
            _econStation = aStations[0];
            _tradeFrom = aStations[0];
        }
        if (_tradeFrom == null || _tradeTo == null)
        {
            for (int i = 0; i < allowed.Count && (_tradeFrom == null || _tradeTo == null); i++)
            {
                if (_tradeFrom == null && allowed[i] != _econStation) _tradeFrom = allowed[i];
                else if (_tradeTo == null && allowed[i] != _econStation && allowed[i] != _tradeFrom) _tradeTo = allowed[i];
            }
        }
        for (int i = 0; i < allowed.Count; i++)
        {
            StationRecord st = allowed[i];
            if (st.Kind == StrategicPointKind.Station || st.Kind == StrategicPointKind.Hub || st.Kind == StrategicPointKind.Shipyard)
            {
                _marketStation = st;
                break;
            }
        }
        if (_econStation == null)
        {
            ModEntry.Log("GW88 station missing reason=no-allowed-station");
            _stage = 5;
            return;
        }
        ModEntry.Log("GW88 station econ id=" + _econStation.Id.ToString(CultureInfo.InvariantCulture)
            + " faction=" + _econStation.FactionId.ToString(CultureInfo.InvariantCulture)
            + " kind=" + _econStation.Kind + " tradeFrom=" + (_tradeFrom != null ? _tradeFrom.Id.ToString(CultureInfo.InvariantCulture) : "none")
            + " tradeTo=" + (_tradeTo != null ? _tradeTo.Id.ToString(CultureInfo.InvariantCulture) : "none")
            + " market=" + (_marketStation != null ? _marketStation.Id.ToString(CultureInfo.InvariantCulture) : "none")
            + " kill=" + (_killStation != null ? _killStation.Id.ToString(CultureInfo.InvariantCulture) : "none"));
        // Seed the station stock explicitly so production/smelt/ammo/fuel run for a few ticks.
        Seed(_econStation, ResourceKind.Ore, 40f);
        Seed(_econStation, ResourceKind.Iron, 20f);
        Seed(_econStation, ResourceKind.Supplies, 20f);
        Seed(_econStation, ResourceKind.Ammo, 10f);
        Seed(_econStation, ResourceKind.Fuel, 10f);
        Seed(_econStation, ResourceKind.Copper, 10f);
        Seed(_econStation, ResourceKind.Carbon, 10f);
        ModEntry.Log("GW88 dev stock id=" + _econStation.Id.ToString(CultureInfo.InvariantCulture)
            + " ore=" + Stock(_econStation, ResourceKind.Ore) + " iron=" + Stock(_econStation, ResourceKind.Iron)
            + " supplies=" + Stock(_econStation, ResourceKind.Supplies) + " ammo=" + Stock(_econStation, ResourceKind.Ammo)
            + " fuel=" + Stock(_econStation, ResourceKind.Fuel));
        _stageTick = tick;
        _stage = 1;
    }

    private static void StageEconCheck(GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        if (tick - _stageTick < 6) return;
        StationRecord st = _econStation!;
        ModEntry.Log("GW88 station produced id=" + st.Id.ToString(CultureInfo.InvariantCulture)
            + " ore=" + Stock(st, ResourceKind.Ore) + " iron=" + Stock(st, ResourceKind.Iron)
            + " supplies=" + Stock(st, ResourceKind.Supplies) + " ammo=" + Stock(st, ResourceKind.Ammo)
            + " fuel=" + Stock(st, ResourceKind.Fuel)
            + " stats=" + Flow(s, ResourceKind.Ore) + "," + Flow(s, ResourceKind.Iron) + "," + Flow(s, ResourceKind.Supplies) + "," + Flow(s, ResourceKind.Ammo) + "," + Flow(s, ResourceKind.Fuel));
        // Paid repair of a damaged ship record at the station (same EconomyRules.RepairStep the runtime calls).
        float suppliesBefore = StockNumber(st, ResourceKind.Supplies);
        var ship = new ShipRecord { Id = 1, HealthFraction = 0.5f };
        float delta = 0f;
        for (int i = 0; i < 5; i++) delta += EconomyRules.RepairStep(st, ship, s.Tuning);
        ModEntry.Log("GW88 station repair id=" + st.Id.ToString(CultureInfo.InvariantCulture)
            + " health=" + ship.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture)
            + " delta=" + delta.ToString("0.000", CultureInfo.InvariantCulture)
            + " suppliesBefore=" + suppliesBefore.ToString("0.###", CultureInfo.InvariantCulture)
            + " suppliesAfter=" + StockNumber(st, ResourceKind.Supplies).ToString("0.###", CultureInfo.InvariantCulture));
        // Station destroyed -> wreck -> salvage -> rebuild via the real Core path.
        if (_killStation == null)
        {
            ModEntry.Log("GW88 station destroy missing reason=no-second-station");
            _stage = 3;
            _stageTick = tick;
            return;
        }
        if (StockNumber(_killStation, ResourceKind.Supplies) <= 0f) Seed(_killStation, ResourceKind.Supplies, 20f);
        s.Tuning.WreckSalvageDelayTicks = 4;
        s.Tuning.WreckSalvageRadiusMeters = 60000f;
        s.Tuning.StationRebuildTicks = 8;
        ModEntry.Log("GW88 dev tuning wreckDelay=4 rebuildTicks=8");
        int wrecksBefore = s.Wrecks != null ? s.Wrecks.Count : 0;
        long createdBefore = s.Economy != null ? s.Economy.WrecksCreated : 0L;
        long salvagedBefore = s.Economy != null ? s.Economy.WrecksSalvaged : 0L;
        int builtBefore = s.War?.Stats != null ? s.War.Stats.StationsBuilt : 0;
        _createdBefore = createdBefore;
        _salvagedBefore = salvagedBefore;
        _builtBefore = builtBefore;
        StrategySim.MarkStationDestroyedByShip(s, state.World!, _killStation, FactionModel.Pirates, tick);
        ModEntry.Log("GW88 station destroyed id=" + _killStation.Id.ToString(CultureInfo.InvariantCulture)
            + " destroyedAt=" + _killStation.DestroyedAtTick.ToString(CultureInfo.InvariantCulture)
            + " wreckBefore=" + wrecksBefore.ToString(CultureInfo.InvariantCulture)
            + " wrecksNow=" + (s.Wrecks != null ? s.Wrecks.Count.ToString(CultureInfo.InvariantCulture) : "null")
            + " created=" + (s.Economy != null ? s.Economy.WrecksCreated.ToString(CultureInfo.InvariantCulture) : "0"));
        _stageTick = tick;
        _stage = 2;
    }

    private static long _createdBefore;
    private static long _salvagedBefore;
    private static int _builtBefore;

    private static void StageRebuildCheck(GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        StationRecord st = _killStation!;
        bool rebuilt = st.DestroyedAtTick == 0 && st.Health > 0f;
        if (!rebuilt && tick - _stageTick < 60) return;
        ModEntry.Log("GW88 station rebuilt id=" + st.Id.ToString(CultureInfo.InvariantCulture)
            + " rebuilt=" + (rebuilt ? "true" : "false")
            + " health=" + st.Health.ToString("0.00", CultureInfo.InvariantCulture)
            + " defense=" + st.Defense.ToString("0.00", CultureInfo.InvariantCulture)
            + " wrecksCreated=" + (s.Economy != null ? s.Economy.WrecksCreated.ToString(CultureInfo.InvariantCulture) : "0")
            + " salvaged=" + (s.Economy != null ? s.Economy.WrecksSalvaged.ToString(CultureInfo.InvariantCulture) : "0")
            + " built=" + (s.War?.Stats != null ? s.War.Stats.StationsBuilt.ToString(CultureInfo.InvariantCulture) : "0")
            + " activeWrecks=" + (s.Wrecks != null ? s.Wrecks.Count.ToString(CultureInfo.InvariantCulture) : "null"));
        _stageTick = tick;
        _stage = 3;
    }

    private static void StageConvoyAndMarket(GlobalWarGameModeManager mgr, GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        if (_tradeFrom == null || _tradeTo == null || _tradeFrom.Id == _tradeTo.Id)
        {
            ModEntry.Log("GW88 convoy missing reason=no-two-stations");
            _stage = 5;
            _stageTick = tick;
            return;
        }
        CompanyState c = s.Company!;
        string cargoRes = "";
        float cargoQty = 0f;
        for (int i = 0; i < ResourceCatalog.Ids.Count; i++)
        {
            string id = ResourceCatalog.Ids[i];
            float have = StockNumber(_tradeFrom, id);
            if (have >= 10f) { cargoRes = id; cargoQty = 10f; break; }
        }
        if (cargoRes.Length == 0)
        {
            cargoRes = ResourceKind.Supplies;
            cargoQty = 10f;
            Seed(_tradeFrom, cargoRes, 20f);
            ModEntry.Log("GW88 dev stock id=" + _tradeFrom.Id.ToString(CultureInfo.InvariantCulture) + " " + cargoRes + "=20");
        }
        var cmd = new CompanyCommand
        {
            Op = "assemble",
            From = _tradeFrom.Id,
            To = _tradeTo.Id,
            Transports = 2,
            Escorts = 2,
            Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) { [cargoRes] = cargoQty }
        };
        _robBefore = c.ConvoysRobbed;
        _arrivedBefore = c.ConvoysArrived;
        CompanyCommandResult res = mgr.TryExecuteCompanyCommand(game, state, cmd);
        _convoyId = res.ConvoyId;
        ModEntry.Log("GW88 convoy assemble ok=" + (res.Ok ? "true" : "false") + " err=" + res.Error
            + " convoy=" + res.ConvoyId.ToString(CultureInfo.InvariantCulture) + " resource=" + cargoRes
            + " qty=" + cargoQty.ToString("0.###", CultureInfo.InvariantCulture)
            + " from=" + _tradeFrom.Id.ToString(CultureInfo.InvariantCulture) + " to=" + _tradeTo.Id.ToString(CultureInfo.InvariantCulture)
            + " money=" + c.Money.ToString(CultureInfo.InvariantCulture));
        // Q125/Q118 market on a friendly station: dev phase (Middle) and reputation 25.
        if (_marketStation != null)
        {
            s.Tuning.MarketMidPhaseTick = 1;
            s.Tuning.MarketLatePhaseTick = 100000000;
            s.Factions ??= FactionState.CreateInitial();
            s.Factions.Reputation ??= new SortedDictionary<int, float>();
            s.Factions.Reputation[_marketStation.FactionId] = 25f;
            ModEntry.Log("GW88 dev market station=" + _marketStation.Id.ToString(CultureInfo.InvariantCulture)
                + " faction=" + _marketStation.FactionId.ToString(CultureInfo.InvariantCulture)
                + " midTick=1 reputation=25");
            CompanyCommandResult mk = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand { Op = "market", Station = _marketStation.Id });
            ModEntry.Log("GW88 market describe ok=" + (mk.Ok ? "true" : "false") + " err=" + mk.Error);
            CompanyCommandResult buy = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand { Op = "buy-engine", Station = _marketStation.Id, Amount = 1f });
            ModEntry.Log("GW88 market buy-engine ok=" + (buy.Ok ? "true" : "false") + " err=" + buy.Error
                + " owned=" + c.SuperEnginesOwned.ToString(CultureInfo.InvariantCulture));
            if (buy.Ok)
            {
                CompanyCommandResult sup = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand
                {
                    Op = "assemble",
                    From = _tradeFrom.Id,
                    To = _tradeTo.Id,
                    Transports = 2,
                    Escorts = 2,
                    Cargo = new SortedDictionary<string, float>(StringComparer.Ordinal) { [cargoRes] = cargoQty },
                    SuperEngine = true
                });
                ModEntry.Log("GW88 market assemble-super ok=" + (sup.Ok ? "true" : "false") + " err=" + sup.Error
                    + " convoy=" + sup.ConvoyId.ToString(CultureInfo.InvariantCulture)
                    + " superSent=" + c.SuperEngineConvoysSent.ToString(CultureInfo.InvariantCulture)
                    + " owned=" + c.SuperEnginesOwned.ToString(CultureInfo.InvariantCulture));
                CompanyCommandResult buy2 = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand { Op = "buy-engine", Station = _marketStation.Id, Amount = 1f });
                CompanyCommandResult sell = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand { Op = "sell-engine", Station = _marketStation.Id, Amount = 1f });
                ModEntry.Log("GW88 market sell-engine buy2=" + (buy2.Ok ? "true" : "false") + " sell=" + (sell.Ok ? "true" : "false")
                    + " err=" + sell.Error + " sold=" + c.SuperEnginesSold.ToString(CultureInfo.InvariantCulture)
                    + " owned=" + c.SuperEnginesOwned.ToString(CultureInfo.InvariantCulture)
                    + " money=" + c.Money.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            ModEntry.Log("GW88 market missing reason=no-market-station");
        }
        if (!res.Ok || _convoyId <= 0)
        {
            ModEntry.Log("GW88 convoy missing reason=assemble-failed");
            _stage = 5;
            _stageTick = tick;
            return;
        }
        s.Tuning.PirateRaidChanceInPirateRegion = 1f;
        s.Tuning.PirateRaidChanceElsewhere = 1f;
        s.Tuning.ConvoyRaidShipLossChance = 0f;
        s.Tuning.PirateRaidCargoLossFraction = 0.5f;
        ModEntry.Log("GW88 dev raid chance=1 shipLoss=0 cargoLoss=0.5");
        _lastConvoyState = (ConvoyState)(-1);
        _stageTick = tick;
        _stage = 4;
    }

    private static void StageConvoyWait(GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        ConvoyRecord? convoy = CompanyRules.FindConvoy(s, _convoyId);
        if (convoy == null)
        {
            ModEntry.Log("GW88 convoy gone id=" + _convoyId.ToString(CultureInfo.InvariantCulture) + " tick=" + tick.ToString(CultureInfo.InvariantCulture));
            _stage = 5;
            _stageTick = tick;
            return;
        }
        CompanyState c = s.Company!;
        if (convoy.State != _lastConvoyState)
        {
            _lastConvoyState = convoy.State;
            ModEntry.Log("GW88 convoy state=" + convoy.State + " tick=" + tick.ToString(CultureInfo.InvariantCulture)
                + " id=" + convoy.Id.ToString(CultureInfo.InvariantCulture)
                + " money=" + c.Money.ToString(CultureInfo.InvariantCulture)
                + " robbed=" + c.ConvoysRobbed.ToString(CultureInfo.InvariantCulture)
                + " arrived=" + c.ConvoysArrived.ToString(CultureInfo.InvariantCulture)
                + " income=" + c.Income.ToString("0.###", CultureInfo.InvariantCulture));
        }
        if (convoy.State == ConvoyState.Loading)
        {
            if (c.ConvoysArrived > _arrivedBefore)
            {
                ModEntry.Log("GW88 convoy done id=" + convoy.Id.ToString(CultureInfo.InvariantCulture)
                    + " arrived=" + c.ConvoysArrived.ToString(CultureInfo.InvariantCulture)
                    + " robbed=" + c.ConvoysRobbed.ToString(CultureInfo.InvariantCulture)
                    + " income=" + c.Income.ToString("0.###", CultureInfo.InvariantCulture)
                    + " expenses=" + c.Expenses.ToString("0.###", CultureInfo.InvariantCulture)
                    + " cargoLostValue=" + c.CargoLostValue.ToString("0.###", CultureInfo.InvariantCulture));
                _stage = 5;
                _stageTick = tick;
                return;
            }
            if (convoy.StateTicks >= 1 && !_convoyNudgedLoad)
            {
                _convoyNudgedLoad = true;
                ModEntry.Log("GW88 dev convoy " + convoy.Id.ToString(CultureInfo.InvariantCulture) + " stateTicks=" + convoy.StateTicks.ToString(CultureInfo.InvariantCulture) + " -> 29");
                convoy.StateTicks = 29;
            }
            return;
        }
        if (convoy.State == ConvoyState.EnRoute)
        {
            if (!_convoyRobLogged)
            {
                if (c.ConvoysRobbed > _robBefore)
                {
                    _convoyRobLogged = true;
                    ModEntry.Log("GW88 convoy robbed id=" + convoy.Id.ToString(CultureInfo.InvariantCulture)
                        + " robbed=" + c.ConvoysRobbed.ToString(CultureInfo.InvariantCulture)
                        + " cargoLostUnits=" + c.CargoLostUnits.ToString("0.###", CultureInfo.InvariantCulture)
                        + " cargoLostValue=" + c.CargoLostValue.ToString("0.###", CultureInfo.InvariantCulture)
                        + " cargo=" + (convoy.Cargo != null && convoy.Cargo.Count > 0 ? string.Join(";", convoy.Cargo.Keys) : "empty"));
                    s.Tuning.PirateRaidChanceInPirateRegion = 0f;
                    s.Tuning.PirateRaidChanceElsewhere = 0f;
                }
                else if (tick - _stageTick > 10)
                {
                    ModEntry.Log("GW88 convoy rob missing reason=no-raid tick=" + tick.ToString(CultureInfo.InvariantCulture));
                    _convoyRobLogged = true;
                }
                else
                {
                    return;
                }
            }
            if (!_convoyNudgeTo && _tradeTo != null)
            {
                _convoyNudgeTo = true;
                WorldVector2 tp = _tradeTo.Position;
                WorldVector2 old = convoy.Position;
                convoy.Position = new WorldVector2(tp.X, tp.Y);
                ModEntry.Log("GW88 dev convoy " + convoy.Id.ToString(CultureInfo.InvariantCulture) + " nudge to=" + _tradeTo.Id.ToString(CultureInfo.InvariantCulture)
                    + " from=(" + old.X.ToString("0", CultureInfo.InvariantCulture) + "," + old.Y.ToString("0", CultureInfo.InvariantCulture) + ")");
            }
            return;
        }
        if (convoy.State == ConvoyState.Unloading)
        {
            if (convoy.StateTicks >= 1 && !_convoyNudgedUnload)
            {
                _convoyNudgedUnload = true;
                ModEntry.Log("GW88 dev convoy " + convoy.Id.ToString(CultureInfo.InvariantCulture) + " stateTicks=" + convoy.StateTicks.ToString(CultureInfo.InvariantCulture) + " -> 29");
                convoy.StateTicks = 29;
            }
            return;
        }
        if (convoy.State == ConvoyState.Returning)
        {
            if (!_convoyNudgeFrom && _tradeFrom != null)
            {
                _convoyNudgeFrom = true;
                WorldVector2 fp = _tradeFrom.Position;
                convoy.Position = new WorldVector2(fp.X, fp.Y);
                ModEntry.Log("GW88 dev convoy " + convoy.Id.ToString(CultureInfo.InvariantCulture) + " nudge from=" + _tradeFrom.Id.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static void StageTunnel(GameRoot game, GlobalWarSaveState state, StrategyState s, long tick)
    {
        if (_probe == null && _tunnelPair == null && _tunnelStartSim < 0)
        {
            ModEntry.Log("GW88 tunnel config enabled=" + (TunnelManager.Enabled ? "true" : "false")
                + " scale=" + TunnelManager.SpeedMultiplier.ToString("0.##", CultureInfo.InvariantCulture)
                + " radius=" + TunnelManager.CorridorRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture));
            TunnelPair? active = null;
            if (state.World!.TunnelCandidates != null)
            {
                for (int i = 0; i < state.World.TunnelCandidates.Count; i++)
                {
                    TunnelPair? t = state.World.TunnelCandidates[i];
                    if (t == null) continue;
                    bool act = TunnelRules.IsTunnelActive(s, state.World, t);
                    ModEntry.Log("GW88 tunnel pair id=" + t.Id.ToString(CultureInfo.InvariantCulture)
                        + " active=" + (act ? "1" : "0")
                        + " a=" + t.AId.ToString(CultureInfo.InvariantCulture) + " b=" + t.BId.ToString(CultureInfo.InvariantCulture)
                        + " A=(" + t.A.X.ToString("0", CultureInfo.InvariantCulture) + "," + t.A.Y.ToString("0", CultureInfo.InvariantCulture) + ")"
                        + " B=(" + t.B.X.ToString("0", CultureInfo.InvariantCulture) + "," + t.B.Y.ToString("0", CultureInfo.InvariantCulture) + ")");
                    if (act && active == null) active = t;
                }
            }
            if (active == null)
            {
                ModEntry.Log("GW88 tunnel missing reason=no-active-pair");
                Finish(s, tick);
                return;
            }
            _tunnelPair = active;
            _tunA = active.A;
            _tunB = active.B;
            double dx = (double)_tunB.X - _tunA.X;
            double dy = (double)_tunB.Y - _tunA.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (!(len > 1.0))
            {
                ModEntry.Log("GW88 tunnel missing reason=zero-length");
                Finish(s, tick);
                return;
            }
            double ux = dx / len;
            double uy = dy / len;
            float px = (float)(_tunA.X + dx * 0.5);
            float py = (float)(_tunA.Y + dy * 0.5);
            var rec = new ShipRecord
            {
                Id = 990088,
                BlueprintId = "globalwar.boost_probe",
                Role = ShipRole.Combat,
                FactionId = FactionModel.CoalitionA,
                Class = ShipClass.Large
            };
            Ship? ship = StrategyAdapter.CreateShip(game, rec, new Vector2(px, py), out string err, out bool restored, 0f);
            if (ship == null)
            {
                ModEntry.Log("GW88 tunnel missing reason=spawn-failed err=" + err);
                Finish(s, tick);
                return;
            }
            _probe = ship;
            try
            {
                var body = ship.Physics?.Body;
                if (body != null)
                {
                    body.LinearVelocity = new System.Numerics.Vector2((float)(ux * 100.0), (float)(uy * 100.0));
                }
                var target = new Vector2((float)(_tunB.X + ux * 5000.0), (float)(_tunB.Y + uy * 5000.0));
                CommandID cmdId = ship.Commands.AllocGlobalCommandID();
                var move = new MoveCommand(ship, cmdId, target, null, CollisionAvoidanceFlags.None, isTentative: false);
                if (move.IsValid()) ship.Commands.EnqueueCommand(move, append: false, confirmed: true);
            }
            catch (Exception ex)
            {
                ModEntry.Log("GW88 tunnel order error: " + ex.GetType().Name + ": " + ex.Message);
            }
            _tunnelStartSim = game.Sim.LogicalTime.Seconds;
            _tunnelLastLog = -1;
            _tunnelMaxSpeed = 0;
            _tunnelSawDrag = false;
            _tunnelMaxScale = 1;
            _tunnelMaxSuper = 1;
            ModEntry.Log("GW88 tunnel probe spawned ship=" + ship.UniqueID + " tunnel=" + active.Id.ToString(CultureInfo.InvariantCulture)
                + " len=" + len.ToString("0", CultureInfo.InvariantCulture) + " restored=" + (restored ? "1" : "0"));
            return;
        }
        Ship? probe = _probe;
        if (probe == null || probe.IsDisposed || !probe.ExistsInSim(game.Sim))
        {
            ModEntry.Log("GW88 tunnel probe lost");
            Finish(s, tick);
            return;
        }
        double now = game.Sim.LogicalTime.Seconds;
        double elapsed = now - _tunnelStartSim;
        var pb = probe.Physics?.Body;
        double speed = 0;
        double along = 0;
        if (pb != null)
        {
            var wc = pb.WorldCenter;
            var vel = pb.LinearVelocity;
            speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Y * vel.Y);
            double dx = (double)_tunB.X - _tunA.X;
            double dy = (double)_tunB.Y - _tunA.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            along = len > 1e-3 ? (((double)wc.X - _tunA.X) * dx + ((double)wc.Y - _tunA.Y) * dy) / len : 0;
            if (speed > _tunnelMaxSpeed) _tunnelMaxSpeed = speed;
        }
        bool drag = TunnelManager.TryGetTunnelDrag(probe, out double scale, out double super);
        if (drag)
        {
            _tunnelSawDrag = true;
            if (scale > _tunnelMaxScale) _tunnelMaxScale = scale;
            if (super > _tunnelMaxSuper) _tunnelMaxSuper = super;
        }
        if (TunnelManager.TryGetTunnelState(probe, out int tid, out int dir))
        {
            _tunnelId = tid;
            _tunnelDir = dir;
        }
        if (_tunnelLastLog < 0 || elapsed - _tunnelLastLog >= 0.5)
        {
            _tunnelLastLog = elapsed;
            ModEntry.Log("GW88 tunnel tele simSec=" + elapsed.ToString("0.00", CultureInfo.InvariantCulture)
                + " along=" + along.ToString("0", CultureInfo.InvariantCulture)
                + " speed=" + speed.ToString("0.0", CultureInfo.InvariantCulture)
                + " drag=" + (drag ? "1" : "0")
                + " scale=" + scale.ToString("0.##", CultureInfo.InvariantCulture)
                + " super=" + super.ToString("0.##", CultureInfo.InvariantCulture)
                + " tid=" + tid.ToString(CultureInfo.InvariantCulture) + " dir=" + dir.ToString(CultureInfo.InvariantCulture));
        }
        if (elapsed >= 8.0 || along > 0)
        {
            if (elapsed < 8.0 && along > 0) { /* keep until 8 s unless lost */ }
            if (elapsed >= 8.0)
            {
                ModEntry.Log("GW88 tunnel result simSec=" + elapsed.ToString("0.00", CultureInfo.InvariantCulture)
                    + " maxSpeed=" + _tunnelMaxSpeed.ToString("0.0", CultureInfo.InvariantCulture)
                    + " sawDrag=" + (_tunnelSawDrag ? "true" : "false")
                    + " maxScale=" + _tunnelMaxScale.ToString("0.##", CultureInfo.InvariantCulture)
                    + " maxSuper=" + _tunnelMaxSuper.ToString("0.##", CultureInfo.InvariantCulture)
                    + " tid=" + _tunnelId.ToString(CultureInfo.InvariantCulture) + " dir=" + _tunnelDir.ToString(CultureInfo.InvariantCulture));
                Finish(s, tick);
            }
        }
    }

    private static void Finish(StrategyState s, long tick)
    {
        if (_probe != null)
        {
            try
            {
                SimRoot? sim = _probe.Sim;
                if (sim != null && _probe.ExistsInSim(sim)) sim.Ships.Remove(_probe, dispose: true, handleLostShip: false);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("GW88 cleanup error: " + ex.GetType().Name + ": " + ex.Message);
            }
            _probe = null;
        }
        CompanyState c = s.Company ?? new CompanyState();
        ModEntry.Log("GW88 scenario done tick=" + tick.ToString(CultureInfo.InvariantCulture)
            + " money=" + c.Money.ToString(CultureInfo.InvariantCulture)
            + " income=" + c.Income.ToString("0.###", CultureInfo.InvariantCulture)
            + " expenses=" + c.Expenses.ToString("0.###", CultureInfo.InvariantCulture)
            + " sent=" + c.ConvoysSent.ToString(CultureInfo.InvariantCulture)
            + " arrived=" + c.ConvoysArrived.ToString(CultureInfo.InvariantCulture)
            + " robbed=" + c.ConvoysRobbed.ToString(CultureInfo.InvariantCulture)
            + " lost=" + c.ConvoysLost.ToString(CultureInfo.InvariantCulture)
            + " enginesOwned=" + c.SuperEnginesOwned.ToString(CultureInfo.InvariantCulture)
            + " enginesBought=" + c.SuperEnginesBought.ToString(CultureInfo.InvariantCulture)
            + " enginesSold=" + c.SuperEnginesSold.ToString(CultureInfo.InvariantCulture)
            + " wrecksCreated=" + (s.Economy != null ? s.Economy.WrecksCreated.ToString(CultureInfo.InvariantCulture) : "0")
            + " wreckedSalvaged=" + (s.Economy != null ? s.Economy.WrecksSalvaged.ToString(CultureInfo.InvariantCulture) : "0"));
        _done = true;
        _active = false;
    }

    private static void Seed(StationRecord st, string resource, float amount)
    {
        st.Inventory ??= new SortedDictionary<string, float>(StringComparer.Ordinal);
        EconomyRules.AddStock(st, resource, amount, EconomyRules.OverflowCap);
    }

    private static string Stock(StationRecord st, string resource)
    {
        return StockNumber(st, resource).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static float StockNumber(StationRecord st, string resource)
    {
        if (st.Inventory != null && st.Inventory.TryGetValue(resource, out float v) && float.IsFinite(v) && v > 0f) return v;
        return 0f;
    }

    private static string Flow(StrategyState s, string resource)
    {
        if (s.Economy?.Stats != null && s.Economy.Stats.TryGetValue(resource, out ResourceFlow? f) && f != null)
        {
            return resource + ":p=" + f.Produced.ToString("0.#", CultureInfo.InvariantCulture) + ",c=" + f.Consumed.ToString("0.#", CultureInfo.InvariantCulture);
        }
        return resource + ":none";
    }
}
