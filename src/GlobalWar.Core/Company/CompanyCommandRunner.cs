using System;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;

namespace GlobalWar.Core.Company;

/// <summary>
/// 8.4/8.5: minimal game-free adapter for company commands (assemble | sell | buy | status |
/// market | buy-engine | sell-engine); used by the mod runtime (TryExecuteCompanyCommand) and
/// covered by Stage84Tests/Stage85Tests. Unknown ops -> bad-op.
/// </summary>
public static class CompanyCommandRunner
{
    public const string ErrNotMain = "not-main";
    public const string ErrBadOp = "bad-op";

    public static CompanyCommandResult Execute(StrategyState state, WorldModel world, CompanyCommand cmd, long tick, StrategyTuning tuning)
    {
        var result = new CompanyCommandResult();
        if (state == null || world == null || cmd == null)
        {
            result.Error = ErrBadOp;
            return result;
        }
        StrategyTuning t = tuning ?? state.Tuning ?? new StrategyTuning();
        string op = (cmd.Op ?? "").Trim().ToLowerInvariant();
        switch (op)
        {
            case "assemble":
            {
                var req = new CompanyConvoyRequest
                {
                    FromStationId = cmd.From,
                    ToStationId = cmd.To,
                    Transports = cmd.Transports,
                    Escorts = cmd.Escorts,
                    Cargo = cmd.Cargo,
                    TransportBlueprintId = cmd.TransportBlueprintId,
                    EscortBlueprintId = cmd.EscortBlueprintId,
                    SuperEngine = cmd.SuperEngine
                };
                result.Ok = CompanyRules.TryAssembleConvoy(state, world, req, tick, t, out int convoyId, out string err);
                result.Error = err;
                result.ConvoyId = convoyId;
                break;
            }
            case "sell":
            {
                result.Ok = CompanyTrade.TryManualSell(state, world, cmd.Station, cmd.Convoy, cmd.Resource ?? "", cmd.Amount, tick, t, out float revenue, out string err);
                result.Error = err;
                result.Amount = revenue;
                break;
            }
            case "buy":
            {
                result.Ok = CompanyTrade.TryManualBuy(state, world, cmd.Station, cmd.Resource ?? "", cmd.Amount, cmd.Dest, tick, t, out float cost, out string err);
                result.Error = err;
                result.Amount = cost;
                break;
            }
            case "status":
                result.Ok = true;
                result.Summary = CompanyRules.StatusSummary(state);
                break;
            case "market":
            {
                StationRecord? station = CompanyRules.FindStation(state, cmd.Station);
                if (station == null)
                {
                    result.Error = StationMarket.ErrNoStation;
                    break;
                }
                if (!CompanyRules.IsAllowedStation(state, station))
                {
                    result.Error = StationMarket.ReasonNotAllowed;
                    break;
                }
                result.Ok = true;
                result.Summary = StationMarket.DescribeOffer(state, station, t);
                break;
            }
            case "buy-engine":
            {
                int amount = ParseEngineAmount(cmd.Amount, t);
                result.Ok = StationMarket.TryBuySuperEngine(state, cmd.Station, amount, t, out float cost, out string err);
                result.Error = err;
                result.Amount = cost;
                break;
            }
            case "sell-engine":
            {
                int amount = ParseEngineAmount(cmd.Amount, t);
                result.Ok = StationMarket.TrySellSuperEngine(state, cmd.Station, amount, t, out float revenue, out string err);
                result.Error = err;
                result.Amount = revenue;
                break;
            }
            default:
                result.Error = ErrBadOp;
                break;
        }
        return result;
    }

    /// <summary>8.5: whole positive part count within MarketMaxPurchase; NaN/Infinity/fraction -> 0 (bad-amount).</summary>
    private static int ParseEngineAmount(float raw, StrategyTuning t)
    {
        if (!float.IsFinite(raw) || raw < 1f || MathF.Floor(raw) != raw) return 0;
        int max = t.MarketMaxPurchase >= 1 ? t.MarketMaxPurchase : 10;
        if (raw > max) return 0;
        return (int)raw;
    }
}
