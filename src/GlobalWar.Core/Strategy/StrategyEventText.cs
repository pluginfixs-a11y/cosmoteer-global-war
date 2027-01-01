using System;
using System.Globalization;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// Pure argument computation for the war map event summary. The localized template
/// ("GlobalWar/WarMap/Event&lt;Kind&gt;") and faction names stay in the GUI; this class formats
/// the arguments and parses the auto-battle summary so it is covered by Core unit tests.
/// </summary>
public static class StrategyEventText
{
    public static string KindSuffix(StrategyEvent ev)
    {
        if (ev == null) throw new ArgumentNullException(nameof(ev));
        return ev.Kind switch
        {
            StrategyEventKind.BattleResolved => "BattleResolved",
            StrategyEventKind.BattlePendingReal => "BattlePendingReal",
            StrategyEventKind.FleetDestroyed => "FleetDestroyed",
            StrategyEventKind.ConvoyRaided => "ConvoyRaided",
            StrategyEventKind.ShipLost => "ShipLost",
            StrategyEventKind.StationResupplied => "StationResupplied",
            StrategyEventKind.StationDestroyed => "StationDestroyed",
            StrategyEventKind.StationBuilt => "StationBuilt",
            StrategyEventKind.StationCaptured => "StationCaptured",
            StrategyEventKind.SectorCaptured => "SectorCaptured",
            StrategyEventKind.SectorResettled => "SectorResettled",
            StrategyEventKind.Capitulation => "Capitulation",
            StrategyEventKind.MotherShipLost => "MotherShipLost",
            StrategyEventKind.PlayerThreat => "PlayerThreat",
            StrategyEventKind.PlayerAction => "PlayerAction",
            StrategyEventKind.RealBattleResolved => "RealBattleResolved",
            StrategyEventKind.ConvoyRobbed => "ConvoyRobbed",
            StrategyEventKind.ConvoyArrived => "ConvoyArrived",
            StrategyEventKind.TunnelActivated => "TunnelActivated",
            StrategyEventKind.TunnelDeactivated => "TunnelDeactivated",
            _ => ev.Kind.ToString()
        };
    }

    public static string Format(StrategyEvent ev, Func<StrategyEventKind, string> templateForKind, Func<int, string> factionName)
    {
        if (ev == null) throw new ArgumentNullException(nameof(ev));
        if (templateForKind == null) throw new ArgumentNullException(nameof(templateForKind));
        if (factionName == null) throw new ArgumentNullException(nameof(factionName));
        string template = templateForKind(ev.Kind) ?? "";
        string tick = ev.Tick.ToString(CultureInfo.InvariantCulture);
        switch (ev.Kind)
        {
            case StrategyEventKind.BattleResolved:
            case StrategyEventKind.RealBattleResolved:
            {
                int winner = ParseSummaryInt(ev.Summary, "winner");
                int lostA = ParseSummaryInt(ev.Summary, "lostA");
                int lostB = ParseSummaryInt(ev.Summary, "lostB");
                string winnerName = winner >= 0 ? factionName(winner) : factionName(-1);
                return string.Format(CultureInfo.InvariantCulture, template, winnerName,
                    lostA >= 0 ? lostA.ToString(CultureInfo.InvariantCulture) : "?",
                    lostB >= 0 ? lostB.ToString(CultureInfo.InvariantCulture) : "?",
                    tick);
            }
            case StrategyEventKind.BattlePendingReal:
                return string.Format(CultureInfo.InvariantCulture, template,
                    factionName(ev.FactionA), factionName(ev.FactionB), tick);
            case StrategyEventKind.StationDestroyed:
            case StrategyEventKind.StationBuilt:
            case StrategyEventKind.StationCaptured:
            case StrategyEventKind.SectorCaptured:
            case StrategyEventKind.SectorResettled:
            case StrategyEventKind.Capitulation:
            case StrategyEventKind.MotherShipLost:
            case StrategyEventKind.PlayerThreat:
            case StrategyEventKind.PlayerAction:
                return string.Format(CultureInfo.InvariantCulture, template,
                    factionName(ev.FactionA), factionName(ev.FactionB), tick);
            default:
                return string.Format(CultureInfo.InvariantCulture, template,
                    factionName(ev.FactionA), tick);
        }
    }

    public static int ParseSummaryInt(string? summary, string key)
    {
        if (string.IsNullOrEmpty(summary) || string.IsNullOrEmpty(key)) return -1;
        string token = key + "=";
        int idx = summary.IndexOf(token, StringComparison.Ordinal);
        if (idx < 0) return -1;
        int start = idx + token.Length;
        int end = start;
        if (end < summary.Length && summary[end] == '-') end++;
        while (end < summary.Length && char.IsDigit(summary[end])) end++;
        if (end == start || (end == start + 1 && summary[start] == '-')) return -1;
        return int.TryParse(summary.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : -1;
    }
}
