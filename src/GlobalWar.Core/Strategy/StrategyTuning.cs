using GlobalWar.Core.World;

namespace GlobalWar.Core.Strategy;

/// <summary>Stage 6b: strategic power of a local player asset used by the O-10 reaction threshold.</summary>
public sealed class PlayerAssetInfo
{
    public WorldVector2 Position { get; init; }
    public float Power { get; init; }
}

/// <summary>
/// Stage 6 balance/tuning stored inside the strategy state (persisted, deterministic, validated).
/// Owner decision O-7: a side capitulates after staying below 40% control for 2 hours (7200 s);
/// mother-ship loss costs 15% control and is not a defeat (Q37).
/// Q177: no sector stays 100% under one faction longer than FullControlResettleTicks (2 hours).
/// Q174.3: a destroyed station is rebuilt by its owner after ~3 hours with better defense.
/// </summary>
public sealed class StrategyTuning
{
    public float CapitulationControlShare { get; set; } = 0.40f;
    public int CapitulationHoldTicks { get; set; } = 7200;
    /// <summary>Stage 6 DoD: capitulation cannot happen before 20% of a 50h campaign (10h = 36000 ticks).</summary>
    public int MinCapitulationTick { get; set; } = 36000;
    public float MotherShipLossPenalty { get; set; } = 0.15f;
    public int FullControlResettleTicks { get; set; } = 7200;
    public float ResettlementMinorShare { get; set; } = 25f;
    public int StationRebuildTicks { get; set; } = 10800;
    public float StationRebuildDefenseBonus { get; set; } = 0.5f;
    /// <summary>Cap for station defense so repeated destruction/rebuild cycles stay siege-able.</summary>
    public float MaxStationDefense { get; set; } = 3f;
    public float StationCaptureHealth { get; set; } = 0.35f;
    public float StationSiegeDamagePerPower { get; set; } = 0.002f;
    public float BattleControlShift { get; set; } = 10f;
    public float PlayerBattleAidControlShift { get; set; } = 8f;
    public float StationCaptureControlShift { get; set; } = 15f;
    public float PirateRaidControlShift { get; set; } = 5f;
    public float OwnerControlThreshold { get; set; } = 60f;
    public float PlayerThreatThresholdPower { get; set; } = 10f;
    public int PlayerThreatCooldownTicks { get; set; } = 1800;

    // 8.1 (schema v6): Core economy tuning. Defaults apply to old v5 saves on deserialization;
    // NormalizeStage8 only repairs non-finite/out-of-range values.
    public float DepositMaxOre { get; set; } = 20000f;
    public float DepositRegenPerTick { get; set; } = 0.2f;
    public int DepositRegenDelayTicks { get; set; } = 600;
    public float RepairSupplyPerTick { get; set; } = 0.01f;
    public float SalvageFraction { get; set; } = 0.4f;
    public float PriceWarModifier { get; set; } = 0.15f;
    public float PricePirateModifier { get; set; } = 0.10f;
    public float PriceDeficitModifier { get; set; } = 0.15f;
    public float PriceSurplusModifier { get; set; } = 0.10f;
    public int PriceEventWindowTicks { get; set; } = 3600;
    public float PriceWarRadiusMeters { get; set; } = 60000f;
    public float PricePirateRadiusMeters { get; set; } = 40000f;
    public float PriceTargetStock { get; set; } = 500f;
    public int ShipyardBuildTicksSmall { get; set; } = 600;
    public int ShipyardBuildTicksMedium { get; set; } = 1800;
    public int ShipyardBuildTicksLarge { get; set; } = 5400;

    // 8.2 (schema v6): production cycle, station loss/insurance, shipyard cap, Q75 price period.
    public float StationDestroyLossFraction { get; set; } = 0.5f;
    public float StationDestroyInsuranceFraction { get; set; } = 0.5f;
    public float StationRebuildReturnFraction { get; set; } = 0.3f;
    public int ShipyardMaxNewShipsPerFaction { get; set; } = 12;
    public int ShipyardOrderIntervalTicks { get; set; } = 60;
    public float FactoryRateFactor { get; set; } = 1.0f;
    public int FactoryPeriodTicks { get; set; } = 5;
    public int PricePeriodTicks { get; set; } = 600;

    // 8.3 (schema v6): convoys 30+ per side, routes/Q81, pirates Q74, patrol reaction, replenishment.
    /// <summary>8.3 replenishment target per living coalition; DoD threshold is 30 (buffer keeps min >= 30).</summary>
    public int ConvoyMinPerFaction { get; set; } = 36;
    public int ConvoyMinMiningPerFaction { get; set; } = 2;
    public int ConvoyMaxOrdersPerFaction { get; set; } = 4;
    public int ConvoyOrderIntervalTicks { get; set; } = 120;
    public int ConvoyOrderTicks { get; set; } = 600;
    public int ConvoyMinTransports { get; set; } = 2;
    public int ConvoyMaxTransports { get; set; } = 4;
    public int ConvoyMinEscorts { get; set; } = 2;
    public int ConvoyMaxEscorts { get; set; } = 4;
    public int ConvoyMaxRouteHops { get; set; } = 2;
    public float RouteThreatRadiusMeters { get; set; } = 25000f;
    public int RouteThreatMemoryTicks { get; set; } = 900;
    public int RouteCheckIntervalTicks { get; set; } = 60;
    public float PirateRegionRadiusMeters { get; set; } = 60000f;
    public float PirateRaidChanceInPirateRegion { get; set; } = 2e-5f;
    public float PirateRaidChanceElsewhere { get; set; } = 1e-6f;
    public float PirateRaidCargoLossFraction { get; set; } = 0.5f;
    public float PirateBattleRobberyChanceWin { get; set; } = 0.6f;
    public float PirateBattleRobberyChanceLose { get; set; } = 0.2f;
    public float ConvoyRaidShipLossChance { get; set; } = 0.25f;
    public float ConvoyDistressRadiusMeters { get; set; } = 60000f;
    public int ConvoyRespondersMax { get; set; } = 2;
    public int ConvoyResponseHoldTicks { get; set; } = 600;
    public float ConvoyFuelPerShipPerTrip { get; set; } = 0.1f;
    public float ConvoySuppliesPerShipPerTrip { get; set; } = 0.1f;

    // 8.4 (schema v6): player trade company wallet, trip expense, SimHarness auto-player and dock radius.
    public int CompanyStartMoney { get; set; } = 100_000;
    public float CompanyTripExpensePerShip { get; set; } = 20f;
    public int CompanyAutoConvoyTarget { get; set; } = 4;
    public int CompanyAutoIntervalTicks { get; set; } = 300;
    public float CompanyDockRadiusMeters { get; set; } = 15_000f;

    // 8.5 (schema v6): station market phases/prices/reputation gate (Q125) and convoy super-engine boost (Q118).
    public int MarketMidPhaseTick { get; set; } = 36000;
    public int MarketLatePhaseTick { get; set; } = 108000;
    public float SuperEngineBasePrice { get; set; } = 25_000f;
    public float SuperEngineSellFraction { get; set; } = 0.5f;
    public float SuperEngineReputationThreshold { get; set; } = 25f;
    public int MarketMaxPurchase { get; set; } = 10;
    public float ConvoySuperEngineSpeedMultiplier { get; set; } = 2.0f;
    public float ConvoySuperEngineSupplyMultiplier { get; set; } = 2.0f;
    public float NpcConvoySuperEngineChanceMid { get; set; } = 0.25f;
    public float NpcConvoySuperEngineChanceLate { get; set; } = 0.5f;

    // 8.6b (schema v6 additive): tunnel gate upkeep/cooldown/limit. Upkeep is paid hourly from both
    // gate stations (half of TunnelUpkeepSuppliesPerHour from each); 0 = free gates.
    public float TunnelUpkeepSuppliesPerHour { get; set; } = 2f;
    public int TunnelActivationCooldownTicks { get; set; } = 900;
    public int TunnelMaxActiveTunnels { get; set; } = 3;

    // 8.7 (schema v6 additive): wreck records - salvage delay/radius, lifetime, cap and the share of
    // a destroyed station's lost stock that lands in its wreck (rest is recorded as Lost immediately).
    public int WreckLifetimeTicks { get; set; } = 7200;
    public int WreckSalvageDelayTicks { get; set; } = 600;
    public float WreckSalvageRadiusMeters { get; set; } = 60_000f;
    public int MaxWrecks { get; set; } = 64;
    public float StationWreckSalvageFraction { get; set; } = 0.25f;

    public const float DefaultStationDefense = 1f;
}
