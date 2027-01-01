using System;
using System.Globalization;
using System.IO;
using Cosmoteer.Game;
using Cosmoteer.Ships;
using GlobalWar.Core.Company;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling.Gui;

namespace GlobalWar;

/// <summary>
/// 036 TEMPORARY dev hook (.test-run only): verifies the comms button install, the station contact
/// window/trade path and the Main wallet leak fix. Configured by gw21.json in ModEntry.ModDir
/// (silent when absent); removed from src/ before the final build (source archived in
/// specs/021-bughunt-wave2/hook/).
/// </summary>
internal static class Stage21Comms
{
    private static bool _configured;
    private static bool _active;
    private static bool _started;
    private static bool _opened;
    private static bool _done;
    private static int _ticks;
    private static int _startMoney;
    private static int _stationId = -1;

    public static void Tick(GlobalWarGameModeManager mgr, GameRoot? game, GlobalWarSaveState? state)
    {
        try
        {
            if (_done) return;
            if (game?.Sim == null || state?.Strategy == null || state.World == null) return;
            if (!_configured)
            {
                _configured = true;
                string path = Path.Combine(ModEntry.ModDir, "gw21.json");
                if (!File.Exists(path)) return;
                _active = true;
                ModEntry.Log("GW21 dev loaded");
            }
            if (!_active) return;
            StrategyState s = state.Strategy;
            long tick = s.Tick;
            if (!_started)
            {
                if (tick <= 0 || tick < 6) return;
                _started = true;
                state.PlayMode = GlobalWarPlayMode.Main;
                PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
                ps.Money = 100000;
                state.Profile.Money = 100000;
                s.Company ??= new CompanyState();
                s.Company.Money = CompanyMoneyRules.AdoptFromPlayer(s.Company.Money, 100000);
                _startMoney = 100000;
                ModEntry.Log("GW21 start tick=" + tick.ToString(CultureInfo.InvariantCulture)
                    + " money=" + ps.Money.ToString(CultureInfo.InvariantCulture)
                    + " company=" + s.Company.Money.ToString(CultureInfo.InvariantCulture));
                GlobalWarCommsGui.Install(game, mgr);
                return;
            }
            if (!_opened)
            {
                int fallbackId = -1;
                Ship? fallbackShip = null;
                for (int i = 0; i < s.Stations.Count; i++)
                {
                    StationRecord st = s.Stations[i];
                    if (st == null || st.DestroyedAtTick > 0 || st.Health <= 0f) continue;
                    if (!CompanyRules.IsAllowedStation(s, st)) continue;
                    if (!mgr.TryGetStationShip(st.Id, out Ship? ship) || ship == null) continue;
                    bool tradable = st.Kind == StrategicPointKind.Station || st.Kind == StrategicPointKind.Hub || st.Kind == StrategicPointKind.Shipyard;
                    if (!tradable)
                    {
                        if (fallbackId < 0) { fallbackId = st.Id; fallbackShip = ship; }
                        continue;
                    }
                    _stationId = st.Id;
                    ModEntry.Log("GW21 station materialized id=S" + st.Id.ToString(CultureInfo.InvariantCulture)
                        + " kind=" + st.Kind + " faction=" + st.FactionId.ToString(CultureInfo.InvariantCulture)
                        + " name=" + SafeName(ship));
                    GlobalWarCommWindow.Open(game, mgr, _stationId);
                    _opened = true;
                    break;
                }
                if (!_opened && fallbackId >= 0 && fallbackShip != null)
                {
                    _stationId = fallbackId;
                    ModEntry.Log("GW21 station materialized id=S" + fallbackId.ToString(CultureInfo.InvariantCulture) + " fallback=true");
                    GlobalWarCommWindow.Open(game, mgr, _stationId);
                    _opened = true;
                }
                if (!_opened) return;
            }
            _ticks++;
            if (_ticks == 5)
            {
                try
                {
                    CompanyCommandResult res = mgr.TryExecuteCompanyCommand(game, state, new CompanyCommand { Op = "buy-engine", Station = _stationId, Amount = 1f });
                    ModEntry.Log("GW21 trade op=buy-engine ok=" + (res.Ok ? "true" : "false") + " err=" + res.Error);
                }
                catch (Exception ex)
                {
                    ModEntry.Log("GW21 trade error: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            if (_ticks == 10 && game.Gui != null)
            {
                bool closed = false;
                foreach (WindowBox wb in game.Gui.FloatingWindows.Children)
                {
                    if (wb is GlobalWarCommWindow gw)
                    {
                        gw.SelfActive = false;
                        closed = true;
                        break;
                    }
                }
                ModEntry.Log("GW21 close requested=" + (closed ? "true" : "false"));
            }
            if (_ticks == 15)
            {
                GlobalWarCommWindow.Open(game, mgr, _stationId);
                ModEntry.Log("GW21 reopen requested");
            }
            if (_ticks == 20 && game.Gui != null)
            {
                bool present = false;
                foreach (WindowBox wb in game.Gui.FloatingWindows.Children)
                {
                    if (wb is GlobalWarCommWindow) { present = true; break; }
                }
                ModEntry.Log("GW21 reopen windowPresent=" + (present ? "true" : "false"));
            }
            if (_ticks >= 60)
            {
                PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
                ModEntry.Log("GW21 money after=" + ps.Money.ToString(CultureInfo.InvariantCulture)
                    + " profile=" + state.Profile.Money.ToString(CultureInfo.InvariantCulture)
                    + " company=" + (s.Company != null ? s.Company.Money.ToString(CultureInfo.InvariantCulture) : "-1")
                    + " ticks=" + _ticks.ToString(CultureInfo.InvariantCulture));
                ModEntry.Log("GW21 done moneyKept=" + (ps.Money == _startMoney ? "true" : "false"));
                _done = true;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("GW21 error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string SafeName(Ship ship)
    {
        try { return ship.Metadata.PlainShipName; }
        catch { return "?"; }
    }
}
