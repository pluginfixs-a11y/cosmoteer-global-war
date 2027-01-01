using System;
using GlobalWar.Core.Economy;

namespace GlobalWar.Core.Company;

/// <summary>
/// 8.4: game-free money arithmetic between the company wallet (CompanyState.Money) and the game's
/// PlayerState.Money (the source of truth in Main mode). The runtime only calls these helpers, so
/// the command-outside-tick / multi-tick / no-double-apply behaviour is unit-testable in Core.
/// </summary>
public static class CompanyMoneyRules
{
    /// <summary>Adopts the player's money as the company wallet (clamped to [0, MaxMoney]).</summary>
    public static int AdoptFromPlayer(int companyMoney, int playerMoney)
    {
        if (playerMoney < 0) playerMoney = 0;
        if (playerMoney > PlayerMoneyRules.MaxMoney) playerMoney = PlayerMoneyRules.MaxMoney;
        return playerMoney;
    }

    /// <summary>Applies the company delta (after - before) to the player's money in whole units.</summary>
    public static int ApplyCompanyDelta(int playerMoney, int companyBefore, int companyAfter)
    {
        if (playerMoney < 0) playerMoney = 0;
        if (companyBefore < 0) companyBefore = 0;
        if (companyAfter < 0) companyAfter = 0;
        long delta = (long)companyAfter - companyBefore;
        if (delta == 0) return playerMoney;
        if (delta > 0) return PlayerMoneyRules.ApplyIncome(playerMoney, delta);
        return PlayerMoneyRules.ApplyExpense(playerMoney, -delta);
    }

    /// <summary>One settlement after a tick/frame: applies the delta against the baseline once.</summary>
    public static int SettleCompanyToPlayer(int playerMoney, int baseline, int companyAfter, out int newCompany)
    {
        int newPlayer = ApplyCompanyDelta(playerMoney, baseline, companyAfter);
        newCompany = newPlayer < 0 ? 0 : newPlayer;
        return newPlayer;
    }

    /// <summary>Command executed outside the tick: applies the delta immediately to the player's money.</summary>
    public static int CommandResult(int playerMoney, int companyBefore, int companyAfter, out int newPlayer, out int newCompany)
    {
        newPlayer = ApplyCompanyDelta(playerMoney, companyBefore, companyAfter);
        newCompany = newPlayer < 0 ? 0 : newPlayer;
        return newPlayer;
    }
}
