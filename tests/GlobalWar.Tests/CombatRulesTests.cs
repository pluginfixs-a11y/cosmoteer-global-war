using System;
using System.IO;
using GlobalWar.Core.Combat;
using Xunit;

namespace GlobalWar.Tests;

/// <summary>
/// Stage 7.2 (020): game-free combat formulas (sun heat 10/30 km linear, weapon range x4 falloff
/// to 1%, beam range remap and 10 s ramp-up decay) and the bullet falloff whitelist.
/// </summary>
public class CombatRulesTests
{
    [Theory]
    [InlineData(-5f, 1f)]
    [InlineData(0f, 1f)]
    [InlineData(5_000f, 1f)]
    [InlineData(10_000f, 1f)]
    [InlineData(15_000f, 0.75f)]
    [InlineData(20_000f, 0.5f)]
    [InlineData(25_000f, 0.25f)]
    [InlineData(30_000f, 0f)]
    [InlineData(40_000f, 0f)]
    public void SunHeatScale_LinearBetween10And30Km(float distance, float expected)
    {
        Assert.Equal(expected, CombatRules.SunHeatScale(distance), 5);
    }

    [Fact]
    public void SunHeatScale_DegenerateInputs()
    {
        Assert.Equal(0f, CombatRules.SunHeatScale(float.NaN));
        Assert.Equal(0f, CombatRules.SunHeatScale(float.PositiveInfinity));
        Assert.Equal(0f, CombatRules.SunHeatScale(float.NegativeInfinity)); // iceman-06: -Inf is not heat
    }

    [Theory]
    [InlineData(0f, 760f, 1f)]
    [InlineData(190f, 760f, 1f)]
    [InlineData(380f, 760f, 0.67f)]
    [InlineData(475f, 760f, 0.505f)]
    [InlineData(570f, 760f, 0.34f)]
    [InlineData(760f, 760f, 0.01f)]
    [InlineData(1000f, 760f, 0.01f)]
    public void WeaponFalloff_FullUntilQuarterRange_ThenLinearTo1Percent(float distance, float maxRange, float expected)
    {
        Assert.Equal(expected, CombatRules.WeaponFalloff(distance, maxRange), 4);
    }

    [Fact]
    public void WeaponFalloff_RailgunAndOverclockRanges()
    {
        // laser_bolt_small: vanilla 260 -> max 1040, full until 260, 1% at 1040.
        Assert.Equal(1f, CombatRules.WeaponFalloff(260f, 1040f), 5);
        Assert.Equal(0.01f, CombatRules.WeaponFalloff(1040f, 1040f), 5);
        Assert.Equal(0.505f, CombatRules.WeaponFalloff(650f, 1040f), 4);
        // bullet_railgun: vanilla 300 (buff max 600) -> max 1200.
        Assert.Equal(1f, CombatRules.WeaponFalloff(300f, 1200f), 5);
        Assert.Equal(0.01f, CombatRules.WeaponFalloff(1200f, 1200f), 5);
        // bullet_deck_overclock: vanilla 380 (2x 190) -> max 1520, full until 380.
        Assert.Equal(1f, CombatRules.WeaponFalloff(380f, 1520f), 5);
        Assert.Equal(0.01f, CombatRules.WeaponFalloff(1520f, 1520f), 5);
    }

    [Fact]
    public void WeaponFalloff_DegenerateInputsReturnNoChange()
    {
        Assert.Equal(1f, CombatRules.WeaponFalloff(100f, 0f));
        Assert.Equal(1f, CombatRules.WeaponFalloff(100f, -5f));
        Assert.Equal(1f, CombatRules.WeaponFalloff(float.NaN, 760f));
        Assert.Equal(1f, CombatRules.WeaponFalloff(100f, float.NaN));
        Assert.Equal(1f, CombatRules.WeaponFalloff(float.PositiveInfinity, 760f));
    }

    [Fact]
    public void WeaponFalloff_IsMonotonicNonIncreasing()
    {
        float previous = 1f;
        for (float d = 0f; d <= 800f; d += 10f)
        {
            float value = CombatRules.WeaponFalloff(d, 760f);
            Assert.InRange(value, 0.01f, 1f);
            Assert.True(value <= previous + 1e-6f, "falloff grew at d=" + d);
            previous = value;
        }
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.1f, 0f)]
    [InlineData(0.25f, 0f)]
    [InlineData(0.4f, 0.2f)]
    [InlineData(0.625f, 0.5f)]
    [InlineData(0.8f, 0.7333333f)]
    [InlineData(1f, 1f)]
    [InlineData(1.2f, 1f)]
    public void BeamRangeT_PlateauUntilQuarterThenLinear(float raw, float expected)
    {
        Assert.Equal(expected, CombatRules.BeamRangeT(raw), 5);
    }

    [Fact]
    public void BeamRangeT_Degenerate()
    {
        // NaN -> maximum decay (same safe floor as LerpFullToOnePercent(NaN)).
        Assert.Equal(1f, CombatRules.BeamRangeT(float.NaN));
        Assert.Equal(1f, CombatRules.BeamRangeT(float.NegativeInfinity)); // iceman-06: -Inf is minimum effect, not 100%
        Assert.Equal(1f, CombatRules.BeamRangeT(float.PositiveInfinity));
    }

    [Fact]
    public void BeamCombinedEffectScale_RangeAndRampUpDecay()
    {
        // At vanilla range (raw T = 0.25) and fresh beam: 100%.
        Assert.Equal(1f, CombatRules.BeamCombinedEffectScale(0.25f, 0f), 5);
        // At 4x range and fresh beam: 1%.
        Assert.Equal(0.01f, CombatRules.BeamCombinedEffectScale(1f, 0f), 5);
        // After 10 s ramp-up (T = 1) at vanilla range: 1%.
        Assert.Equal(0.01f, CombatRules.BeamCombinedEffectScale(0.25f, 1f), 5);
        // Full composition at 4x range after 10 s: 0.01% (product of both 1% floors).
        Assert.Equal(0.0001f, CombatRules.BeamCombinedEffectScale(1f, 1f), 6);
        // Half ramp (5 s) at vanilla range: 50.5%.
        Assert.Equal(0.505f, CombatRules.BeamCombinedEffectScale(0.25f, 0.5f), 4);
        // Half distance falloff (raw 0.625 -> T 0.5) at fresh beam: 50.5%.
        Assert.Equal(0.505f, CombatRules.BeamCombinedEffectScale(0.625f, 0f), 4);
    }

    [Fact]
    public void LerpFullToOnePercent_Boundaries()
    {
        Assert.Equal(1f, CombatRules.LerpFullToOnePercent(0f), 5);
        Assert.Equal(0.01f, CombatRules.LerpFullToOnePercent(1f), 5);
        Assert.Equal(0.505f, CombatRules.LerpFullToOnePercent(0.5f), 4);
        Assert.Equal(1f, CombatRules.LerpFullToOnePercent(-1f), 5);
        Assert.Equal(0.01f, CombatRules.LerpFullToOnePercent(2f), 5);
        Assert.Equal(0.01f, CombatRules.LerpFullToOnePercent(float.NaN), 5);
    }

    [Fact]
    public void Constants_MatchOwnerNumbers()
    {
        Assert.Equal(10_000f, CombatRules.SunHeatFullRangeMeters);
        Assert.Equal(30_000f, CombatRules.SunHeatMaxRangeMeters);
        Assert.Equal(4f, CombatRules.WeaponRangeMultiplier);
        Assert.Equal(0.01f, CombatRules.MinRangeDamageFraction);
        Assert.Equal(10f, CombatRules.BeamDecaySeconds);
    }

    [Fact]
    public void BulletFalloffIds_IncludeGunsLasersRailgun_ExcludeMissilesMinesUtility()
    {
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.bullet_med"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.bullet_deck_overclock"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.bullet_railgun"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosomoteer.bullet_railgun_overclock"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosomoteer.bullet_railgun_overclock_fragment"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.laser_bolt_small"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.laser_bolt_large"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.disruptor_bolt"));
        Assert.True(CombatRules.ShouldFalloffBullet("cosmoteer.pd_shot"));
        Assert.Equal(15, CombatRules.BulletFalloffIds.Count);

        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.laser_bolt_small_overclock"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.laser_bolt_small/overclock"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.ion_beam_overclock"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.missile_he"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.missile_emp"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.missile_thermal"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.missile_nuke_stage1"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.mine"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.mine_deployed"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.mine_shrapnel"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.flak_large_overclock_field"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.ion_beam"));
        Assert.False(CombatRules.ShouldFalloffBullet("cosmoteer.some_mod_bullet"));
        Assert.False(CombatRules.ShouldFalloffBullet(""));
        Assert.False(CombatRules.ShouldFalloffBullet(null!));
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "mod", "mod.rules")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Repo root with mod/mod.rules not found from " + AppContext.BaseDirectory);
    }

    private static string BlockFor(string rules, string overrideIn)
    {
        string marker = "OverrideIn = \"" + overrideIn + "\"";
        int start = rules.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "mod.rules has no Overrides for " + overrideIn);
        int next = rules.IndexOf("Action = Overrides", start + marker.Length, StringComparison.Ordinal);
        int end = next < 0 ? rules.Length : next;
        return rules.Substring(start, end - start);
    }

    [Fact]
    public void ModRules_BulletsHaveRangeX4AndNoMissileOrMineOverrides()
    {
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        foreach ((string path, string pattern) in new[]
        {
            ("<shots/bullet_deck/bullet_deck.rules>", @"\bRange\s*=\s*760\b"),
            ("<shots/bullet_deck/overclock/bullet_deck_overclock.rules>", @"\bRange\s*=\s*1520\b"),
            ("<shots/bullet_large/bullet_large.rules>", @"\bRange\s*=\s*760\b"),
            ("<shots/bullet_large/overclock/bullet_large_overclock.rules>", @"\bRange\s*=\s*760\b"),
            ("<shots/bullet_med/bullet_med.rules>", @"\bRange\s*=\s*760\b"),
            ("<shots/bullet_railgun/bullet_railgun.rules>", @"\bBaseValue\s*=\s*1200\b"),
            ("<shots/bullet_railgun/overclock/bullet_railgun_overclock.rules>", @"\bBaseValue\s*=\s*1200\b"),
            ("<shots/laser_bolt_small/laser_bolt_small.rules>", @"\bRange\s*=\s*1040\b"),
            ("<shots/laser_bolt_large/laser_bolt_large.rules>", @"\bRange\s*=\s*1040\b"),
            ("<shots/laser_bolt_large/overclock/laser_bolt_large_overclock.rules>", @"\bRange\s*=\s*1040\b"),
            ("<shots/disruptor_bolt/disruptor_bolt.rules>", @"\bRange\s*=\s*720\b"),
            ("<shots/disruptor_bolt/disruptor_bolt_overclock.rules>", @"\bRANGE\s*=\s*920\b"),
            ("<shots/disruptor_bolt/disruptor_bolt.rules>", @"\bIdealRange\s*=\s*\[\s*240\s*,\s*720\s*\]"),
            ("<shots/pd_shot/pd_shot.rules>", @"\bBaseValue\s*=\s*800\b"),
            ("<shots/pd_shot/pd_shot.rules>/OVERCLOCK", @"\bRANGE\s*=\s*600\b"),
            ("<shots/bullet_large/overclock/bullet_large_overclock_shrapnel.rules>/Components/Death", @"\bLifetime\s*=\s*\[\s*2\s*,\s*2\.6\s*\]"),
        })
        {
            string block = BlockFor(rules, path);
            Assert.Matches(pattern, block);
        }

        // Pooled damage (deck cannon overclock, railgun overclock/HitShield) must scale with EffectScale.
        foreach (string path in new[]
        {
            "<shots/bullet_deck/overclock/bullet_deck_overclock.rules>/Components/Hit/HitOperational/HitEffects/0",
            "<shots/bullet_deck/overclock/bullet_deck_overclock.rules>/Components/Hit/PenetratingOperational/HitEffects/0",
            "<shots/bullet_railgun/overclock/bullet_railgun_overclock.rules>/Components/Hit/HitOperational/HitEffects/0",
            "<shots/bullet_railgun/bullet_railgun.rules>/Components/Hit/PenetratingOperational/HitEffects/0",
        })
        {
            string block = BlockFor(rules, path);
            Assert.Contains("Type = Damage", block);
            Assert.Contains("DamagePool = DamagePool", block);
            Assert.Contains("DamagePoolFactor = { BaseValue=1; EffectScaleExponent=1; }", block);
        }

        // Missiles, mines, utility beams and the flak AoE field must stay vanilla.
        foreach (string excluded in new[]
        {
            "<shots/missile_", "<shots/mine/", "<shots/mining_beam_small/", "<shots/tractor_beam/",
            "<shots/manipulator_beam/", "flak_large_overclock_field",
        })
        {
            Assert.DoesNotContain("OverrideIn = \"" + excluded, rules);
        }
    }

    [Fact]
    public void ModRules_CombatBeamsHaveDistanceFalloffAndTenSecondDecay()
    {
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        string[] decayBeams =
        {
            "<shots/ion_beam/ion_beam.rules>",
            "<shots/ion_beam/ion_beam_overclock.rules>/Beam",
            "<shots/laser_bolt_small/overclock/laser_bolt_small_overclock.rules>",
            "<shots/resonance_beam/resonance_beam.rules>",
        };
        foreach (string path in decayBeams)
        {
            string block = BlockFor(rules, path);
            Assert.Matches(@"\bHitEffectsScaleOverRange\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.Matches(@"\bMediaEffectsScaleOverRange\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.Matches(@"\bRampUpTime\s*=\s*" + CombatRules.BeamDecaySeconds.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture) + @"\b", block);
            Assert.Matches(@"\bHitEffectsScaleOverRampUp\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.Matches(@"\bMediaEffectsScaleOverRampUp\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.Matches(@"\bResourceUsageScaleOverRampUp\s*=\s*\[\s*1\s*,\s*1\s*\]", block);
            Assert.Matches(@"\bValueOverRampUp\s*=\s*\[\s*1\s*,\s*1\s*\]", block);
        }

        // Gun-like beam emitters: range x4 + distance falloff, no time decay (burst/shot weapons).
        string[] gunBeams =
        {
            "<shots/flak_large/flak_large.rules>",
            "<shots/flak_large/overclock/flak_large_overclock.rules>/Beam",
            "<shots/chaingun_shot/chaingun_shot.rules>",
            "<shots/chaingun_shot/overclock/chaingun_shot_overclock.rules>/Beam",
        };
        foreach (string path in gunBeams)
        {
            string block = BlockFor(rules, path);
            Assert.Matches(@"\bRange\s*=", block);
            Assert.Matches(@"\bHitEffectsScaleOverRange\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.Matches(@"\bMediaEffectsScaleOverRange\s*=\s*\[\s*1\s*,\s*1%\s*\]", block);
            Assert.DoesNotContain("RampUpTime", block);
        }
        Assert.Matches(@"\bRange\s*=\s*1400\b", BlockFor(rules, "<shots/ion_beam/ion_beam.rules>"));
        Assert.Matches(@"\bBaseValue\s*=\s*1260\b", BlockFor(rules, "<shots/resonance_beam/resonance_beam.rules>"));
        Assert.Matches(@"\bRange\s*=\s*960\b", BlockFor(rules, "<shots/chaingun_shot/chaingun_shot.rules>"));
        Assert.Matches(@"\bRange\s*=\s*600\b", BlockFor(rules, "<shots/flak_large/flak_large.rules>"));
    }

    [Fact]
    public void ModRules_ResonanceBeamHeatStatusesFollowEffectScale()
    {
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        string heat = BlockFor(rules, "<shots/resonance_beam/resonance_beam.rules>/HitOperational/HitEffects/0");
        Assert.Matches(@"\bStatusValue\s*=\s*\{\s*BaseValue\s*=\s*8\s*;\s*EffectScaleExponent\s*=\s*1\s*;\s*\}", heat);
        Assert.Matches(@"\bType\s*=\s*EffectScale\b", heat);
        Assert.Matches(@"\bStatusValuePool\b", heat);
        Assert.Matches(@"\bMaxCost\b", heat);

        Assert.Matches(@"\bMinValue\s*=\s*0\.02\b", heat);

        string overload = BlockFor(rules, "<shots/resonance_beam/resonance_beam.rules>/HitOperational/HitEffects/1");
        int maxIdx = overload.IndexOf("MaxStatusValue", StringComparison.Ordinal);
        Assert.True(maxIdx > 0);
        Assert.Matches(@"\bType\s*=\s*EffectScale\b", overload.Substring(0, maxIdx));
        Assert.Matches(@"\bType\s*=\s*EffectScale\b", overload.Substring(maxIdx));

        string shieldHeat = BlockFor(rules, "<shots/resonance_beam/resonance_beam.rules>/HitShield/HitEffects/1");
        Assert.Matches(@"\bBaseValue\s*=\s*16\.875\b", shieldHeat);
        int svIdx = shieldHeat.IndexOf("StatusValue", StringComparison.Ordinal);
        Assert.True(svIdx >= 0);
        Assert.Matches(@"\bType\s*=\s*EffectScale\b", shieldHeat.Substring(svIdx));
    }

    [Fact]
    public void ModRules_CombatBulletIdsMatchFalloffWhitelist()
    {
        // Every whitelisted bullet ID must belong to a rules file that the mod overrides (range x4).
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        foreach (string id in CombatRules.BulletFalloffIds)
        {
            string filePart = id switch
            {
                "cosmoteer.bullet_deck" => "<shots/bullet_deck/bullet_deck.rules>",
                "cosmoteer.bullet_deck_overclock" => "<shots/bullet_deck/overclock/bullet_deck_overclock.rules>",
                "cosmoteer.bullet_large" => "<shots/bullet_large/bullet_large.rules>",
                "cosmoteer.bullet_large_overclock" => "<shots/bullet_large/overclock/bullet_large_overclock.rules>",
                "cosmoteer.bullet_large_overclock_shrapnel" => "<shots/bullet_large/overclock/bullet_large_overclock_shrapnel.rules>/Components/Death",
                "cosmoteer.bullet_med" => "<shots/bullet_med/bullet_med.rules>",
                "cosmoteer.bullet_railgun" => "<shots/bullet_railgun/bullet_railgun.rules>",
                "cosomoteer.bullet_railgun_overclock" => "<shots/bullet_railgun/overclock/bullet_railgun_overclock.rules>",
                // The fragment inherits Range from bullet_railgun_overclock.rules, so the parent override covers it.
                "cosomoteer.bullet_railgun_overclock_fragment" => "<shots/bullet_railgun/overclock/bullet_railgun_overclock.rules>",
                "cosmoteer.laser_bolt_small" => "<shots/laser_bolt_small/laser_bolt_small.rules>",
                "cosmoteer.laser_bolt_large" => "<shots/laser_bolt_large/laser_bolt_large.rules>",
                "cosmoteer.laser_bolt_large_overclock" => "<shots/laser_bolt_large/overclock/laser_bolt_large_overclock.rules>",
                "cosmoteer.disruptor_bolt" => "<shots/disruptor_bolt/disruptor_bolt.rules>",
                "cosmoteer.disruptor_bolt_overclock" => "<shots/disruptor_bolt/disruptor_bolt_overclock.rules>",
                "cosmoteer.pd_shot" => "<shots/pd_shot/pd_shot.rules>",
                _ => throw new InvalidOperationException("Unmapped whitelist ID: " + id)
            };
            Assert.Contains("OverrideIn = \"" + filePart + "\"", rules);
        }
    }

    [Fact]
    public void ModRules_NoDuplicateOverrideInTargets()
    {
        string rules = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "mod.rules"));
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(rules, "OverrideIn\\s*=\\s*\"([^\"]+)\""))
        {
            string target = match.Groups[1].Value;
            Assert.True(seen.Add(target), "duplicate OverrideIn target in mod.rules: " + target);
        }
    }
}
