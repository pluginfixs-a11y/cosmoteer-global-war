using System;
using System.IO;
using System.Linq;
using GlobalWar;
using Xunit;

namespace GlobalWar.Tests;

public class BoostMathTests
{
    private static BoostTuning Cfg() => new BoostTuning();

    [Fact]
    public void Defaults_AreValid()
    {
        var cfg = new GlobalWarConfig();
        Assert.Empty(GlobalWarConfigIO.ValidateAll(cfg));
        Assert.True(cfg.Limits.ForceUnlimitedLinearVelocity);
    }

    [Fact]
    public void Config_RoundTrip_And_Validation()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            var first = GlobalWarConfigIO.LoadOrCreate(path, _ => { });
            Assert.True(File.Exists(path));
            first.Boost.BaseMultiplier = 6.0;
            string serialized = GlobalWarConfigIO.Serialize(first);
            File.WriteAllText(path, serialized);
            var second = GlobalWarConfigIO.LoadOrCreate(path, _ => { });
            Assert.Equal(6.0, second.Boost.BaseMultiplier);

            second.Boost.BaseMultiplier = 0.5;
            Assert.Throws<InvalidDataException>(() =>
            {
                File.WriteAllText(path, GlobalWarConfigIO.Serialize(second));
                GlobalWarConfigIO.LoadOrCreate(path, _ => { });
            });
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SizeScale_And_Multiplier_Respect_Mass_And_SuperEngines()
    {
        var cfg = Cfg();
        Assert.Equal(1.0, BoostMath.SizeScale(1000, cfg), 6);
        Assert.Equal(1.0, BoostMath.SizeScale(3000, cfg), 6);
        Assert.Equal(0.5, BoostMath.SizeScale(30000, cfg), 6);
        Assert.Equal(0.75, BoostMath.SizeScale(16500, cfg), 6);

        // 8.6a decision B+C (01.01.2027): BonusPerSuperEngine 0.4, cap x7 (5 super engines on a small ship = 7).
        Assert.Equal(5.0, BoostMath.ComputeMultiplier(0, 1000, cfg), 6);
        Assert.Equal(7.0, BoostMath.ComputeMultiplier(5, 1000, cfg), 6);
        Assert.Equal(7.0, BoostMath.ComputeMultiplier(5, 3000.0, cfg), 6);
        Assert.Equal(5.0, BoostMath.ComputeMultiplier(0, 3000.0, cfg), 6);
        Assert.True(BoostMath.ComputeMultiplier(5, 3001.0, cfg) < 7.0);
        Assert.Equal(7.0, BoostMath.ComputeMultiplier(50, 1000, cfg), 6);
        Assert.Equal(2.5, BoostMath.ComputeMultiplier(0, 30000, cfg), 6);
        Assert.Equal(4.5, BoostMath.ComputeMultiplier(5, 30000, cfg), 6);
        Assert.Equal(5.7, BoostMath.ComputeMultiplier(8, 30000, cfg), 6);
        Assert.Equal(2.9, BoostMath.ComputeMultiplier(1, 30000, cfg), 6);
    }

    [Fact]
    public void RecoveryDuration_Depends_On_Size()
    {
        var cfg = Cfg();
        Assert.Equal(7.5, BoostMath.ComputeRecoveryDuration(1000, cfg), 6);
        Assert.Equal(11.25, BoostMath.ComputeRecoveryDuration(16500, cfg), 6);
        Assert.Equal(15.0, BoostMath.ComputeRecoveryDuration(30000, cfg), 6);
    }

    [Fact]
    public void Timer_Full_Cycle_Charging_Active_Recovery_Cooldown()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.True(t.IsReady(100.0));
        Assert.True(t.Toggle(100.0, 5.0, 10.0));
        Assert.Equal(BoostPhase.Charging, t.Phase);
        Assert.Equal(0.5, t.SpeedFactor(105.0), 6);
        Assert.Equal(1.0, t.ThrustFactor(105.0), 6);
        Assert.Equal(8.0, t.DragLossFactor(105.0), 6);
        Assert.True(t.SuperEnginesActive);
        Assert.False(t.SystemsEnabled);

        Assert.False(t.Update(109.9));
        Assert.True(t.Update(110.0));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.Equal(5.0, t.SpeedFactor(115.0), 6);
        Assert.Equal(1.0, t.ThrustFactor(115.0), 6);
        Assert.Equal(0.008, t.DragLossFactor(115.0), 6);
        double terminal = Math.Cbrt(t.ThrustFactor(115.0) / t.DragLossFactor(115.0));
        Assert.Equal(5.0, terminal, 6);
        Assert.False(t.Update(100000.0));

        Assert.True(t.Toggle(130.0, 5.0, 10.0));
        Assert.Equal(BoostPhase.Recovery, t.Phase);
        Assert.Equal(1.0, t.SpeedFactor(130.0), 6);
        Assert.Equal(1.0, t.SpeedFactor(135.0), 6);
        Assert.Equal(1.0, t.ThrustFactor(135.0), 6);
        Assert.Equal(0.0, t.DragLossFactor(130.0), 6);
        Assert.Equal(0.0, t.DragLossFactor(135.0), 6);
        Assert.False(t.SystemsEnabled);
        Assert.False(t.SuperEnginesActive);
        Assert.False(t.Toggle(131.0, 5.0, 10.0));

        Assert.False(t.Update(139.9));
        Assert.True(t.Update(140.0));
        Assert.Equal(BoostPhase.Idle, t.Phase);
        Assert.True(t.SystemsEnabled);
        Assert.Equal(1.0, t.SpeedFactor(140.0), 6);
        Assert.True(t.IsReady(140.0));
        // No cooldown: can start charging again immediately after Recovery.
        Assert.True(t.Toggle(140.0, 5.0, 10.0));
        Assert.Equal(BoostPhase.Charging, t.Phase);
    }

    [Fact]
    public void Toggle_FromActive_UsesNewRecoveryDuration()
    {
        // 036 (iceman-b9 quickwin): mass/super-engine change before a manual cancel must apply the
        // fresh recovery duration instead of the one captured when Charging started.
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.True(t.Toggle(0.0, 5.0, 10.0));
        Assert.True(t.Update(10.0));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.Equal(10.0, t.RecoveryDuration, 6);
        Assert.True(t.Toggle(20.0, 5.0, 15.0));
        Assert.Equal(BoostPhase.Recovery, t.Phase);
        Assert.Equal(15.0, t.RecoveryDuration, 6);
        Assert.False(t.Update(34.9));
        Assert.True(t.Update(35.0));
        Assert.Equal(BoostPhase.Idle, t.Phase);
    }

    [Fact]
    public void Charging_Cancel_Goes_Through_Recovery_Then_Cooldown()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.True(t.Toggle(0.0, 5.0, 10.0));
        Assert.Equal(BoostPhase.Charging, t.Phase);
        Assert.True(t.ForceRecovery(4.0));
        Assert.Equal(BoostPhase.Recovery, t.Phase);
        Assert.False(t.ForceRecovery(4.5));
        Assert.True(t.Update(14.0));
        Assert.Equal(BoostPhase.Idle, t.Phase);
        Assert.True(t.IsReady(14.0));
        Assert.True(t.Toggle(14.0, 5.0, 10.0));
        Assert.Equal(BoostPhase.Charging, t.Phase);
    }

    [Fact]
    public void Active_Multiplier_Fixed_For_Duration()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.True(t.Toggle(0.0, 10.0, 15.0));
        Assert.True(t.Update(10.0));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.Equal(10.0, t.Multiplier, 6);
        Assert.Equal(10.0, t.SpeedFactor(500.0), 6);
        Assert.Equal(0.001, t.DragLossFactor(500.0), 6);
    }

    [Fact]
    public void Recovery_Brake_Decays_To_One_Percent_And_Distance_Matches_Integral()
    {
        const double duration = 7.5;
        const double speed = 500.0;
        double rate = BoostMath.RecoveryBrakeRate(duration);
        Assert.Equal(Math.Log(100.0) / duration, rate, 9);
        double expectedDistance = speed * (1.0 - BoostMath.RecoveryEndSpeedFraction) / rate;
        Assert.Equal(expectedDistance, BoostMath.BrakeDistance(speed, duration), 6);
        Assert.Equal(0.0, BoostMath.BrakeDistance(0.0, duration), 9);

        double dt = 1.0 / 60.0;
        double v = speed;
        double distance = 0.0;
        double factor = BoostMath.RecoverySpeedFactorForStep(dt, duration);
        int steps = (int)Math.Round(duration / dt);
        for (int i = 0; i < steps; i++)
        {
            distance += v * dt;
            v *= factor;
        }
        Assert.Equal(speed * BoostMath.RecoveryEndSpeedFraction, v, 3);
        Assert.InRange(distance, expectedDistance * 0.99, expectedDistance * 1.01);
    }

    [Fact]
    public void Defaults_New_Fields_Are_Set()
    {
        var cfg = Cfg();
        Assert.Equal("K", cfg.Hotkey);
        Assert.Equal(5.0, cfg.BaseMultiplier, 6);
    }

    [Fact]
    public void Drag_Scale_Clamps_To_Ninety_Percent_Loss()
    {
        Assert.Equal(10.0, BoostMath.ScaleDragScalar(100.0, 70.0, 8.0), 6);
        Assert.Equal(20.0, BoostMath.ScaleDragScalar(100.0, 90.0, 8.0), 6);
        Assert.Equal(99.6, BoostMath.ScaleDragScalar(100.0, 90.0, 0.04), 6);
        Assert.Equal(70.0, BoostMath.ScaleDragScalar(100.0, 70.0, 1.0), 6);
        Assert.Equal(10.0, BoostMath.ScaleDragScalar(100.0, 90.0, 50.0), 6);
        Assert.Equal(105.0, BoostMath.ScaleDragScalar(100.0, 105.0, 8.0), 6);
    }

    [Fact]
    public void CancelToIdle_Ends_Only_Active()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.False(t.CancelToIdle(0.0));
        Assert.True(t.Toggle(0.0, 5.0, 10.0));
        Assert.False(t.CancelToIdle(1.0));
        Assert.Equal(BoostPhase.Charging, t.Phase);
        Assert.True(t.Update(10.0));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.True(t.CancelToIdle(11.0));
        Assert.Equal(BoostPhase.Idle, t.Phase);
        Assert.True(t.SystemsEnabled);
        Assert.True(t.IsReady(11.0));
        Assert.Equal(1.0, t.Multiplier, 6);
    }

    [Fact]
    public void AutoCancel_Decides_By_Destination_And_BrakeDistance_Not_Alignment()
    {
        const double t = 7.5;
        // Idle/Recovery never auto-cancel.
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Idle, true, 10, 30, 500, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Recovery, true, 10, 30, 500, t));

        // Active without destination: manual flight (including boost from standstill) is never
        // auto-cancelled; the player cancels it with K.
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, false, 0, 30, 50, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, false, 0, 30, 0.5, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, false, 0, 30, 0, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Charging, false, 0, 30, 0, t));

        // Parked at destination: Charging keeps charging (new order may come), Active is cancelled.
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Charging, true, 10, 30, 0.5, t));
        Assert.Equal(AutoCancelAction.CancelToIdle, BoostAutoCancel.Decide(BoostPhase.Active, true, 10, 30, 0.5, t));

        // Brake distance decides Recovery; no alignment gate even for a target inside the turn circle.
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, true, 100, 30, 60, t));
        Assert.Equal(AutoCancelAction.Recovery, BoostAutoCancel.Decide(BoostPhase.Active, true, 90, 30, 60, t));
        Assert.Equal(AutoCancelAction.Recovery, BoostAutoCancel.Decide(BoostPhase.Active, true, 500, 30, 900, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, true, 2000, 30, 900, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(BoostPhase.Active, true, 2000, 30, 60, t));
    }

    [Fact]
    public void Manual_Boost_From_Standstill_Without_Destination_Stays_Active()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.True(t.Toggle(0.0, 5.0, 10.0));
        Assert.True(t.Update(10.0));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.Decide(t.Phase, false, 0, 30, 0.0, t.RecoveryDuration));
        Assert.Equal(BoostPhase.Active, t.Phase);
        Assert.True(t.CancelToIdle(11.0));
        Assert.Equal(BoostPhase.Idle, t.Phase);
    }

    [Fact]
    public void BoostAiPolicy_Guards_PlayerShipAndManualBoost_AreRespected()
    {
        // iceman-12: human player ship never gets an AI boost, even when every other condition holds.
        Assert.False(BoostAiPolicy.CanStartForAiShip(true, aiBoostEnabled: true, inCombat: false, BoostPhase.Idle, hasMoveLocation: true, modeAllowsBoost: true));
        Assert.True(BoostAiPolicy.CanStartForAiShip(false, aiBoostEnabled: true, inCombat: false, BoostPhase.Idle, hasMoveLocation: true, modeAllowsBoost: true));
        Assert.False(BoostAiPolicy.CanStartForAiShip(false, aiBoostEnabled: true, inCombat: true, BoostPhase.Idle, hasMoveLocation: true, modeAllowsBoost: true));
        // Combat notify cancels only an AI-started boost; a manual (player) boost stays untouched.
        Assert.False(BoostAiPolicy.ShouldCancelAiOnCombat(aiStarted: false, BoostPhase.Active));
        Assert.False(BoostAiPolicy.ShouldCancelAiOnCombat(aiStarted: true, BoostPhase.Idle));
        Assert.True(BoostAiPolicy.ShouldCancelAiOnCombat(aiStarted: true, BoostPhase.Charging));
        Assert.True(BoostAiPolicy.ShouldCancelAiOnCombat(aiStarted: true, BoostPhase.Active));
        Assert.True(BoostAiPolicy.ShouldCancelAiOnCombat(aiStarted: true, BoostPhase.Recovery));
    }

    [Fact]
    public void BoostAiPolicy_NoStartInCombat_RequiresMoveDestination_CancelsActiveInCombat()
    {
        // Can start only: enabled, not in combat, Idle, MoveCommand.Location present.
        Assert.True(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Idle, hasMoveLocation: true));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: false, inCombat: false, BoostPhase.Idle, hasMoveLocation: true));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: true, BoostPhase.Idle, hasMoveLocation: true));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Idle, hasMoveLocation: false));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Charging, hasMoveLocation: true));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Active, hasMoveLocation: true));
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Recovery, hasMoveLocation: true));
        // 7.5 (Q113 C): AI boost only for retreat/move modes (default modeAllowsBoost cases are above).
        Assert.False(BoostAiPolicy.CanStart(aiBoostEnabled: true, inCombat: false, BoostPhase.Idle, hasMoveLocation: true, modeAllowsBoost: false));

        // Combat cancels any non-Idle AI boost phase.
        Assert.True(BoostAiPolicy.ShouldCancelOnCombat(inCombat: true, BoostPhase.Charging));
        Assert.True(BoostAiPolicy.ShouldCancelOnCombat(inCombat: true, BoostPhase.Active));
        Assert.True(BoostAiPolicy.ShouldCancelOnCombat(inCombat: true, BoostPhase.Recovery));
        Assert.False(BoostAiPolicy.ShouldCancelOnCombat(inCombat: true, BoostPhase.Idle));
        Assert.False(BoostAiPolicy.ShouldCancelOnCombat(inCombat: false, BoostPhase.Charging));
        Assert.False(BoostAiPolicy.ShouldCancelOnCombat(inCombat: false, BoostPhase.Active));
    }

    [Fact]
    public void AutoCancel_ForCommand_StalledAttackAndMoveWithoutLocation_CancelToIdle()
    {
        const double t = 7.5;
        // AttackCommand and MoveCommand without Location: force Idle in Charging and Active.
        foreach (BoostPhase phase in new[] { BoostPhase.Charging, BoostPhase.Active })
        {
            Assert.Equal(AutoCancelAction.CancelToIdle, BoostAutoCancel.DecideForCommand(phase, BoostCommandStatus.Attack, 0, 30, 50, t));
            Assert.Equal(AutoCancelAction.CancelToIdle, BoostAutoCancel.DecideForCommand(phase, BoostCommandStatus.MoveWithoutLocation, 0, 30, 0, t));
            // Manual boost with no command / other command keeps the old behaviour (stays active).
            Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(phase, BoostCommandStatus.None, 0, 30, 0, t));
            Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(phase, BoostCommandStatus.OtherCommand, 0, 30, 0, t));
        }
        // Idle/Recovery never react.
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(BoostPhase.Idle, BoostCommandStatus.Attack, 0, 30, 50, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(BoostPhase.Recovery, BoostCommandStatus.MoveWithoutLocation, 0, 30, 50, t));

        // MoveCommand with Location delegates to the normal destination table.
        Assert.Equal(AutoCancelAction.Recovery, BoostAutoCancel.DecideForCommand(BoostPhase.Active, BoostCommandStatus.MoveWithLocation, 90, 30, 60, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(BoostPhase.Active, BoostCommandStatus.MoveWithLocation, 2000, 30, 60, t));
        Assert.Equal(AutoCancelAction.CancelToIdle, BoostAutoCancel.DecideForCommand(BoostPhase.Active, BoostCommandStatus.MoveWithLocation, 10, 30, 0.5, t));
        Assert.Equal(AutoCancelAction.None, BoostAutoCancel.DecideForCommand(BoostPhase.Charging, BoostCommandStatus.MoveWithLocation, 10, 30, 0.5, t));
    }

    [Fact]
    public void ForceIdle_ResetsAnyNonIdlePhase()
    {
        var cfg = Cfg();
        var t = new BoostTimers(cfg);
        Assert.False(t.ForceIdle(1.0));
        foreach (BoostPhase target in new[] { BoostPhase.Charging, BoostPhase.Active, BoostPhase.Recovery })
        {
            var timers = new BoostTimers(cfg);
            Assert.True(timers.Toggle(0.0, 5.0, 10.0));
            if (target == BoostPhase.Active)
            {
                Assert.True(timers.Update(10.0));
            }
            else if (target == BoostPhase.Recovery)
            {
                Assert.True(timers.ForceRecovery(1.0));
            }
            Assert.Equal(target, timers.Phase);
            Assert.True(timers.ForceIdle(2.0));
            Assert.Equal(BoostPhase.Idle, timers.Phase);
            Assert.True(timers.SystemsEnabled);
            Assert.Equal(1.0, timers.Multiplier, 6);
        }
    }

    [Fact]
    public void Old_Config_With_Removed_AutoBrakeLead_Still_Loads()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "globalwar.json");
            File.WriteAllText(path, "{\"Boost\":{\"AutoBrakeLeadSeconds\":2,\"Hotkey\":\"K\"}}");
            var cfg = GlobalWarConfigIO.LoadOrCreate(path, _ => { });
            Assert.Equal("K", cfg.Boost.Hotkey);
            Assert.Equal(10.0, cfg.Boost.ChargeSeconds, 6);
            Assert.True(cfg.Boost.AiBoostEnabled);
            Assert.Equal(5, cfg.ConfigVersion);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
