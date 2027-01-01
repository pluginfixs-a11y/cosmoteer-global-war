using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Simulation;
using GlobalWar.Core.Company;
using GlobalWar.Core.Convoys;
using GlobalWar.Core.Economy;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.Tunnels;
using GlobalWar.Core.World;
using Halfling.Geometry;

namespace GlobalWar;

/// <summary>
/// Orchestrates the stage 5 strategic layer on the main thread: fixed 1 s model ticks on sim time,
/// materialization/dematerialization near the player (30 km enter / 35 km exit, budget 200 real ships),
/// adoption of tagged ships after load, death sync, and the main-thread cached StateJson used by the
/// background save thread. Disabled in multiplayer (stage 13 syncs it via StrategyProtocol).
/// </summary>
internal sealed class StrategyRuntime
{
    public const float StateRetentionMeters = 100_000f;
    // Plan 006 §3.6: if StateJson exceeds 4 MB - lower the limit. Base state JSON is ~1.76 MB,
    // so a 2 MB StateBytes budget keeps the whole StateJson <= ~3.8 MB.
    // Measured on StateBytes.Length: this is a base64 character budget (~1.5 MB of binary bytes);
    // kept as-is (heavy_grid 2220 parts encodes to ~43k chars, far below the cap).
    public const int StateBytesBudgetBytes = 2_000_000;
    private const double PassIntervalSimSeconds = 0.25;
    private const double TransientRetrySimSeconds = 5.0;
    private const string DeadMappingReason = "dead mapping";
    private const string MaterializeCancelledPrefix = "cancelled: ";
    private const string MaterializeCancelledOutOfZone = "cancelled: out of zone";
    private const string MaterializeCancelledRecordGone = "cancelled: record gone";
    private const string MaterializeCancelledPendingBreak = "cancelled: pending break";
    private const int BreakingDematMaxAttempts = StrategyRuntimeRules.BreakingDematMaxAttempts;

    private struct FailedMaterialization
    {
        public double FailedAt;
        public string Reason;
        public bool Permanent;
    }

    /// <summary>H1-M1/H4-B1: an in-flight whole-record materialization split across frames (8 ms budget).</summary>
    /// <summary>h1/drift: in-flight dematerialization split across frames (6 ms budget per frame).</summary>
    private sealed class DematerializeJob
    {
        public StrategyRecordKind Kind;
        public int Id;
        public List<ShipRecord> Ships = new List<ShipRecord>();
        public float MaxR;
        public double Now;
        public int NextIndex;
        public long StartedTs;
        public List<(ShipRecord Record, Ship Ship, string Bytes, int Raw)> Encoded = new List<(ShipRecord, Ship, string, int)>();
    }

    private sealed class MaterializeJob
    {
        public StrategyRecordKind Kind;
        public int Id;
        public List<ShipRecord> Ships = new List<ShipRecord>();
        public FleetRecord? Fleet;
        public ConvoyRecord? Convoy;
        public WorldVector2 BasePos;
        public float MaxR;
        public int NextIndex;
        public int Restored;
        public long StartedTs;
        public int Processed;
        public bool Spanned;
        public List<(ShipRecord Record, Ship Ship, bool Blueprint)> Spawned = new List<(ShipRecord, Ship, bool)>();
    }

    /// <summary>Reverse link from a live materialized ship to its strategic record and owning unit.</summary>
    private sealed class LiveRecordBinding
    {
        public int ShipRecordId;
        public ShipRecord? Record;
        public FleetRecord? Fleet;
        public ConvoyRecord? Convoy;
        public bool IsLead;
        public string? MaterializedUnitKey;
    }

    private readonly List<string> _materializedKeys = new List<string>();

    private readonly Dictionary<int, Ship> _shipsByRecordId = new Dictionary<int, Ship>();
    private readonly Dictionary<int, LiveRecordBinding> _bindings = new Dictionary<int, LiveRecordBinding>();
    private readonly Dictionary<long, double> _failedDematerializations = new Dictionary<long, double>();
    private readonly Dictionary<long, int> _dematFailureCounts = new Dictionary<long, int>();
    private float _lastMaxR;
    private readonly List<WorldVector2> _anchors = new List<WorldVector2>();
    private readonly Dictionary<long, FailedMaterialization> _failedMaterializations = new Dictionary<long, FailedMaterialization>();
    private readonly RealBattleTracker _battles = new RealBattleTracker();
    private readonly WreckRuntime _wreckRuntime = new WreckRuntime();
    private readonly StationLodRuntime _stationLod = new StationLodRuntime();
    private readonly Dictionary<long, string> _commandTargets = new Dictionary<long, string>();
    /// <summary>7.7-prep (review): per-unit partial command progress (cache key, next ship index).</summary>
    private readonly Dictionary<long, (string CacheKey, int NextShipIndex)> _commandProgress = new();
    /// <summary>7.7-prep (03-B2): round-robin start index over pinned units under command budget pressure.</summary>
    private int _commandCursor;
    /// <summary>7.7-prep (03-B7): last candidate attempted by DematerializeMixedRecords for failure backoff.</summary>
    private long _lastMixedDematKey;
    private readonly HashSet<long> _runPassBreakingScratch = new HashSet<long>();
    private readonly HashSet<string> _brokenPairsScratch = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _silentPairsScratch = new HashSet<string>(StringComparer.Ordinal);
    private MaterializeJob? _matJob;
    private DematerializeJob? _dematJob;
    private StrategyTickContext? _ctx;
    private WorldVector2? _observerAnchorDeband;
    private int _roundtripCheckedCount;
    private int _roundtripErrorCount;
    private int _roundtripOkLogs;
    private long _liveRevision;
    private readonly object _saveLock = new object();
    private System.Threading.Tasks.Task<string>? _saveTask;
    private string _cachedStateJson = "";
    private GameRoot? _gameRef;
    private bool _initialized;
    private bool _disabledLogged;
    private bool _skipLogged;
    private bool _mpContractLogged;
    private bool _blueprintsChecked;
    private bool _roundtripChecked;
    private long _lastLoggedEventId;
    private bool _forceFirstPass = true;
    private double _lastTickTime = -1.0;
    private double _tickAccumulator;
    private double _lastPassSimTime = -1.0;
    private double _lastPruneSimTime = -1.0;
    private int _tickLogs;
    private readonly List<double> _updateMsWindow = new List<double>();
    // 7.7 G2 battle probe: completed-count at BeginBattle; once the probe finishes (resolved/closed/
    // timeout/cancel) the same battle must not silently re-arm a new probe every frame.
    private int _battleProbeBaseline = -1;
    private bool _battleProbeLatched;
    // 8.2: economy money flow baselines for the Main player (coalition A), reset on Bind/load.
    private float _moneyBaselineRevenue;
    private float _moneyBaselineCost;
    private float _moneyBaselineSpend;
    // 8.4: company wallet baseline for the Main player (settled once per Update after the tick loop).
    private int _companyMoneyBaseline;

    public string CachedStateJson => _cachedStateJson;

    /// <summary>H4-M4: increments whenever the runtime mutates strategy state (positions, summaries, membership).</summary>
    public long LiveRevision => _liveRevision;

    public IReadOnlyDictionary<int, Ship> MaterializedShips => _shipsByRecordId;

    /// <summary>8.2: resets money flow baselines on bind/load so past trade never pays out retroactively.</summary>
    private void ResetMoneyBaselines(GlobalWarSaveState? state)
    {
        EconomyState? economy = state?.Strategy?.Economy;
        int faction = StrategyFactions.CoalitionA;
        float rev = 0f, cost = 0f, spend = 0f;
        if (economy != null)
        {
            economy.TradeRevenue?.TryGetValue(faction, out rev);
            economy.TradeCost?.TryGetValue(faction, out cost);
            economy.ShipyardSpend?.TryGetValue(faction, out spend);
        }
        _moneyBaselineRevenue = float.IsFinite(rev) ? rev : 0f;
        _moneyBaselineCost = float.IsFinite(cost) ? cost : 0f;
        _moneyBaselineSpend = float.IsFinite(spend) ? spend : 0f;
        // iceman-05 minor: company settlement baseline belongs to the same bind/load reset so a
        // stale baseline from a previous save can never leak into the first settlement.
        CompanyState? company = state?.Strategy?.Company;
        _companyMoneyBaseline = company != null ? Math.Max(0, company.Money) : 0;
    }

    /// <summary>
    /// 8.2: in Main mode trade revenue/expenses of coalition A are applied to PlayerState.Money (the
    /// manager mirrors it into Profile.Money on the next frame). Observer/DevShow are never touched.
    /// </summary>
    private void ApplyPlayerMoneyFromEconomy(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || state == null || state.PlayMode != GlobalWarPlayMode.Main) return;
        // 8.3 (old-seam bughunt): clamp PlayerState.Money BEFORE the early returns below, so a negative
        // vanilla balance is repaired even when there are no pending NPC deltas this frame.
        PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
        if (ps.Money < 0)
        {
            ps.Money = 0;
            _liveRevision++;
        }
        state.Profile.Money = ps.Money;
        EconomyState? economy = state.Strategy?.Economy;
        if (economy == null) return;
        int faction = StrategyFactions.CoalitionA;
        float rev = 0f, cost = 0f, spend = 0f;
        economy.TradeRevenue?.TryGetValue(faction, out rev);
        economy.TradeCost?.TryGetValue(faction, out cost);
        economy.ShipyardSpend?.TryGetValue(faction, out spend);
        if (!float.IsFinite(rev)) rev = _moneyBaselineRevenue;
        if (!float.IsFinite(cost)) cost = _moneyBaselineCost;
        if (!float.IsFinite(spend)) spend = _moneyBaselineSpend;
        float pendingRev = rev - _moneyBaselineRevenue;
        float pendingCost = cost - _moneyBaselineCost;
        float pendingSpend = spend - _moneyBaselineSpend;
        if (pendingRev == 0f && pendingCost == 0f && pendingSpend == 0f) return;
        // Only whole units are applied; fractional remainders stay pending in the baseline so
        // sub-unit trade flows are not lost to rounding on every frame.
        // 8.3 (old-seam bughunt): whole part without rounding up, and the baseline advances only by
        // the delta actually applied (cap/zero clamp no longer silently eats pending money).
        // 8.3 (post bughunt): flows can also move backwards (Q81 abort refunds TripCost from TradeCost),
        // so a negative delta is settled symmetrically as income and never suppresses future expenses.
        float applyRev = pendingRev >= 1f ? MathF.Floor(pendingRev) : 0f;
        float applyCost = pendingCost >= 1f ? MathF.Floor(pendingCost) : 0f;
        float applySpend = pendingSpend >= 1f ? MathF.Floor(pendingSpend) : 0f;
        float refundCost = pendingCost <= -1f ? MathF.Floor(-pendingCost) : 0f;
        if (pendingRev < 0f && rev >= 0f) _moneyBaselineRevenue = rev;
        if (pendingSpend < 0f && spend >= 0f) _moneyBaselineSpend = spend;
        if (applyRev <= 0f && applyCost <= 0f && applySpend <= 0f && refundCost <= 0f) return;
        int money = ps.Money;
        if (applyRev > 0f)
        {
            int next = PlayerMoneyRules.ApplyIncome(money, applyRev);
            if (next > money) _moneyBaselineRevenue += next - money;
            money = next;
        }
        if (refundCost > 0f)
        {
            int next = PlayerMoneyRules.ApplyIncome(money, refundCost);
            if (next > money) _moneyBaselineCost -= next - money;
            money = next;
        }
        if (applyCost > 0f)
        {
            int next = PlayerMoneyRules.ApplyExpense(money, applyCost);
            if (next < money) _moneyBaselineCost += money - next;
            money = next;
        }
        if (applySpend > 0f)
        {
            int next = PlayerMoneyRules.ApplyExpense(money, applySpend);
            if (next < money) _moneyBaselineSpend += money - next;
            money = next;
        }
        int appliedMoney = Math.Max(0, money);
        if (appliedMoney != ps.Money)
        {
            ps.Money = appliedMoney;
            // iceman-05 major: economy trade flows mutated the wallet outside the company bridge;
            // bump the live revision so the integrity-hash cache and save header see it.
            _liveRevision++;
        }
        state.Profile.Money = ps.Money;
    }

    /// <summary>
    /// 8.4: before the tick loop - non-Main keeps Company.Money = 0; Main adopts PlayerState.Money
    /// into the company wallet (source of truth) and stores the settlement baseline.
    /// </summary>
    private void AdoptCompanyMoneyBeforeTick(GameRoot game, GlobalWarSaveState state, StrategyState strategy)
    {
        CompanyState? company = strategy.Company;
        if (company == null)
        {
            _companyMoneyBaseline = 0;
            return;
        }
        if (state.PlayMode != GlobalWarPlayMode.Main)
        {
            company.Money = 0;
            _companyMoneyBaseline = 0;
            return;
        }
        PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
        company.Money = CompanyMoneyRules.AdoptFromPlayer(company.Money, ps.Money);
        _companyMoneyBaseline = company.Money;
    }

    /// <summary>
    /// 8.4: after the tick loop and the NPC money hook - applies the company wallet delta once
    /// (relative to the baseline) to PlayerState.Money, keeps Company/Profile in sync and bumps the
    /// live revision so the integrity-hash cache and save header see the change.
    /// </summary>
    private void ApplyCompanyMoneyToPlayer(GameRoot game, GlobalWarSaveState state, StrategyState strategy)
    {
        if (state.PlayMode != GlobalWarPlayMode.Main) return;
        CompanyState? company = strategy.Company;
        if (company == null) return;
        if (company.Money == _companyMoneyBaseline) return;
        PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
        int newPlayer = CompanyMoneyRules.SettleCompanyToPlayer(ps.Money, _companyMoneyBaseline, company.Money, out int newCompany);
        ps.Money = newPlayer;
        company.Money = newCompany;
        state.Profile.Money = ps.Money;
        _companyMoneyBaseline = newCompany;
        _liveRevision++;
    }

    /// <summary>
    /// 8.4: minimal company command adapter (assemble | sell | buy | status | market | buy-engine |
    /// sell-engine) used by future UI 9/12. Main + single-player only; runs on the main thread and
    /// applies the wallet delta to PlayerState.Money immediately (commands may run outside Update).
    /// </summary>
    public CompanyCommandResult TryExecuteCompanyCommand(GameRoot? game, GlobalWarSaveState? state, CompanyCommand? cmd)
    {
        var result = new CompanyCommandResult();
        if (game == null || state?.Strategy == null || state.World == null || cmd == null)
        {
            result.Error = CompanyCommandRunner.ErrNotMain;
            return result;
        }
        if (state.PlayMode != GlobalWarPlayMode.Main || (game.NetManager != null && game.NetManager.IsMultiplayer))
        {
            result.Ok = false;
            result.Error = CompanyCommandRunner.ErrNotMain;
            ModEntry.Log("COMPANY op=" + (cmd.Op ?? "") + " ok=false err=not-main");
            return result;
        }
        CompanyState? company = state.Strategy.Company;
        if (company == null)
        {
            result.Ok = false;
            result.Error = CompanyCommandRunner.ErrNotMain;
            return result;
        }
        // BH-03: resolve PlayerState BEFORE executing the command, so a failing game-side lookup never
        // leaves Core state mutated with the wallet delta unapplied (no free goods, no stale baseline).
        PlayerState ps;
        try
        {
            ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT company command player state error: " + ex.GetType().Name + ": " + ex.Message);
            result.Ok = false;
            result.Error = CompanyCommandRunner.ErrNotMain;
            return result;
        }
        int before = company.Money;
        result = CompanyCommandRunner.Execute(state.Strategy, state.World, cmd, state.Strategy.Tick, state.Strategy.Tuning ?? new StrategyTuning());
        int after = company.Money;
        if (result.Ok && after != before)
        {
            CompanyMoneyRules.CommandResult(ps.Money, before, after, out int newPlayer, out int newCompany);
            ps.Money = newPlayer;
            company.Money = newCompany;
            state.Profile.Money = ps.Money;
            _companyMoneyBaseline = newCompany;
            _liveRevision++;
        }
        else if (result.Ok && IsMutatingCompanyOp(cmd.Op))
        {
            // iceman-04: a successful mutating op with a zero wallet delta (e.g. sell-engine at
            // SuperEngineSellFraction=0) must still invalidate the integrity-hash/save-header cache.
            _liveRevision++;
        }
        ModEntry.Log("COMPANY op=" + (cmd.Op ?? "") + " ok=" + (result.Ok ? "true" : "false")
            + " err=" + (result.Error ?? "")
            + " convoy=" + result.ConvoyId.ToString(CultureInfo.InvariantCulture)
            + " amount=" + result.Amount.ToString("0.###", CultureInfo.InvariantCulture)
            + " money=" + company.Money.ToString(CultureInfo.InvariantCulture));
        // 8.5 (G5/F7): the 8.4 "COMPANY op=" line stays untouched; market prints its offer summary separately.
        if (result.Ok && string.Equals((cmd.Op ?? "").Trim(), "market", StringComparison.OrdinalIgnoreCase))
        {
            ModEntry.Log("COMPANY market " + (result.Summary ?? ""));
        }
        return result;
    }

    private static bool IsMutatingCompanyOp(string? op)
    {
        switch ((op ?? "").Trim().ToLowerInvariant())
        {
            case "assemble":
            case "sell":
            case "buy":
            case "buy-engine":
            case "sell-engine":
                return true;
            default:
                return false;
        }
    }

    public void Bind(GlobalWarSaveState state)
    {
        // h1: finish (or roll back) in-flight jobs before dropping runtime state so no spawned ship
        // is left behind without bindings/IsPinned.
        if (_gameRef != null && state?.Strategy != null)
        {
            FlushJobs(_gameRef, state.Strategy);
        }
        ResetRuntimeState(state);
        ResetMoneyBaselines(state);
        RebuildCache(state);
    }

    private void ResetRuntimeState(GlobalWarSaveState? state = null)
    {
        _stationLod.Reset(state);
        _wreckRuntime.Reset();
        _shipsByRecordId.Clear();
        _bindings.Clear();
        _failedMaterializations.Clear();
        _failedDematerializations.Clear();
        _dematFailureCounts.Clear();
        _battles.Reset();
        _battleProbeBaseline = -1;
        _battleProbeLatched = false;
        _commandTargets.Clear();
        _commandProgress.Clear();
        _commandCursor = 0;
        _lastMixedDematKey = 0;
        _runPassBreakingScratch.Clear();
        _brokenPairsScratch.Clear();
        _matJob = null;
        _dematJob = null;
        lock (_saveLock)
        {
            _saveTask = null;
        }
        _anchors.Clear();
        _ctx = null;
        _observerAnchorDeband = null;
        _tickAccumulator = 0.0;
        _lastTickTime = -1.0;
        _lastPassSimTime = -1.0;
        _lastPruneSimTime = -1.0;
        _forceFirstPass = true;
        _tickLogs = 0;
        _updateMsWindow.Clear();
        _lastLoggedEventId = 0;
        _roundtripChecked = false;
        _roundtripCheckedCount = 0;
        _roundtripErrorCount = 0;
        _roundtripOkLogs = 0;
        _liveRevision++;
        _initialized = false;
    }

    /// <summary>
    /// 8.4: adopts the player's money into the company wallet on start (Main, single-player);
    /// non-Main keeps Company.Money = 0. Resets the settlement baseline.
    /// </summary>
    private void AdoptCompanyMoneyOnStart(GameRoot game, GlobalWarSaveState state)
    {
        CompanyState? company = state?.Strategy?.Company;
        if (company == null)
        {
            _companyMoneyBaseline = 0;
            return;
        }
        bool main = state!.PlayMode == GlobalWarPlayMode.Main && (game == null || game.NetManager == null || !game.NetManager.IsMultiplayer);
        if (!main)
        {
            company.Money = 0;
        }
        else if (game != null && game.Sim != null)
        {
            try
            {
                PlayerState ps = game.GetPlayerState(game.LocalPlayerIndex, deterministic: true);
                company.Money = CompanyMoneyRules.AdoptFromPlayer(company.Money, ps.Money);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT company money adopt error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        _companyMoneyBaseline = company.Money;
    }

    public void OnGameStarting(GameRoot game, GlobalWarSaveState state, bool loaded)
    {
        _gameRef = game;
        // iceman-05: live station health/position sync mutates saved strategy state; bump the hash-cache key.
        _stationLod.OnRecordMutated = () => _liveRevision++;
        ResetRuntimeState(state);
        ResetMoneyBaselines(state);
        AdoptCompanyMoneyOnStart(game, state);
        // Events already present in a loaded state were logged before the save; only log new ones.
        if (state.Strategy != null)
        {
            for (int i = 0; i < state.Strategy.Events.Count; i++)
            {
                if (state.Strategy.Events[i].Id > _lastLoggedEventId)
                {
                    _lastLoggedEventId = state.Strategy.Events[i].Id;
                }
            }
        }
        _initialized = true;
        if (state.Strategy == null || state.World == null || game == null || game.Sim == null)
        {
            RebuildCache(state);
            return;
        }
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            LogDisabledOnce();
            if (!_mpContractLogged)
            {
                _mpContractLogged = true;
                ModEntry.Log("STRAT mp contract only");
            }
            RebuildCache(state);
            return;
        }
        if (!state.WorldSpawned)
        {
            if (!_skipLogged)
            {
                _skipLogged = true;
                ModEntry.Log("STRAT skipped reason=no-world");
            }
            RebuildCache(state);
            return;
        }
        if (!_blueprintsChecked)
        {
            _blueprintsChecked = true;
            (int ok, int missing) = StrategyAdapter.VerifyBlueprints();
            ModEntry.Log("STRAT blueprints ok=" + ok.ToString(CultureInfo.InvariantCulture) + " missing=" + missing.ToString(CultureInfo.InvariantCulture));
            (int stationOk, int stationMissing, bool stationAiOk) = StrategyAdapter.VerifyStationBlueprints();
            ModEntry.Log("STRAT station blueprints ok=" + stationOk.ToString(CultureInfo.InvariantCulture)
                + " missing=" + stationMissing.ToString(CultureInfo.InvariantCulture)
                + " ai=" + (stationAiOk ? "1/1" : "0/1"));
            bool fleetAiOk = StrategyAdapter.VerifyFleetAi();
            ModEntry.Log("STRAT fleet ai " + (fleetAiOk ? "ok=Normal" : "missing=Normal"));
        }
        // Adopt tagged ships whenever they are already present in the sim (load, world re-entry,
        // or runtime recreation without the loaded flag); AdoptExisting is idempotent via tags.
        float maxR = state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction;
        if (loaded || SimHasStrategyTags(game))
        {
            AdoptExisting(game, state.Strategy, maxR);
        }
        _stationLod.OnStarting(game, state, maxR);
        RebuildCache(state);
    }

    public void Update(GameRoot game, GlobalWarSaveState state)
    {
        if (game == null || game.Sim == null || state.Strategy == null || state.World == null)
        {
            return;
        }
        _gameRef = game;
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            LogDisabledOnce();
            return;
        }
        if (!_initialized)
        {
            OnGameStarting(game, state, loaded: true);
        }
        if (!state.WorldSpawned || !_initialized)
        {
            return;
        }
        long updateStartTs = System.Diagnostics.Stopwatch.GetTimestamp();
        CollectAnchors(game, state);
        StrategyState strategy = state.Strategy;
        // 8.4: PlayerState.Money is the source of truth (all company commands/tick write to it too):
        // adopt external vanilla changes before the tick loop and remember the settlement baseline.
        AdoptCompanyMoneyBeforeTick(game, state, strategy);
        double now = game.Sim.LogicalTime.Seconds;
        if (_lastTickTime < 0 || now < _lastTickTime)
        {
            _lastTickTime = now;
            _lastPassSimTime = -1.0;
            _lastPruneSimTime = -1.0;
            _tickAccumulator = 0.0;
            // Failed keys store absolute sim times: after a time rewind they would block retries
            // until the clock catches up, so drop them (new game/load clears them there too).
            _failedMaterializations.Clear();
            _failedDematerializations.Clear();
            _dematFailureCounts.Clear();
            _stationLod.ClearFailures();
            _wreckRuntime.Reset();
            // Bugfix (iceman-08 minor): a time rewind must not keep in-flight jobs or stale command
            // targets from the old timeline: roll back a partial materialization and drop the demat job.
            if (_matJob != null)
            {
                try { RollbackMaterializeJob(game, _matJob); }
                catch (Exception ex) { ModEntry.LogOnce("STRAT rewind rollback error: " + ex.GetType().Name + ": " + ex.Message); }
                _matJob = null;
            }
            _dematJob = null;
            _commandTargets.Clear();
            _commandProgress.Clear();
            _updateMsWindow.Clear();
        }
        double dt = Math.Min(Math.Max(0.0, now - _lastTickTime), 60.0);
        _lastTickTime = now;
        _tickAccumulator += dt;
        // Live materialized ships drift independently of the strategic record: sync positions every
        // frame so planner/prune/retention and autopilot contacts see current fleet positions.
        // i5: LiveRevision only advances when a materialized record actually moved, so the
        // IntegrityHash cache stays valid while fleets sit still.
        float liveMaxR = state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction;
        _lastMaxR = liveMaxR;
        SyncLivePositions(liveMaxR);
        _stationLod.SyncLive(game, state, strategy, liveMaxR);
        _stationLod.UpdateJobs(game, strategy, now, _anchors);
        _wreckRuntime.Tick(game, strategy, now);
        int ticks = 0;
        StrategyTickContext ctx = EnsureContext(state);
        while (_tickAccumulator >= 1.0 && ticks < 60)
        {
            _tickAccumulator -= 1.0;
            FillPlayerAssets(game, strategy, ctx);
            StrategySim.Tick(strategy, ctx);
            // 7.6: pending pairs whose zone break completed this tick close their tracked real battle
            // silently (the abstract layer resolves the contact after the transition cooldown).
            if (ctx.BrokenPendingScratch.Count > 0)
            {
                for (int b = 0; b < ctx.BrokenPendingScratch.Count; b++)
                {
                    string brokenPair = ctx.BrokenPendingScratch[b];
                    if (_brokenPairsScratch.Add(brokenPair))
                    {
                        ModEntry.Log("STRAT pending break pair=" + brokenPair + " reason=out-of-zone");
                    }
                }
            }
            ticks++;
        }
        if (ticks > 0)
        {
            float maxR = state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction;
            RefreshLiveSummaries(maxR);
            _liveRevision++;
            ApplyPlayerMoneyFromEconomy(game, state);
            ApplyCompanyMoneyToPlayer(game, state, strategy);
        }
        else if (state.PlayMode != GlobalWarPlayMode.Main && strategy.Company != null && strategy.Company.Money != 0)
        {
            strategy.Company.Money = 0;
        }
        if (_tickAccumulator > 60.0)
        {
            _tickAccumulator = 0.0;
        }
        SyncRegistry(game, state, strategy);
        if (_matJob != null)
        {
            StrategyRecordKind jobKind = _matJob.Kind;
            int jobId = _matJob.Id;
            bool jobDone;
            string jobFail = "";
            bool jobInProgress = false;
            try
            {
                jobDone = AdvanceMaterializeJob(game, strategy, StrategyRuntimeRules.MaterializationFrameBudgetMs, out jobFail, out jobInProgress);
            }
            catch (Exception ex)
            {
                // T30: a broken record/ship must not leave a half-built job stuck in _matJob forever.
                jobFail = ex.GetType().Name + ": " + ex.Message;
                try
                {
                    if (_matJob != null)
                    {
                        RollbackMaterializeJob(game, _matJob);
                        _matJob = null;
                    }
                }
                catch (Exception rollbackEx)
                {
                    _matJob = null;
                    ModEntry.LogOnce("STRAT job error rollback record=" + RecordIdText(jobKind, jobId) + ": " + rollbackEx.GetType().Name + ": " + rollbackEx.Message);
                }
                jobDone = false;
                jobInProgress = false;
                ModEntry.LogOnce("STRAT job error record=" + RecordIdText(jobKind, jobId) + ": " + jobFail);
            }
            if (jobDone)
            {
                _liveRevision++;
            }
            else if (!jobInProgress)
            {
                HandleMaterializeFailure(strategy, jobKind, jobId, jobFail, now);
            }
        }
        if (_dematJob != null)
        {
            StrategyRecordKind dematJobKind = _dematJob.Kind;
            int dematJobId = _dematJob.Id;
            bool dematDone = false;
            try
            {
                dematDone = AdvanceDematerializeJob(game, strategy, StrategyRuntimeRules.DematerializationFrameBudgetMs, out _);
            }
            catch (Exception ex)
            {
                // 7.6/iceman: a throwing commit must not leave _dematJob stuck forever.
                _dematJob = null;
                ModEntry.LogOnce("STRAT demat error record=" + RecordIdText(dematJobKind, dematJobId) + ": " + ex.GetType().Name + ": " + ex.Message);
                RecordDematerializeFailure(game, strategy, dematJobKind, dematJobId, now);
            }
            if (dematDone)
            {
                _liveRevision++;
            }
        }
        // Pass scheduling uses logical time so pause freezes materialization passes; at x2/x4 the
        // interval is still 0.25 sim-seconds but at most one pass runs per frame.
        if (_forceFirstPass || _lastPassSimTime < 0 || now - _lastPassSimTime >= PassIntervalSimSeconds)
        {
            _lastPassSimTime = now;
            _forceFirstPass = false;
            RunPass(game, state, strategy, now);
        }
        // 7.7-prep (02-B4): sample the WHOLE StrategyRuntime.Update on every initialized Update
        // frame (ticks + passes + jobs), not only on frames that ran a Core tick; the periodic log
        // cadence stays tied to strategy ticks.
        double updateMs = (System.Diagnostics.Stopwatch.GetTimestamp() - updateStartTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (!game.Sim.IsPaused.Displayed && _updateMsWindow.Count < 4096)
        {
            _updateMsWindow.Add(updateMs);
        }
        if (ticks > 0)
        {
            LogTick(strategy, updateMs);
        }
        // Cache rebuild (~40 ms) happens on the main thread right before a save (TrySaveAsAsync prefix),
        // not every tick, so hot paths never hitch.
    }

    public void RebuildCache(GlobalWarSaveState state)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        string serialized;
        try
        {
            // Live (pinned) ships carry no StateBytes while materialized: refresh their summaries so the
            // saved StateJson never keeps stale HP/crew/cargo from the moment of materialization.
            float maxR = state.World != null ? state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction : 0f;
            RefreshLiveSummaries(maxR);
            _stationLod.RefreshSummaries(_gameRef?.Sim, maxR);
            serialized = GlobalWarStateCodec.Serialize(state);
        }
        catch (Exception ex)
        {
            // Fail loudly, but keep the last valid snapshot in memory: a background save started after
            // this failure must not silently write an empty StateJson over the player's save.
            ModEntry.Log("STRAT cache error: " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
        lock (_saveLock)
        {
            _cachedStateJson = serialized;
        }
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ModEntry.Log("STRAT cache bytes=" + _cachedStateJson.Length.ToString(CultureInfo.InvariantCulture)
            + " ms=" + ms.ToString("0.00", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// H4-M4: non-blocking save preparation on the main thread. Finishes runtime jobs and boost
    /// snapshots, refreshes live summaries, clones the strategy state and starts background
    /// serialization; WriteTo (background thread) waits for the task and rethrows on failure.
    /// </summary>
    public void PrepareSaveAsync(GameRoot? game, GlobalWarSaveState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        game ??= _gameRef;
        if (state.Strategy != null)
        {
            FlushJobs(game, state.Strategy);
        }
        PrepareBoostSnapshotsForSave(game);
        float maxR = state.World != null ? state.World.RadiusMeters * StrategyInitializer.MaxPositionFraction : 0f;
        // iceman-01 major: a station ship that died this frame must be marked destroyed before the save
        // clone is taken (RefreshSummaries alone silently skips dead/junk ships and would save it alive).
        if (game != null && state.Strategy != null && state.World != null)
        {
            try
            {
                _stationLod.SyncLive(game, state, state.Strategy, maxR);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT save sync error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        RefreshLiveSummaries(maxR);
        _stationLod.RefreshSummaries(game?.Sim, maxR);
        var profile = state.Profile;
        var clone = new GlobalWarSaveState
        {
            SchemaVersion = GlobalWarStateCodec.CurrentSchemaVersion,
            Seed = state.Seed,
            Difficulty = state.Difficulty,
            WorldRadiusMeters = state.WorldRadiusMeters,
            PlayMode = state.PlayMode,
            World = state.World,
            WorldSpawned = state.WorldSpawned,
            Profile = profile == null ? new GlobalWarProfile() : new GlobalWarProfile
            {
                Owner = profile.Owner,
                Money = profile.Money,
                Reputation = profile.Reputation,
                ShipSlots = profile.ShipSlots,
                FleetSlots = profile.FleetSlots
            },
            Strategy = state.Strategy == null ? null : state.Strategy.CloneForSave()
        };
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var task = System.Threading.Tasks.Task.Run(() =>
        {
            string json = GlobalWarStateCodec.Serialize(clone);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT save bg bytes=" + json.Length.ToString(CultureInfo.InvariantCulture)
                + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
            return json;
        });
        lock (_saveLock)
        {
            _saveTask = task;
        }
    }

    /// <summary>H4-M4: called from the background save thread; waits for the background serialization.</summary>
    public string EnsureSaveJson()
    {
        System.Threading.Tasks.Task<string>? task;
        lock (_saveLock)
        {
            task = _saveTask;
            _saveTask = null;
        }
        if (task == null)
        {
            lock (_saveLock)
            {
                if (string.IsNullOrEmpty(_cachedStateJson))
                {
                    throw new InvalidOperationException("No prepared strategy save cache");
                }
                return _cachedStateJson;
            }
        }
        try
        {
            string json = task.GetAwaiter().GetResult();
            lock (_saveLock)
            {
                _cachedStateJson = json;
            }
            return json;
        }
        catch (Exception ex)
        {
            ModEntry.Log("STRAT cache fail (save aborted): " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    /// <summary>T31: called when save preparation fails so a later direct SaveTo cannot reuse the stale snapshot.</summary>
    public void InvalidateSaveCache()
    {
        lock (_saveLock)
        {
            _saveTask = null;
            _cachedStateJson = "";
        }
    }

    /// <summary>H6-3: boost is never serialized; cancel active boosts (restoring shields) before save.</summary>
    private void PrepareBoostSnapshotsForSave(GameRoot? game)
    {
        if (game == null || game.Sim == null)
        {
            return;
        }
        if (game.NetManager != null && game.NetManager.IsMultiplayer)
        {
            // T31: cancelling boosts locally in MP without an MPInput desyncs phases between peers (G1);
            // full MP boost sync is stage 13, so MP saves leave boost state untouched.
            ModEntry.LogOnce("STRAT save: boost snapshots skipped reason=multiplayer");
            return;
        }
        double now = game.Sim.LogicalTime.Seconds;
        // H6-3 review: every live ship in the sim, including the player's own ship (not in the
        // strategic registry), must drop its boost before the vanilla save serializes shield storage.
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship != null && !ship.IsDisposed && ship.ExistsInSim(game.Sim) && !IsJunkShip(ship))
                {
                    BoostManager.PrepareForSnapshot(ship, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost snapshot error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>Re-reads live ship state into ShipRecord summaries (used before serializing StateJson).</summary>
    private void RefreshLiveSummaries(float maxR)
    {
        if (_bindings.Count == 0 || _gameRef == null || _gameRef.Sim == null || maxR <= 0f)
        {
            return;
        }
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding binding = kv.Value;
            if (binding.Record == null)
            {
                continue;
            }
            if (!_shipsByRecordId.TryGetValue(kv.Key, out Ship? ship) || ship == null)
            {
                continue;
            }
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(_gameRef.Sim) || IsJunkShip(ship))
                {
                    continue;
                }
                StrategyAdapter.CaptureSummary(ship, binding.Record, captureCargo: binding.Convoy == null);
                // CaptureSummary writes the raw ship position: the save validator requires positions
                // within 0.9R while the world wall is 1.0R, so clamp like SyncLivePositions does.
                binding.Record.Position = StrategyInitializer.ClampToDisk(binding.Record.Position, maxR);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT summary error ship=" + kv.Key.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private void LogDisabledOnce()
    {
        if (!_disabledLogged)
        {
            _disabledLogged = true;
            ModEntry.Log("STRAT disabled reason=multiplayer");
        }
    }

    private void LogTick(StrategyState strategy, double updateMs)
    {
        _tickLogs++;
        if (_tickLogs <= 10 || _tickLogs % 30 == 0)
        {
            PerfMetrics metrics = PerfMetrics.Compute(_updateMsWindow);
            ModEntry.Log("STRAT tick t=" + strategy.Tick.ToString(CultureInfo.InvariantCulture)
                + " fleets=" + strategy.Fleets.Count.ToString(CultureInfo.InvariantCulture)
                + " convoys=" + strategy.Convoys.Count.ToString(CultureInfo.InvariantCulture)
                + " events=" + strategy.Events.Count.ToString(CultureInfo.InvariantCulture)
                + " ms=" + updateMs.ToString("0.###", CultureInfo.InvariantCulture)
                + " msAvg=" + metrics.FrameMsAvg.ToString("0.###", CultureInfo.InvariantCulture)
                + " msP99=" + metrics.FrameMsP99.ToString("0.###", CultureInfo.InvariantCulture));
            _updateMsWindow.Clear();
        }
        if (strategy.LastEventId <= _lastLoggedEventId)
        {
            return;
        }
        for (int i = 0; i < strategy.Events.Count; i++)
        {
            StrategyEvent ev = strategy.Events[i];
            if (ev.Id > _lastLoggedEventId)
            {
                _lastLoggedEventId = ev.Id;
                ModEntry.Log("STRAT event kind=" + ev.Kind + " tick=" + ev.Tick.ToString(CultureInfo.InvariantCulture) + " " + ev.Summary);
            }
        }
    }

    private StrategyTickContext EnsureContext(GlobalWarSaveState state)
    {
        if (_ctx == null || !ReferenceEquals(_ctx.World, state.World))
        {
            _ctx = new StrategyTickContext { World = state.World!, PlayerAnchors = _anchors };
        }
        // 8.4: the player company economy only runs in Main mode (Observer/DevShow keep it zero).
        _ctx.CompanyActive = state.PlayMode == GlobalWarPlayMode.Main;
        return _ctx;
    }

    /// <summary>
    /// H2-M1/H1-n2: fills ctx.PlayerAssets from live local player ships so the O-10 player threat
    /// reaction sees real fleets. A tagged ship uses its strategic record power; an untagged ship
    /// gets a class estimate from its part count (Small &lt;300, Medium &lt;800, Large otherwise).
    /// </summary>
    private void FillPlayerAssets(GameRoot game, StrategyState strategy, StrategyTickContext ctx)
    {
        ctx.PlayerAssets.Clear();
        if (game.Sim == null)
        {
            return;
        }
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship == null || ship.IsDisposed || IsJunkShip(ship))
                {
                    continue;
                }
                bool local;
                try { local = ship.IsLocalPlayerShip; }
                catch (Exception ex)
                {
                    local = false;
                    ModEntry.LogOnce("STRAT player asset local check error: " + ex.GetType().Name + ": " + ex.Message);
                }
                if (!local)
                {
                    continue;
                }
                Vector2 c = ship.WorldCenter;
                float power;
                ShipRecord? record = null;
                if (ship.Tags != null)
                {
                    foreach (ID<SimObjectSpawner> tag in ship.Tags)
                    {
                        if (StrategyAdapter.TryParseTag(tag.ToString(), out int shipRecordId))
                        {
                            // T33: live bindings carry the record directly; fall back to a scan for untracked tags.
                            if (_bindings.TryGetValue(shipRecordId, out LiveRecordBinding? binding) && binding.Record != null)
                            {
                                record = binding.Record;
                            }
                            else
                            {
                                record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
                            }
                            if (record != null) break;
                        }
                    }
                }
                if (record != null)
                {
                    power = AutoBattle.ShipPower(record) * Math.Clamp(record.HealthFraction <= 0f ? 1f : record.HealthFraction, 0.1f, 1f);
                }
                else
                {
                    int parts = 0;
                    try { parts = ship.Parts.Count; }
                    catch (Exception ex)
                    {
                        parts = 0;
                        ModEntry.LogOnce("STRAT player asset parts error: " + ex.GetType().Name + ": " + ex.Message);
                    }
                    var synthetic = new ShipRecord
                    {
                        Role = ShipRole.Combat,
                        Class = parts < 300 ? ShipClass.Small : parts < 800 ? ShipClass.Medium : ShipClass.Large
                    };
                    power = AutoBattle.ShipPower(synthetic);
                }
                ctx.PlayerAssets.Add(new PlayerAssetInfo { Position = new WorldVector2(c.X, c.Y), Power = power });
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT player asset error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private void CollectAnchors(GameRoot game, GlobalWarSaveState state)
    {
        // Shared rule with visibility and asteroid LOD: Observer = camera only; otherwise all live
        // local player ships (including DevShow's starter ship), camera fallback.
        WorldAnchors.Collect(game, state.PlayMode, _anchors);
        // H3-m5: Observer camera deband (1000 m) in the consumer so camera jitter does not churn
        // the planner/prune; visibility and LOD use their own debanded anchors.
        if (state.PlayMode == GlobalWarPlayMode.Observer && _anchors.Count == 1)
        {
            if (_observerAnchorDeband.HasValue
                && _anchors[0].DistanceTo(_observerAnchorDeband.Value) < GlobalWar.Core.World.AsteroidLodRules.ObserverDebandMeters)
            {
                _anchors[0] = _observerAnchorDeband.Value;
            }
            else
            {
                _observerAnchorDeband = _anchors[0];
            }
        }
        else
        {
            // Bugfix (iceman-01 minor): stale Observer deband must not stick to a non-Observer anchor.
            _observerAnchorDeband = null;
        }
    }

    private void RunPass(GameRoot game, GlobalWarSaveState state, StrategyState strategy, double now)
    {
        try
        {
            // 7.4: station LOD is planned independently of fleets/convoys (runs even with zero fleets).
            _stationLod.RunPass(game, state, strategy, _anchors, now);
            if (strategy.Fleets.Count == 0 && strategy.Convoys.Count == 0)
            {
                return;
            }
            float maxR = state.World!.RadiusMeters * StrategyInitializer.MaxPositionFraction;
            HashSet<long> pendingKeys = _runPassPendingScratch;
            BuildPendingKeySet(strategy, pendingKeys);
            HashSet<long> breakingKeys = _runPassBreakingScratch;
            BuildBreakingKeySet(strategy, breakingKeys);
            var records = new List<PlannerRecord>(strategy.Fleets.Count + strategy.Convoys.Count);
            var pinned = new HashSet<long>();
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                AddPlannerRecord(StrategyRecordKind.Fleet, strategy.Fleets[i].Id, strategy.Fleets[i].Position,
                    strategy.Fleets[i].Ships, strategy.Fleets[i].FactionId, pendingKeys, breakingKeys, now, records, pinned);
            }
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                AddPlannerRecord(StrategyRecordKind.Convoy, strategy.Convoys[i].Id, strategy.Convoys[i].Position,
                    strategy.Convoys[i].Ships, strategy.Convoys[i].FactionId, pendingKeys, breakingKeys, now, records, pinned);
            }
            var busyKeys = new HashSet<long>();
            if (_matJob != null)
            {
                busyKeys.Add(MaterializationPlanner.Key(_matJob.Kind, _matJob.Id));
            }
            if (_dematJob != null)
            {
                busyKeys.Add(MaterializationPlanner.Key(_dematJob.Kind, _dematJob.Id));
            }
            MaterializationPlan plan = MaterializationPlanner.Plan(records, pinned, _anchors, StrategyConstants.RealShipBudget,
                StrategyConstants.MaterializeRadiusMeters, StrategyConstants.DematerializeRadiusMeters, busyKeys);
            // Half-live records (partial adopt/preflight) are rolled back to full snapshots first,
            // so nothing stays half-materialized near the player.
            // Review 018: one mixed record (or one normal record) per pass, never both in the same pass.
            bool mixedAttempted = false;
            try
            {
                mixedAttempted = DematerializeMixedRecords(game, strategy, maxR, now, pendingKeys, breakingKeys, busyKeys);
            }
            catch (Exception ex)
            {
                // Bugfix (iceman-08 major): a throwing mixed demat uses the same failure contract as
                // the Update/FlushJobs paths (clear the job and record the failure for the record).
                // 7.7-prep (03-B7): if the throw happened before _dematJob was set, fall back to the
                // candidate key attempted by DematerializeMixedRecords so backoff still applies.
                long mixKey = _dematJob != null
                    ? MaterializationPlanner.Key(_dematJob.Kind, _dematJob.Id)
                    : _lastMixedDematKey;
                _dematJob = null;
                ModEntry.LogOnce("STRAT mixed demat error: " + ex.GetType().Name + ": " + ex.Message);
                if (mixKey != 0)
                {
                    var mixKind = (StrategyRecordKind)(int)(mixKey >> 32);
                    int mixId = (int)(uint)mixKey;
                    RecordDematerializeFailure(game, strategy, mixKind, mixId, now);
                }
            }
            for (int i = 0; i < plan.ToDematerialize.Count && !mixedAttempted; i++)
            {
                PlannerRecord rec = plan.ToDematerialize[i];
                long dematKey = MaterializationPlanner.Key(rec.Kind, rec.Id);
                if (_failedDematerializations.TryGetValue(dematKey, out double retryAt) && now < retryAt)
                {
                    continue;
                }
                try
                {
                    DematerializeRecord(game, strategy, rec.Kind, rec.Id, maxR, now);
                }
                catch (Exception ex)
                {
                    // One broken record must not starve dematerialization of the others this pass.
                    _dematJob = null;
                    ModEntry.LogOnce("STRAT demat error record=" + RecordIdText(rec.Kind, rec.Id) + ": " + ex.GetType().Name + ": " + ex.Message);
                    RecordDematerializeFailure(game, strategy, rec.Kind, rec.Id, now);
                }
                // H1-M1/H4-B1: at most one record is dematerialized per 0.25 s pass so a long exit
                // does not encode/remove many records (hundreds of ms) in a single frame.
                break;
            }
            // One successful materialization per pass (whole record), but a failed candidate must not
            // starve the remaining retryable records: try the next one until one succeeds.
            for (int mi = 0; mi < plan.ToMaterialize.Count; mi++)
            {
                PlannerRecord rec = plan.ToMaterialize[mi];
                long key = MaterializationPlanner.Key(rec.Kind, rec.Id);
                if (_failedMaterializations.TryGetValue(key, out FailedMaterialization priorFailed) && priorFailed.Permanent)
                {
                    // A permanent failure (missing blueprint etc.) must not be retried every 0.25 s.
                    // Decode failures are cleared once before planning and get their single fallback.
                    continue;
                }
                bool ok;
                string failReason;
                bool inProgress = false;
                try
                {
                    ok = MaterializeRecord(game, strategy, rec.Kind, rec.Id, maxR, out failReason, out inProgress);
                }
                catch (Exception ex)
                {
                    // T30-fix: same rollback contract as Update/FlushJobs so a throwing job cannot stay
                    // stuck in _matJob with a half-advanced NextIndex.
                    ok = false;
                    failReason = ex.GetType().Name + ": " + ex.Message;
                    try
                    {
                        if (_matJob != null)
                        {
                            RollbackMaterializeJob(game, _matJob);
                        }
                    }
                    catch (Exception rollbackEx)
                    {
                        ModEntry.LogOnce("STRAT job error rollback record=" + RecordIdText(rec.Kind, rec.Id) + ": " + rollbackEx.GetType().Name + ": " + rollbackEx.Message);
                    }
                    _matJob = null;
                    inProgress = false;
                    ModEntry.LogOnce("STRAT job error record=" + RecordIdText(rec.Kind, rec.Id) + ": " + failReason);
                }
                if (inProgress)
                {
                    // H1-M1: the job continues in Update under the per-frame budget.
                    break;
                }
                if (ok)
                {
                    _failedMaterializations.Remove(key);
                    _liveRevision++;
                    break;
                }
                if (HandleMaterializeFailure(strategy, rec.Kind, rec.Id, failReason, now))
                {
                    // Dead mapping: the dead live ship was reported as lost; stop this pass and let
                    // the next pass run with the cleaned record.
                    break;
                }
            }
            CommandPinnedShips(game, state, strategy, maxR);
            NotifyAiCombatForPendingPairs(game, strategy, now);
            if (_lastPruneSimTime < 0.0 || now - _lastPruneSimTime >= 1.0)
            {
                _lastPruneSimTime = now;
                PruneStateBytes(strategy);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT pass error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// H2-M6: pinned (materialized) fleets and convoys get vanilla MoveCommand orders from the
    /// strategic state (retreat/attack/hunt/patrol/convoy route). Reissued only when the target
    /// changes so the command queue is not reset every 0.25 s pass.
    /// </summary>
    private void CommandPinnedShips(GameRoot game, GlobalWarSaveState state, StrategyState strategy, float maxR)
    {
        if (game.Sim == null)
        {
            return;
        }
        var pendingKeys = _pendingKeyScratch;
        BuildPendingKeySet(strategy, pendingKeys);
        double now = game.Sim.LogicalTime.Seconds;
        // 7.7-prep (03-B1): preserve cache entries of units not reached this pass; only a fully
        // commanded unit advances its target cache.
        var nextTargets = new Dictionary<long, string>(_commandTargets);
        var units = new List<CommandUnit>();
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            if (fleet.Ships.Count == 0 || !StrategySim.IsPinned(fleet.Ships))
            {
                continue;
            }
            WorldVector2? target = null;
            string mode = "";
            if (fleet.State == FleetState.Retreat)
            {
                if (TryFindStation(strategy, fleet.HomeStationId, out StationRecord? home) && home != null && home.DestroyedAtTick == 0)
                {
                    target = home.Position;
                }
                else
                {
                    target = fleet.PatrolCenter;
                }
                mode = "retreat";
            }
            else if (fleet.State == FleetState.Attack && fleet.TargetStationId != 0)
            {
                if (TryFindStation(strategy, fleet.TargetStationId, out StationRecord? station) && station != null && station.DestroyedAtTick == 0)
                {
                    target = station.Position;
                    mode = "attack";
                }
            }
            else if (fleet.HuntPlayer && fleet.TargetPosition.HasValue)
            {
                target = fleet.TargetPosition.Value;
                mode = "hunt";
            }
            else if (fleet.TargetPosition.HasValue)
            {
                target = fleet.TargetPosition.Value;
                mode = "move";
            }
            else if (fleet.State == FleetState.Patrol)
            {
                target = fleet.PatrolCenter;
                mode = "patrol";
            }
            long key = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
            bool inCombat = pendingKeys.Contains(key);
            if (!target.HasValue)
            {
                if (inCombat)
                {
                    // 7.5.1: a fleet in a real battle must still get commands toward the live pair target
                    // even when its strategic target vanished (destroyed station etc.).
                    target = fleet.Position;
                    mode = fleet.State == FleetState.Attack ? "attack" : fleet.State == FleetState.Retreat ? "retreat" : "move";
                }
                else
                {
                    // No strategic target: still run the Q113 AI-boost guard before skipping commands.
                    CancelAiBoostWithoutTarget(game, fleet.Ships, now);
                    continue;
                }
            }
            int preferredStationId = fleet.State == FleetState.Attack ? fleet.TargetStationId : 0;
            units.Add(new CommandUnit
            {
                Key = key,
                Label = RecordIdText(StrategyRecordKind.Fleet, fleet.Id),
                Records = fleet.Ships,
                Target = target.Value,
                Mode = mode,
                InCombat = inCombat,
                AllowAiBoost = true,
                PreferredStationId = preferredStationId
            });
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            if (convoy.Ships.Count == 0 || !StrategySim.IsPinned(convoy.Ships))
            {
                continue;
            }
            WorldVector2? target = null;
            string mode = "";
            if (convoy.Kind == ConvoyKind.Trade)
            {
                if (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Unloading)
                {
                    // 8.3: pinned convoys follow the route tail [hubs..., To], not the final destination.
                    StationRecord? dest = null;
                    if (convoy.Route != null && convoy.Route.Count > 0)
                    {
                        for (int ri = Math.Max(0, convoy.RouteIndex); ri < convoy.Route.Count; ri++)
                        {
                            if (TryFindStation(strategy, convoy.Route[ri], out StationRecord? hub) && hub != null && hub.DestroyedAtTick == 0)
                            {
                                dest = hub;
                                break;
                            }
                        }
                    }
                    // 8.3 (post bughunt): route index out of range or no live hub left -> fall back to To.
                    if (dest == null && TryFindStation(strategy, convoy.ToStationId, out StationRecord? to) && to != null && to.DestroyedAtTick == 0)
                    {
                        dest = to;
                    }
                    if (dest != null)
                    {
                        target = dest.Position;
                        mode = "trade-to";
                    }
                }
                else if (TryFindStation(strategy, convoy.FromStationId, out StationRecord? from) && from != null && from.DestroyedAtTick == 0)
                {
                    target = from.Position;
                    mode = "trade-from";
                }
            }
            else
            {
                if (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Loading)
                {
                    // Mining convoys head to their asteroid field while outbound/loading.
                    target = FindFieldPosition(state, convoy.FieldId);
                    if (target.HasValue) mode = "mine-field";
                }
                else if (TryFindStation(strategy, convoy.FromStationId, out StationRecord? home) && home != null && home.DestroyedAtTick == 0)
                {
                    target = home.Position;
                    mode = "mine-home";
                }
            }
            long key = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
            bool inCombat = pendingKeys.Contains(key);
            if (!target.HasValue)
            {
                if (inCombat)
                {
                    // Bugfix (iceman-02 major): a convoy in a real battle must still get commands toward
                    // the live pair target even when its trade/mining endpoint vanished.
                    target = convoy.Position;
                    mode = convoy.Kind == ConvoyKind.Trade
                        ? (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Unloading ? "trade-to" : "trade-from")
                        : (convoy.State == ConvoyState.EnRoute || convoy.State == ConvoyState.Loading ? "mine-field" : "mine-home");
                }
                else
                {
                    CancelAiBoostWithoutTarget(game, convoy.Ships, now);
                    continue;
                }
            }
            units.Add(new CommandUnit
            {
                Key = key,
                Label = RecordIdText(StrategyRecordKind.Convoy, convoy.Id),
                Records = convoy.Ships,
                Target = target.Value,
                Mode = mode,
                InCombat = inCombat,
                AllowAiBoost = false,
                PreferredStationId = 0
            });
        }
        // 7.7-prep (03-B2): rotate the start unit whenever the 4 ms budget exhausts, so a leading
        // unit chasing a moving target cannot starve trailing units. Order stays deterministic.
        int count = units.Count;
        if (count > 0)
        {
            // Review minor: start the 4 ms clock right before issuing commands, not after building units.
            var issueBudget = new CommandIssueBudget();
            int start = _commandCursor % count;
            int completed = 0;
            for (int step = 0; step < count; step++)
            {
                CommandUnit unit = units[(start + step) % count];
                if (!IssueMoveForPinnedUnit(game, strategy, unit, maxR, nextTargets, now, issueBudget))
                {
                    issueBudget.Exhausted = true;
                    _commandCursor = (start + completed + 1) % count;
                    break;
                }
                completed++;
            }
            if (completed == count)
            {
                _commandCursor = 0;
            }
        }
        _commandTargets.Clear();
        foreach (KeyValuePair<long, string> kv in nextTargets)
        {
            _commandTargets[kv.Key] = kv.Value;
        }
    }

    /// <summary>7.5.1: a pinned unit without a valid strategic target never gets a Move/Attack command,
    /// but an active AI boost still must be cancelled (Q113: boost is only for retreat/move).</summary>
    private void CancelAiBoostWithoutTarget(GameRoot game, List<ShipRecord> ships, double now)
    {
        if (ships == null || game.Sim == null) return;
        for (int s = 0; s < ships.Count; s++)
        {
            if (!_shipsByRecordId.TryGetValue(ships[s].Id, out Ship? ship) || ship == null) continue;
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(game.Sim) || IsJunkShip(ship)) continue;
                BoostManager.CancelAiBoost(ship, now);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost no-target error ship=" + ships[s].Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static WorldVector2? FindFieldPosition(GlobalWarSaveState state, int fieldId)
    {
        if (state.World == null) return null;
        for (int i = 0; i < state.World.AsteroidFields.Count; i++)
        {
            AsteroidFieldRecord field = state.World.AsteroidFields[i];
            if (field.Id == fieldId) return field.Position;
        }
        return null;
    }

    private static bool TryFindStation(StrategyState strategy, int stationId, out StationRecord? station)
    {
        station = null;
        if (stationId == 0) return false;
        for (int i = 0; i < strategy.Stations.Count; i++)
        {
            if (strategy.Stations[i].Id == stationId)
            {
                station = strategy.Stations[i];
                return true;
            }
        }
        return false;
    }

    private bool IssueMoveForPinnedUnit(
        GameRoot game,
        StrategyState strategy,
        CommandUnit unit,
        float maxR,
        Dictionary<long, string> nextTargets,
        double now,
        CommandIssueBudget issueBudget)
    {
        List<ShipRecord> records = unit.Records;
        string recordLabel = unit.Label;
        WorldVector2 target = unit.Target;
        string mode = unit.Mode;
        long unitKey = unit.Key;
        bool inCombat = unit.InCombat;
        int preferredStationId = unit.PreferredStationId;
        // 7.5: a pending real battle turns the move into Attack on the live hostile ship (including a
        // materialized station); otherwise Move to the strategic destination.
        string? targetUnitKey = FleetCommandRules.FindHostileTargetUnitKey(strategy, recordLabel, preferredStationId);
        Ship? targetShip = null;
        string targetLiveKey = "";
        bool hasTarget = false;
        if (targetUnitKey != null && TryGetLiveShipForUnit(game, strategy, targetUnitKey, out targetShip, out targetLiveKey))
        {
            hasTarget = true;
        }
        string cacheKey = FleetCommandRules.BuildCacheKey(mode, target, targetUnitKey, targetLiveKey, hasTarget);
        bool modeAllowsBoost = unit.AllowAiBoost && (mode == "retreat" || mode == "move");
        if (issueBudget.Exhausted && issueBudget.TotalIssued > 0)
        {
            // 7.7-prep (03-B1/B3): do NOT advance the cache key on a skipped unit, but still apply the
            // Q113 AI-boost policy to every live ship of the unit.
            ApplyAiBoostForUnit(game, records, modeAllowsBoost, inCombat, now, recordLabel, 0, records.Count);
            return true;
        }
        // Review major: keep the partial progress index for a budget-interrupted unit so the next
        // pass resumes at the tail instead of reissuing the already commanded prefix. A changed
        // target/cache invalidates that progress and restarts from index 0.
        int startIndex = 0;
        // Review round 2 minor: partial progress is only valid while the unit's cache entry still
        // exists (a demat/remat or stream loss clears _commandTargets without clearing progress).
        if (_commandProgress.TryGetValue(unitKey, out (string CacheKey, int NextShipIndex) progress))
        {
            if (_commandTargets.ContainsKey(unitKey)
                && string.Equals(progress.CacheKey, cacheKey, StringComparison.Ordinal))
            {
                startIndex = Math.Clamp(progress.NextShipIndex, 0, records.Count);
            }
            else
            {
                _commandProgress.Remove(unitKey);
            }
        }
        bool cacheChanged = startIndex == 0
            && !(_commandTargets.TryGetValue(unitKey, out string? previous) && string.Equals(previous, cacheKey, StringComparison.Ordinal));
        int issuedAttack = 0;
        int issuedMove = 0;
        bool budgetHit = false;
        ApplyAiBoostForUnit(game, records, modeAllowsBoost, inCombat, now, recordLabel, 0, startIndex);
        for (int i = startIndex; i < records.Count; i++)
        {
            int recordId = records[i].Id;
            if (!_shipsByRecordId.TryGetValue(recordId, out Ship? ship) || ship == null)
            {
                continue;
            }
            if (ship.IsDisposed || !ship.ExistsInSim(game.Sim) || IsJunkShip(ship))
            {
                continue;
            }
            bool attackValid = hasTarget && targetShip != null && CanAttackTarget(ship, targetShip);
            bool wantAttack = FleetCommandRules.PreferAttack(hasTarget, attackValid);
            // A real-battle target that is not attackable yet (out of radar) still pulls the ship toward
            // the live target, never to the strategic destination (patrol/home) away from the fight.
            WorldVector2 moveTarget = target;
            if (hasTarget && targetShip != null)
            {
                try
                {
                    Vector2 tc = targetShip.WorldCenter;
                    if (float.IsFinite(tc.X) && float.IsFinite(tc.Y))
                    {
                        moveTarget = new WorldVector2(tc.X, tc.Y);
                    }
                }
                catch
                {
                    // disposed target: keep strategic destination
                }
            }
            // 8.6b: NPC units route through an active tunnel gate pair when it saves travel time.
            WorldVector2 commandTarget = moveTarget;
            bool tunnelWaypoint = false;
            if (!wantAttack && TryTunnelWaypoint(game, strategy, ship, moveTarget, out WorldVector2 routeWaypoint))
            {
                commandTarget = routeWaypoint;
                tunnelWaypoint = true;
            }
            var current = ship.Commands != null ? ship.Commands.CurConfirmedCommand : null;
            bool currentMatches;
            if (wantAttack)
            {
                currentMatches = current is AttackCommand attack && ReferenceEquals(attack.Target, targetShip) && attack.IsValid();
            }
            else
            {
                MoveCommand? move = current as MoveCommand;
                currentMatches = move != null && move.IsValid();
                if (currentMatches && move != null)
                {
                    // 7.5.1 + 7.7-prep (03-B1): the cache key for a live target omits the destination,
                    // so compare MoveCommand.Location against the current expected point (tunnel
                    // waypoint or formation point); a changed destination always reissues.
                    currentMatches = false;
                    try
                    {
                        Vector2 expected = tunnelWaypoint
                            ? new Vector2(commandTarget.X, commandTarget.Y)
                            : StrategyAdapter.FormationPosition(moveTarget, i, maxR);
                        if (move.Location.HasValue)
                        {
                            Vector2 loc = move.Location.Value;
                            float dx = loc.X - expected.X;
                            float dy = loc.Y - expected.Y;
                            currentMatches = dx * dx + dy * dy <= 100f * 100f;
                        }
                    }
                    catch
                    {
                        currentMatches = false;
                    }
                }
            }
            if (FleetCommandRules.NeedsCommand(cacheChanged, currentMatches))
            {
                int issuedBefore = issuedAttack + issuedMove;
                try
                {
                    if (wantAttack && targetShip != null)
                    {
                        CommandID cmdId = ship.Commands.AllocGlobalCommandID();
                        var attack = new AttackCommand(ship, cmdId, targetShip, CollisionAvoidanceFlags.All, isTentative: false, isConfirmed: true);
                        if (attack.IsValid())
                        {
                            ship.Commands.EnqueueCommand(attack, append: false, confirmed: true);
                            issuedAttack++;
                        }
                        else
                        {
                            IssueMoveCommand(ship, commandTarget, tunnelWaypoint, i, maxR);
                            issuedMove++;
                        }
                    }
                    else
                    {
                        IssueMoveCommand(ship, commandTarget, tunnelWaypoint, i, maxR);
                        issuedMove++;
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT cmd error record=" + recordLabel + ": " + ex.GetType().Name + ": " + ex.Message);
                }
                if (issuedAttack + issuedMove > issuedBefore)
                {
                    // 7.7 G2: spread command bursts (50v50 first orders/retargets) over passes under a
                    // time budget; partial units advance their cache key and remember the next ship index.
                    issueBudget.TotalIssued++;
                    if (issueBudget.Clock.Elapsed.TotalMilliseconds >= StrategyRuntimeRules.CommandIssueBudgetMs)
                    {
                        budgetHit = true;
                        nextTargets[unitKey] = cacheKey;
                        _commandProgress[unitKey] = (cacheKey, i + 1);
                        // Q113: boost policy still applies to every remaining live ship of this unit.
                        ApplyAiBoostForUnit(game, records, modeAllowsBoost, inCombat, now, recordLabel, i + 1, records.Count);
                        break;
                    }
                }
            }
            // Q113 C: AI boost only for retreat/move, never in combat or with a hostile nearby; leaving
            // an eligible mode cancels an active AI boost. Manual (non-AI) boosts are never touched.
            ApplyAiBoostForShip(game, ship, modeAllowsBoost, inCombat, now, recordLabel);
        }
        if (!budgetHit)
        {
            nextTargets[unitKey] = cacheKey;
            _commandProgress.Remove(unitKey);
        }
        if (issuedAttack > 0 || issuedMove > 0)
        {
            ModEntry.Log("STRAT cmd record=" + recordLabel + " mode=" + mode
                + " cmd=" + (issuedAttack > 0 ? "Attack" : "Move")
                + " target=" + StrategyRuntimeRules.TargetKey(target)
                + " targetId=" + (hasTarget ? targetLiveKey + ":" + targetUnitKey : "-")
                + " ships=" + (issuedAttack + issuedMove).ToString(CultureInfo.InvariantCulture)
                + (budgetHit ? " partial=1" : ""));
        }
        return !budgetHit;
    }

    private void ApplyAiBoostForUnit(GameRoot game, List<ShipRecord> records, bool modeAllowsBoost,
        bool inCombat, double now, string recordLabel, int fromIndex, int toIndex)
    {
        for (int i = fromIndex; i < toIndex; i++)
        {
            if (!_shipsByRecordId.TryGetValue(records[i].Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            if (ship.IsDisposed || !ship.ExistsInSim(game.Sim) || IsJunkShip(ship))
            {
                continue;
            }
            ApplyAiBoostForShip(game, ship, modeAllowsBoost, inCombat, now, recordLabel);
        }
    }

    private void ApplyAiBoostForShip(GameRoot game, Ship ship, bool modeAllowsBoost,
        bool inCombat, double now, string recordLabel)
    {
        try
        {
            // Only move/retreat modes can start a boost; skip the O(n) scan for other modes/convoys/combat.
            bool hostileNearby = modeAllowsBoost && !inCombat && HasHostileNearby(game, ship, 30000f);
            if (inCombat || hostileNearby)
            {
                BoostManager.NotifyAiCombat(ship, now);
            }
            else if (!modeAllowsBoost)
            {
                BoostManager.CancelAiBoost(ship, now);
            }
            else
            {
                BoostManager.TryStartAiBoost(ship, inCombat: false, now, modeAllowsBoost: true);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT boost cmd error record=" + recordLabel + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private sealed class CommandUnit
    {
        public long Key;
        public string Label = "";
        public List<ShipRecord> Records = new List<ShipRecord>();
        public WorldVector2 Target;
        public string Mode = "";
        public bool InCombat;
        public bool AllowAiBoost;
        public int PreferredStationId;
    }

    private sealed class CommandIssueBudget
    {
        public readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        public int TotalIssued;
        public bool Exhausted;
    }

    private static void IssueMoveCommand(Ship ship, WorldVector2 target, int index, float maxR)
    {
        IssueMoveCommand(ship, target, rawPoint: false, index, maxR);
    }

    private static void IssueMoveCommand(Ship ship, WorldVector2 target, bool rawPoint, int index, float maxR)
    {
        Vector2 fp = rawPoint ? new Vector2(target.X, target.Y) : StrategyAdapter.FormationPosition(target, index, maxR);
        CommandID cmdId = ship.Commands.AllocGlobalCommandID();
        var move = new MoveCommand(ship, cmdId, new Vector2(fp.X, fp.Y), null, CollisionAvoidanceFlags.None, isTentative: false);
        ship.Commands.EnqueueCommand(move, append: false, confirmed: true);
    }

    /// <summary>
    /// 8.6b: next tunnel waypoint for a materialized ship, or false when the direct route is best.
    /// Inside an active corridor it aims far beyond the exit; outside it aims at the entry mouth.
    /// </summary>
    private static bool TryTunnelWaypoint(GameRoot game, StrategyState strategy, Ship ship, WorldVector2 finalTarget, out WorldVector2 waypoint)
    {
        waypoint = default;
        try
        {
            if (!TunnelManager.Enabled || game.Mode is not GlobalWarGameModeManager gm)
            {
                return false;
            }
            WorldModel? world = gm.State?.World;
            if (world?.TunnelCandidates == null)
            {
                return false;
            }
            var body = ship.Physics?.Body;
            if (body == null)
            {
                return false;
            }
            var wc = body.WorldCenter;
            var pos = new WorldVector2(wc.X, wc.Y);
            float radius = TunnelManager.CorridorRadiusMeters;
            if (TunnelManager.TryGetTunnelState(ship, out int tunnelId, out int dirSign))
            {
                for (int i = 0; i < world.TunnelCandidates.Count; i++)
                {
                    TunnelPair? pair = world.TunnelCandidates[i];
                    if (pair == null || pair.Id != tunnelId)
                    {
                        continue;
                    }
                    var insideRoute = new TunnelRules.TunnelRoute
                    {
                        TunnelId = pair.Id,
                        FromA = dirSign >= 0,
                        Entry = dirSign >= 0 ? pair.A : pair.B,
                        Exit = dirSign >= 0 ? pair.B : pair.A
                    };
                    return TunnelRules.TryNextWaypoint(world, insideRoute, pos, radius, insideCorridor: true, out waypoint);
                }
                return false;
            }
            TunnelRules.TunnelRoute? route = TunnelRules.FindRoute(world, strategy, pos, finalTarget, TunnelManager.SpeedMultiplier);
            if (route == null)
            {
                return false;
            }
            return TunnelRules.TryNextWaypoint(world, route, pos, radius, insideCorridor: false, out waypoint);
        }
        catch
        {
            return false;
        }
    }

    private static bool CanAttackTarget(Ship ship, Ship target)
    {
        try
        {
            if (ship == null || target == null || target.IsDisposed) return false;
            if (ship.Sim == null || !target.ExistsInSim(ship.Sim)) return false;
            if (target.IsJunk) return false;
            if (!ship.IsEnemiesWith(target)) return false;
            if (!target.CanBeAttackedBy(ship)) return false;
            // AttackCommand.IsValid() also requires the target to be within radar of the ship's team.
            return target.IsWithinRadarOfTeam(ship.Metadata.Team);
        }
        catch
        {
            return false;
        }
    }

    private bool TryGetLiveShipForUnit(GameRoot game, StrategyState strategy, string unitKeyText, out Ship? ship, out string liveKey)
    {
        ship = null;
        liveKey = "";
        if (!StrategyUnitKey.TryParse(unitKeyText, out StrategyRecordKind kind, out int id)) return false;
        if (kind == StrategyRecordKind.Station)
        {
            if (_stationLod.TryGetLiveShip(id, out Ship? stationShip) && stationShip != null && !stationShip.IsDisposed)
            {
                try
                {
                    if (stationShip.ExistsInSim(game.Sim) && !IsJunkShip(stationShip))
                    {
                        ship = stationShip;
                        liveKey = unitKeyText;
                        return true;
                    }
                }
                catch
                {
                    // disposed/removed station ship
                }
            }
            return false;
        }
        List<ShipRecord>? ships = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == id) { ships = strategy.Fleets[i].Ships; break; }
        }
        else
        {
            for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == id) { ships = strategy.Convoys[i].Ships; break; }
        }
        if (ships == null) return false;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!_shipsByRecordId.TryGetValue(ships[i].Id, out Ship? candidate) || candidate == null) continue;
            try
            {
                if (candidate.IsDisposed || !candidate.ExistsInSim(game.Sim) || IsJunkShip(candidate)) continue;
                ship = candidate;
                liveKey = ships[i].Id.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                // disposed ship
            }
        }
        return false;
    }

    private static bool HasHostileNearby(GameRoot game, Ship ship, float meters)
    {
        if (game.Sim == null || ship == null) return false;
        float sq = meters * meters;
        try
        {
            Vector2 own = ship.WorldCenter;
            foreach (Ship other in game.Sim.Ships)
            {
                if (other == null || ReferenceEquals(other, ship) || other.IsDisposed) continue;
                if (IsJunkShip(other)) continue;
                try
                {
                    if (!other.ExistsInSim(game.Sim)) continue;
                    if (!ship.IsEnemiesWith(other)) continue;
                    Vector2 oc = other.WorldCenter;
                    float dx = oc.X - own.X;
                    float dy = oc.Y - own.Y;
                    if (dx * dx + dy * dy <= sq) return true;
                }
                catch
                {
                    // disposed ship
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private void AddPlannerRecord(
        StrategyRecordKind kind,
        int id,
        WorldVector2 position,
        List<ShipRecord> ships,
        int factionId,
        HashSet<long> pendingKeys,
        HashSet<long> breakingKeys,
        double now,
        List<PlannerRecord> records,
        HashSet<long> pinned)
    {
        long key = MaterializationPlanner.Key(kind, id);
        bool inPending = pendingKeys.Contains(key);
        bool isBreaking = breakingKeys.Contains(key);
        bool pinnedNow = StrategySim.IsPinned(ships);
        if (pinnedNow && !HasAnyLiveMapping(ships))
        {
            // Ghost pin: the record claims to be materialized but no live Ship exists behind it.
            ClearNonLivePins(ships);
            pinnedNow = false;
        }
        if (!pinnedNow && _anchors.Count > 0 && NearestAnchorDistance(position) > StrategyConstants.DematerializeRadiusMeters)
        {
            // 7.6: an unpinned record outside the 35 km exit zone is not materialized (anchors left);
            // pinned records still enter the plan so step 1 dematerializes them normally.
            return;
        }
        if (inPending && _failedMaterializations.TryGetValue(key, out FailedMaterialization failed) && failed.Permanent)
        {
            // A pending-pair side must not deadlock forever on broken snapshot bytes: fall back to
            // the blueprint ONCE (only when there were bytes / a decode failure). Other permanent
            // failures (missing blueprint) keep their failed key and are skipped in RunPass.
            bool decodeFailure = failed.Reason != null && failed.Reason.Contains("decode", StringComparison.Ordinal);
            if (decodeFailure || HasAnyStateBytes(ships))
            {
                ClearRecordStateBytes(ships);
                _failedMaterializations.Remove(key);
            }
        }
        if (!pinnedNow && _failedMaterializations.TryGetValue(key, out FailedMaterialization stillFailed) && stillFailed.Permanent)
        {
            // Permanent failure with no fallback left: keep the record out of the planner so its
            // ships do not consume budget of nearby valid records while RunPass would skip it.
            return;
        }
        if (!inPending && !pinnedNow && !CanRetryMaterialization(key, now))
        {
            return;
        }
        records.Add(new PlannerRecord
        {
            Kind = kind,
            Id = id,
            Position = position,
            ShipCount = ships.Count,
            IsCritical = StrategyRules.IsCritical(factionId),
            IsPendingPair = inPending,
            IsBreaking = isBreaking
        });
        if (pinnedNow)
        {
            pinned.Add(key);
        }
    }

    private bool HasAnyLiveMapping(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (_shipsByRecordId.ContainsKey(ships[i].Id))
            {
                return true;
            }
        }
        return false;
    }

    private static void ClearRecordStateBytes(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ships[i].StateBytes = null;
            ships[i].StateBytesVersion = 0;
        }
    }

    private static bool HasAnyStateBytes(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            if (!string.IsNullOrEmpty(ships[i].StateBytes))
            {
                return true;
            }
        }
        return false;
    }

    private static bool SimHasStrategyTags(GameRoot game)
    {
        if (game.Sim == null)
        {
            return false;
        }
        foreach (Ship ship in game.Sim.Ships)
        {
            if (ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out _))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool CanRetryMaterialization(long key, double now)
    {
        if (!_failedMaterializations.TryGetValue(key, out FailedMaterialization failed))
        {
            return true;
        }
        if (failed.Permanent)
        {
            return false;
        }
        return now - failed.FailedAt >= TransientRetrySimSeconds;
    }

    private static string RecordIdText(StrategyRecordKind kind, int recordId)
    {
        return kind switch
        {
            StrategyRecordKind.Fleet => "F" + recordId.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Convoy => "C" + recordId.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Station => "S" + recordId.ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind)
        };
    }

    private bool ClearRecordStateBytesForKey(StrategyState strategy, StrategyRecordKind kind, int recordId)
    {
        return ClearBytes(strategy, MaterializationPlanner.Key(kind, recordId));
    }

    /// <summary>
    /// H1-M1/H4-B1: beginning of a whole-record materialization. Preflight runs immediately; when the
    /// record has to spawn ships the work is done by a MaterializeJob under the 8 ms per-frame budget.
    /// </summary>
    private bool MaterializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, out string failReason, out bool inProgress)
    {
        failReason = "";
        inProgress = false;
        if (_matJob != null)
        {
            inProgress = true;
            return false;
        }
        List<ShipRecord>? ships = null;
        FleetRecord? fleetRec = null;
        ConvoyRecord? convoyRec = null;
        WorldVector2 basePos = default;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == recordId)
                {
                    fleetRec = strategy.Fleets[i];
                    ships = fleetRec.Ships;
                    basePos = fleetRec.Position;
                    break;
                }
            }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == recordId)
                {
                    convoyRec = strategy.Convoys[i];
                    ships = convoyRec.Ships;
                    basePos = convoyRec.Position;
                    break;
                }
            }
        }
        else if (kind == StrategyRecordKind.Station)
        {
            // H1-M6: strategic stations are not physical until stage 7.1/8.
            failReason = "unsupported record kind " + (int)kind;
            return false;
        }
        else
        {
            failReason = "unsupported record kind " + (int)kind;
            return false;
        }
        if (ships == null)
        {
            failReason = StrategyLifecycleRules.RecordMissingReason;
            return false;
        }
        if (ships.Count == 0)
        {
            failReason = "empty record";
            return false;
        }
        if (!StrategySim.IsPinned(ships) && _anchors.Count > 0 && NearestAnchorDistance(basePos) > StrategyConstants.DematerializeRadiusMeters)
        {
            // 7.6: never start materializing a record outside the 35 km exit zone (anchors left).
            failReason = MaterializeCancelledOutOfZone;
            return false;
        }
        int liveCount = 0;
        bool removedLead = false;
        List<int>? deadMappedIds = null;
        for (int i = 0; i < ships.Count; i++)
        {
            int id = ships[i].Id;
            if (!_shipsByRecordId.TryGetValue(id, out Ship? mapped))
            {
                continue;
            }
            bool mappedAlive = false;
            try
            {
                mappedAlive = mapped != null && !mapped.IsDisposed && mapped.ExistsInSim(game.Sim) && !IsJunkShip(mapped);
            }
            catch
            {
                mappedAlive = false;
            }
            if (mappedAlive)
            {
                liveCount++;
            }
            else
            {
                _shipsByRecordId.Remove(id);
                if (_bindings.TryGetValue(id, out LiveRecordBinding? deadBinding) && deadBinding != null && deadBinding.IsLead)
                {
                    removedLead = true;
                }
                _bindings.Remove(id);
                deadMappedIds ??= new List<int>();
                deadMappedIds.Add(id);
            }
        }
        if (removedLead)
        {
            PromoteLead(fleetRec, convoyRec);
        }
        if (deadMappedIds != null)
        {
            deadMappedIds.Sort();
            for (int i = 0; i < deadMappedIds.Count; i++)
            {
                int deadId = deadMappedIds[i];
                StrategySim.NotifyShipLost(strategy, deadId, strategy.Tick, basePos);
                ModEntry.LogOnce("STRAT preflight lost record=" + RecordIdText(kind, recordId) + " ship=" + deadId.ToString(CultureInfo.InvariantCulture));
            }
            // Bugfix (iceman-02 minor): a dead lead promoted another ship; never reuse a cached
            // command target computed for the old lead.
            _commandTargets.Remove(MaterializationPlanner.Key(kind, recordId));
            failReason = DeadMappingReason;
            return false;
        }
        MaterializeAction action = StrategyLifecycleRules.ClassifyMaterialize(liveCount, ships.Count);
        if (action == MaterializeAction.Partial)
        {
            failReason = StrategyLifecycleRules.PartialRegistryReason;
            return false;
        }
        if (action == MaterializeAction.Complete)
        {
            NormalizeLiveRecord(game, ships, fleetRec, convoyRec, maxR);
            ModEntry.LogOnce("STRAT materialize skip complete record=" + RecordIdText(kind, recordId));
            return true;
        }
        _matJob = new MaterializeJob
        {
            Kind = kind,
            Id = recordId,
            // h1 major: snapshot the ship list; NotifyShipsLost mutates the live unit list between
            // frames and would shift indices / make the job commit lost records as pinned.
            Ships = new List<ShipRecord>(ships),
            Fleet = fleetRec,
            Convoy = convoyRec,
            BasePos = basePos,
            MaxR = maxR,
            StartedTs = System.Diagnostics.Stopwatch.GetTimestamp()
        };
        return AdvanceMaterializeJob(game, strategy, StrategyRuntimeRules.MaterializationFrameBudgetMs, out failReason, out inProgress);
    }

    private bool AdvanceMaterializeJob(GameRoot game, StrategyState strategy, double budgetMs, out string failReason, out bool inProgress)
    {
        failReason = "";
        inProgress = false;
        MaterializeJob? job = _matJob;
        if (job == null)
        {
            return true;
        }
        // 7.6: cancel an in-flight job when its unit vanished or every anchor left the 35 km exit
        // zone: roll back the spawned ships instead of finishing a record the player already left.
        if (!TryGetUnitPosition(strategy, job.Kind, job.Id, out WorldVector2 jobUnitPos))
        {
            RollbackMaterializeJob(game, job);
            _matJob = null;
            failReason = MaterializeCancelledRecordGone;
            ModEntry.LogOnce("STRAT materialize cancel record=" + RecordIdText(job.Kind, job.Id) + " reason=record-gone");
            return false;
        }
        if (_anchors.Count > 0 && NearestAnchorDistance(jobUnitPos) > StrategyConstants.DematerializeRadiusMeters)
        {
            RollbackMaterializeJob(game, job);
            _matJob = null;
            failReason = MaterializeCancelledOutOfZone;
            ModEntry.LogOnce("STRAT materialize cancel record=" + RecordIdText(job.Kind, job.Id) + " reason=out-of-zone");
            return false;
        }
        // Bugfix (iceman-08 minor): a unit already in PendingBreaks is being force-dematerialized;
        // never finish spawning it into a breaking pair (symmetry with StationLod's mat-job cancel).
        if (StrategySim.IsUnitInPendingBreak(strategy, StrategyUnitKey.Text(job.Kind, job.Id)))
        {
            RollbackMaterializeJob(game, job);
            _matJob = null;
            failReason = MaterializeCancelledPendingBreak;
            ModEntry.LogOnce("STRAT materialize cancel record=" + RecordIdText(job.Kind, job.Id) + " reason=pending-break");
            return false;
        }
        List<ShipRecord>? currentUnitShips = FindRecordShips(strategy, job.Kind, job.Id);
        // Review major: the frame budget is measured from this frame's start, not from job start;
        // otherwise every later frame would stop after exactly one ship regardless of its cost.
        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int frameProcessed = 0;
        while (job.NextIndex < job.Ships.Count)
        {
            int index = job.NextIndex;
            ShipRecord shipRecord = job.Ships[index];
            job.NextIndex++;
            job.Processed++;
            if (currentUnitShips == null || !currentUnitShips.Contains(shipRecord))
            {
                // 7.6: the snapshot ship was removed from the unit while the job was in flight
                // (auto-battle/loss): never spawn deleted records.
                continue;
            }
            if (!_shipsByRecordId.ContainsKey(shipRecord.Id))
            {
                Vector2 pos = StrategyAdapter.FormationPosition(job.BasePos, index, job.MaxR);
                float oldHealth = shipRecord.HealthFraction;
                int oldCrew = shipRecord.CrewFromShip ? shipRecord.Crew : -1;
                bool hadBytes = !string.IsNullOrEmpty(shipRecord.StateBytes);
                Ship? ship = StrategyAdapter.CreateShip(game, shipRecord, pos, out string error, out bool wasRestored, job.MaxR);
                if (ship == null)
                {
                    RollbackMaterializeJob(game, job);
                    _matJob = null;
                    failReason = error;
                    return false;
                }
                job.Spawned.Add((shipRecord, ship, !hadBytes));
                frameProcessed++;
                if (wasRestored)
                {
                    job.Restored++;
                    var probe = new ShipRecord { Id = shipRecord.Id };
                    StrategyAdapter.CaptureSummary(ship, probe);
                    _roundtripCheckedCount++;
                    if (StrategyRuntimeRules.RoundtripMatches(probe.HealthFraction, probe.Crew, oldHealth, oldCrew))
                    {
                        _roundtripOkLogs++;
                        if (_roundtripOkLogs <= 3 || _roundtripOkLogs % 100 == 0)
                        {
                            ModEntry.Log("STRAT roundtrip ok record=" + RecordIdText(job.Kind, job.Id)
                                + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                                + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture)
                                + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture)
                                + " checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                                + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                    else
                    {
                        _roundtripErrorCount++;
                        ModEntry.LogOnce("STRAT roundtrip error record=" + RecordIdText(job.Kind, job.Id)
                            + " ship=" + shipRecord.Id.ToString(CultureInfo.InvariantCulture)
                            + " hp=" + probe.HealthFraction.ToString("0.000", CultureInfo.InvariantCulture) + "/" + oldHealth.ToString("0.000", CultureInfo.InvariantCulture)
                            + " crew=" + probe.Crew.ToString(CultureInfo.InvariantCulture) + "/" + oldCrew.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
            double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - frameStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (StrategyRuntimeRules.FrameBudgetExceeded(elapsedMs, budgetMs, frameProcessed))
            {
                inProgress = true;
                job.Spanned = true;
                ModEntry.LogOnce("STRAT job start record=" + RecordIdText(job.Kind, job.Id)
                    + " ships=" + job.Ships.Count.ToString(CultureInfo.InvariantCulture)
                    + " budgetMs=" + budgetMs.ToString("0.0", CultureInfo.InvariantCulture));
                return false;
            }
        }
        CommitMaterializeJob(game, strategy, job);
        _matJob = null;
        return true;
    }

    /// <summary>
    /// T65: single failure handler shared by Update, FlushJobs and RunPass. Decode failures clear the
    /// broken StateBytes once (single fallback to blueprint/summary); other failures are recorded with
    /// permanent/transient backoff. Returns true when the caller should stop trying candidates this pass.
    /// </summary>
    private bool HandleMaterializeFailure(StrategyState strategy, StrategyRecordKind kind, int id, string failReason, double now)
    {
        long key = MaterializationPlanner.Key(kind, id);
        if (failReason == DeadMappingReason
            || (failReason != null && failReason.StartsWith(MaterializeCancelledPrefix, StringComparison.Ordinal)))
        {
            // 7.6: zone/job cancellations are not failures; the record stays snapshot-only and can
            // materialize again when the anchors return.
            _failedMaterializations.Remove(key);
            return false;
        }
        if (!StrategyLifecycleRules.ShouldRecordFailure(failReason))
        {
            // Record vanished between planning and materialization (e.g. destroyed in the same pass):
            // never keep a failed key for a record that no longer exists.
            _failedMaterializations.Remove(key);
            return false;
        }
        bool decodeFailure = failReason.StartsWith("decode failed", StringComparison.Ordinal)
            || failReason.StartsWith("decode returned null", StringComparison.Ordinal);
        if (decodeFailure && ClearRecordStateBytesForKey(strategy, kind, id))
        {
            // H1-n1: a record with broken snapshot bytes gets exactly one reset to its summary,
            // then the next pass materializes it from the blueprint (scaled by H1-B1).
            _failedMaterializations.Remove(key);
            // Bugfix (iceman-01 minor): the record's StateBytes changed; invalidate live-revision caches.
            _liveRevision++;
            ModEntry.LogOnce("STRAT state reset record=" + RecordIdText(kind, id) + " reason=decode-failed");
            return false;
        }
        bool permanent = StrategyLifecycleRules.IsPermanentMaterializeFailure(failReason);
        _failedMaterializations[key] = new FailedMaterialization { FailedAt = now, Reason = failReason, Permanent = permanent };
        if (permanent)
        {
            ModEntry.LogOnce("STRAT materialize failed permanent record=" + RecordIdText(kind, id) + " " + failReason);
        }
        else if (failReason == StrategyLifecycleRules.PartialRegistryReason)
        {
            ModEntry.LogOnce("STRAT materialize partial registry record=" + RecordIdText(kind, id));
        }
        return false;
    }

    /// <summary>7.6: counts consecutive dematerialization failures; a breaking pending pair that keeps
    /// failing (EncodeShipState/Remove throw) is failed closed after BreakingDematMaxAttempts so the
    /// pair never hangs with pinned ships and the abstract layer can take over.</summary>
    private void RecordDematerializeFailure(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int id, double now)
    {
        long key = MaterializationPlanner.Key(kind, id);
        // Bugfix (iceman-08 major): retries happen only after the backoff expired (RunPass/Update),
        // so the streak must accumulate across backoff windows; resets on success/rewind/fail-closed
        // and when the record is not in a breaking pair.
        _failedDematerializations[key] = now + TransientRetrySimSeconds;
        int count = StrategyRuntimeRules.NextDematFailureCount(_dematFailureCounts.TryGetValue(key, out int previousCount) ? previousCount : 0);
        _dematFailureCounts[key] = count;
        string unitKey = StrategyUnitKey.Text(kind, id);
        bool breaking = StrategySim.IsUnitInPendingBreak(strategy, unitKey);
        if (!StrategyRuntimeRules.ShouldFailClosedBreakingDemat(count, breaking, BreakingDematMaxAttempts))
        {
            if (!breaking)
            {
                _dematFailureCounts.Remove(key);
            }
            return;
        }
        FailClosedBreakingRecord(game, strategy, kind, id, key);
    }

    /// <summary>7.6 fail-closed for a breaking record whose dematerialization keeps throwing: keep the
    /// summary (health/crew captured from the live ships), remove the live ships, clear stale
    /// StateBytes and IsPinned so Core closes the broken pair and the abstract layer takes over.
    /// Rematerialization later falls back to blueprint + summary (H1-B1).</summary>
    private void FailClosedBreakingRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int id, long key)
    {
        List<ShipRecord>? ships = FindRecordShips(strategy, kind, id);
        if (ships == null)
        {
            return;
        }
        int dropped = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord record = ships[i];
            if (!_shipsByRecordId.TryGetValue(record.Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            try
            {
                if (!ship.IsDisposed && ship.ExistsInSim(game.Sim) && !IsJunkShip(ship))
                {
                    StrategyAdapter.CaptureSummary(ship, record, captureCargo: kind != StrategyRecordKind.Convoy);
                    // Bugfix (reviewer 7.6 minor): a live ship near the world wall can be beyond 0.9R;
                    // keep the record position valid for the save (ValidateStrategy).
                    if (_lastMaxR > 0f)
                    {
                        record.Position = StrategyInitializer.ClampToDisk(record.Position, _lastMaxR);
                    }
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT demat fail-closed summary error record=" + RecordIdText(kind, id) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            try
            {
                if (!ship.IsDisposed && ship.ExistsInSim(game.Sim))
                {
                    game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                    dropped++;
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT demat fail-closed remove error record=" + RecordIdText(kind, id) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            _shipsByRecordId.Remove(record.Id);
            _bindings.Remove(record.Id);
            record.IsPinned = false;
            record.StateBytes = null;
            record.StateBytesVersion = 0;
        }
        ClearNonLivePins(ships);
        _failedMaterializations.Remove(key);
        _failedDematerializations.Remove(key);
        _dematFailureCounts.Remove(key);
        _commandTargets.Remove(key);
        _liveRevision++;
        ModEntry.LogOnce("STRAT demat fail-closed record=" + RecordIdText(kind, id) + " ships=" + dropped.ToString(CultureInfo.InvariantCulture));
    }

    private void RollbackMaterializeJob(GameRoot game, MaterializeJob job)
    {
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            Ship s = job.Spawned[i].Ship;
            try
            {
                if (s.ExistsInSim(game.Sim))
                {
                    game.Sim.Ships.Remove(s, dispose: true, handleLostShip: false);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT materialize rollback error record=" + RecordIdText(job.Kind, job.Id)
                    + " ship=" + job.Spawned[i].Record.Id.ToString(CultureInfo.InvariantCulture)
                    + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        ModEntry.LogOnce("STRAT materialize error record=" + RecordIdText(job.Kind, job.Id) + " rolled back");
    }

    private void CommitMaterializeJob(GameRoot game, StrategyState strategy, MaterializeJob job)
    {
        List<ShipRecord>? currentUnitShips = FindRecordShips(strategy, job.Kind, job.Id);
        int bound = 0;
        Ship? firstBound = null;
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            ShipRecord rec = job.Spawned[i].Record;
            Ship ship = job.Spawned[i].Ship;
            if (currentUnitShips == null || !currentUnitShips.Contains(rec))
            {
                // h1 major: the record was lost while the job was in flight; never bind it as pinned.
                try
                {
                    if (ship.ExistsInSim(game.Sim)) game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT materialize orphan cleanup error: " + ex.GetType().Name + ": " + ex.Message);
                }
                continue;
            }
            bool deadShip;
            try
            {
                deadShip = ship == null || ship.IsDisposed || !ship.ExistsInSim(game.Sim) || IsJunkShip(ship);
            }
            catch
            {
                deadShip = true;
            }
            if (deadShip)
            {
                // T30: a ship that died/disposed during the multi-frame job must never be bound as pinned.
                try
                {
                    if (ship != null && ship.ExistsInSim(game.Sim)) game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT materialize dead cleanup error: " + ex.GetType().Name + ": " + ex.Message);
                }
                // Bugfix (iceman-01 major): the dead spawned ship's record must be lost like any other
                // ship (event + removal from the unit); otherwise it stayed in currentUnitShips forever
                // as an unbound, unpinned ghost.
                StrategySim.NotifyShipLost(strategy, rec.Id, strategy.Tick, rec.Position);
                continue;
            }
            if (job.Spawned[i].Blueprint)
            {
                StrategyAdapter.CaptureSummary(ship, rec, captureCargo: job.Convoy == null);
            }
            _shipsByRecordId[rec.Id] = ship;
            _bindings[rec.Id] = new LiveRecordBinding
            {
                ShipRecordId = rec.Id,
                Record = rec,
                Fleet = job.Fleet,
                Convoy = job.Convoy,
                IsLead = bound == 0,
                MaterializedUnitKey = job.Fleet != null
                    ? RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, job.Fleet.Id)
                    : job.Convoy != null ? RealBattleTracker.UnitKey(StrategyRecordKind.Convoy, job.Convoy.Id) : null
            };
            rec.IsPinned = true;
            rec.Position = StrategyInitializer.ClampToDisk(new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y), job.MaxR);
            StrategyAdapter.SyncOwner(ship, rec, job.Kind, job.Id);
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
            if (firstBound == null)
            {
                firstBound = ship;
            }
            bound++;
        }
        _failedMaterializations.Remove(MaterializationPlanner.Key(job.Kind, job.Id));
        _commandTargets.Remove(MaterializationPlanner.Key(job.Kind, job.Id));
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - job.StartedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        string firstPlayer = firstBound != null ? firstBound.Metadata.PlayerIndex.ToString(CultureInfo.InvariantCulture) : "?";
        bool blueprintFallback = false;
        for (int i = 0; i < job.Spawned.Count; i++)
        {
            if (job.Spawned[i].Blueprint) { blueprintFallback = true; break; }
        }
        if (blueprintFallback)
        {
            float hp = job.Ships.Count > 0 ? job.Ships[0].HealthFraction : 1f;
            ModEntry.Log("STRAT materialize fallback record=" + RecordIdText(job.Kind, job.Id)
                + " hp=" + hp.ToString("0.000", CultureInfo.InvariantCulture));
        }
        if (_roundtripCheckedCount > 0)
        {
            ModEntry.LogOnce("STRAT roundtrip summary checked=" + _roundtripCheckedCount.ToString(CultureInfo.InvariantCulture)
                + " errors=" + _roundtripErrorCount.ToString(CultureInfo.InvariantCulture));
        }
        if (job.Spanned)
        {
            ModEntry.Log("STRAT job done record=" + RecordIdText(job.Kind, job.Id)
                + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
        }
        ModEntry.Log("STRAT materialize record=" + RecordIdText(job.Kind, job.Id)
            + " ships=" + bound.ToString(CultureInfo.InvariantCulture)
            + " spawned=" + job.Spawned.Count.ToString(CultureInfo.InvariantCulture)
            + " restored=" + job.Restored.ToString(CultureInfo.InvariantCulture)
            + " player=" + firstPlayer
            + " ms=" + ms.ToString("0.0", CultureInfo.InvariantCulture));
    }

    /// <summary>H1-M1/H4-B1: finish an in-flight materialization job synchronously before saving/Bind.</summary>
    private void FlushJobs(GameRoot? game, StrategyState strategy)
    {
        if (game == null) return;
        _stationLod.FlushJobs(game, strategy, _anchors);
        int guard = 0;
        while (_dematJob != null && guard++ < 100000)
        {
            StrategyRecordKind dematKind = _dematJob.Kind;
            int dematId = _dematJob.Id;
            try
            {
                if (!AdvanceDematerializeJob(game, strategy, double.MaxValue, out bool inProgress) && inProgress)
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                // iceman-01: a throwing demat must not abort save/Bind before the state is flushed.
                _dematJob = null;
                double crashNow = game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
                ModEntry.LogOnce("STRAT demat error record=" + RecordIdText(dematKind, dematId) + ": " + ex.GetType().Name + ": " + ex.Message);
                RecordDematerializeFailure(game, strategy, dematKind, dematId, crashNow);
                break;
            }
        }
        guard = 0;
        while (_matJob != null && guard++ < 100000)
        {
            StrategyRecordKind jobKind = _matJob.Kind;
            int jobId = _matJob.Id;
            bool ok;
            string failReason;
            bool inProgress;
            try
            {
                ok = AdvanceMaterializeJob(game, strategy, double.MaxValue, out failReason, out inProgress);
            }
            catch (Exception ex)
            {
                // T30: wrap job advancement so one broken record cannot crash the save preparation.
                failReason = ex.GetType().Name + ": " + ex.Message;
                inProgress = false;
                try
                {
                    if (_matJob != null)
                    {
                        RollbackMaterializeJob(game, _matJob);
                    }
                }
                catch (Exception rollbackEx)
                {
                    ModEntry.LogOnce("STRAT job error rollback record=" + RecordIdText(jobKind, jobId) + ": " + rollbackEx.Message);
                }
                _matJob = null;
                ok = false;
            }
            if (!ok && !inProgress)
            {
                double now = game.Sim != null ? game.Sim.LogicalTime.Seconds : 0.0;
                ModEntry.LogOnce("STRAT job failed record=" + RecordIdText(jobKind, jobId) + " " + failReason);
                HandleMaterializeFailure(strategy, jobKind, jobId, failReason, now);
            }
        }
    }

    /// <summary>Refresh positions of live materialized ships and their records/units (every frame).</summary>
    private void SyncLivePositions(float maxR)
    {
        if (_bindings.Count == 0)
        {
            return;
        }
        bool moved = false;
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding binding = kv.Value;
            if (binding.Record == null) continue;
            if (!_shipsByRecordId.TryGetValue(kv.Key, out Ship? ship) || ship == null) continue;
            WorldVector2 pos;
            try
            {
                if (ship.IsDisposed || IsJunkShip(ship)) continue;
                Vector2 c = ship.WorldCenter;
                pos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                continue;
            }
            if (pos.X != binding.Record.Position.X || pos.Y != binding.Record.Position.Y)
            {
                moved = true;
            }
            binding.Record.Position = pos;
            if (binding.Fleet != null)
            {
                StrategyAdapter.SyncOwner(ship, binding.Record, StrategyRecordKind.Fleet, binding.Fleet.Id);
            }
            else if (binding.Convoy != null)
            {
                StrategyAdapter.SyncOwner(ship, binding.Record, StrategyRecordKind.Convoy, binding.Convoy.Id);
            }
            if (binding.IsLead)
            {
                if (binding.Fleet != null) binding.Fleet.Position = pos;
                else if (binding.Convoy != null) binding.Convoy.Position = pos;
            }
        }
        if (moved)
        {
            _liveRevision++;
        }
    }

    /// <summary>All ships of the record are already live: normalize flags/positions and bindings.</summary>
    private void NormalizeLiveRecord(GameRoot game, List<ShipRecord> ships, FleetRecord? fleetRec, ConvoyRecord? convoyRec, float maxR)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord rec = ships[i];
            if (!_shipsByRecordId.TryGetValue(rec.Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            rec.IsPinned = true;
            rec.StateBytes = null;
            rec.StateBytesVersion = 0;
            WorldVector2 pos;
            try
            {
                Vector2 c = ship.WorldCenter;
                pos = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                pos = rec.Position;
            }
            rec.Position = pos;
            if (fleetRec != null) StrategyAdapter.SyncOwner(ship, rec, StrategyRecordKind.Fleet, fleetRec.Id);
            else if (convoyRec != null) StrategyAdapter.SyncOwner(ship, rec, StrategyRecordKind.Convoy, convoyRec.Id);
            _bindings[rec.Id] = new LiveRecordBinding
            {
                ShipRecordId = rec.Id,
                Record = rec,
                Fleet = fleetRec,
                Convoy = convoyRec,
                IsLead = i == 0,
                MaterializedUnitKey = fleetRec != null
                    ? RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, fleetRec.Id)
                    : convoyRec != null ? RealBattleTracker.UnitKey(StrategyRecordKind.Convoy, convoyRec.Id) : null
            };
            if (i == 0)
            {
                if (fleetRec != null) fleetRec.Position = pos;
                else if (convoyRec != null) convoyRec.Position = pos;
            }
        }
    }

    private void DematerializeRecord(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, double now)
    {
        if (_dematJob != null)
        {
            return; // one dematerialization job at a time; planner marks it busy
        }
        List<ShipRecord>? ships = FindRecordShips(strategy, kind, recordId);
        if (ships == null)
        {
            return;
        }
        _dematJob = new DematerializeJob
        {
            Kind = kind,
            Id = recordId,
            // h1 major: stable snapshot so a concurrent NotifyShipsLost on the live unit cannot shift indices.
            Ships = new List<ShipRecord>(ships),
            MaxR = maxR,
            Now = now,
            StartedTs = System.Diagnostics.Stopwatch.GetTimestamp()
        };
        AdvanceDematerializeJob(game, strategy, StrategyRuntimeRules.DematerializationFrameBudgetMs, out _);
    }

    private static List<ShipRecord>? FindRecordShips(StrategyState strategy, StrategyRecordKind kind, int recordId)
    {
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == recordId) return strategy.Fleets[i].Ships;
            return null;
        }
        if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == recordId) return strategy.Convoys[i].Ships;
            return null;
        }
        return null;
    }

    /// <summary>Advances the in-flight dematerialization job under the 6 ms per-frame budget.</summary>
    private bool AdvanceDematerializeJob(GameRoot game, StrategyState strategy, double budgetMs, out bool inProgress)
    {
        inProgress = false;
        DematerializeJob? job = _dematJob;
        if (job == null) return true;
        long dematKey = MaterializationPlanner.Key(job.Kind, job.Id);
        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int frameProcessed = 0;
        List<ShipRecord>? liveUnitShips = FindRecordShips(strategy, job.Kind, job.Id);
        while (job.NextIndex < job.Ships.Count)
        {
            ShipRecord record = job.Ships[job.NextIndex];
            job.NextIndex++;
            if (liveUnitShips == null || !liveUnitShips.Contains(record))
            {
                continue; // record lost while the job was in flight
            }
            if (!_shipsByRecordId.TryGetValue(record.Id, out Ship? ship) || ship == null)
            {
                continue;
            }
            try
            {
                // H6-3: boost is not serialized; a forced snapshot cancel restores shields first.
                double dematNow = game.Sim != null ? game.Sim.LogicalTime.Seconds : job.Now;
                BoostManager.PrepareForSnapshot(ship, dematNow);
                StrategyAdapter.ClearAttackTargetForSnapshot(ship);
                string encodedBytes = StrategyAdapter.EncodeShipState(ship, out int rawBytes);
                job.Encoded.Add((record, ship, encodedBytes, rawBytes));
                frameProcessed++;
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT capture error record=" + RecordIdText(job.Kind, job.Id) + " ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
                _dematJob = null;
                double failNow = game.Sim != null ? game.Sim.LogicalTime.Seconds : job.Now;
                RecordDematerializeFailure(game, strategy, job.Kind, job.Id, failNow);
                return false;
            }
            double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - frameStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (StrategyRuntimeRules.FrameBudgetExceeded(elapsedMs, budgetMs, frameProcessed))
            {
                inProgress = true;
                ModEntry.LogOnce("STRAT job continue demat record=" + RecordIdText(job.Kind, job.Id) + " ships=" + job.Ships.Count.ToString(CultureInfo.InvariantCulture));
                return false;
            }
        }
        if (!CommitDematerializeJob(game, strategy, job))
        {
            return false;
        }
        _dematJob = null;
        return true;
    }

    /// <summary>7.7-prep (03-B4): remove from the sim before mutating the record/bindings, with a
    /// per-ship try/catch so a failed Remove never leaves a live ship with a demat snapshot record.</summary>
    private bool CommitDematerializeJob(GameRoot game, StrategyState strategy, DematerializeJob job)
    {
        long dematKey = MaterializationPlanner.Key(job.Kind, job.Id);
        if (job.Encoded.Count == 0)
        {
            ClearNonLivePins(job.Ships);
            _failedMaterializations.Remove(dematKey);
            _failedDematerializations.Remove(dematKey);
            _dematFailureCounts.Remove(dematKey);
            _commandTargets.Remove(dematKey);
            return true;
        }
        int removed = 0;
        long bytes = 0;
        long rawTotal = 0;
        WorldVector2? unitPosition = null;
        for (int i = 0; i < job.Encoded.Count; i++)
        {
            ShipRecord record = job.Encoded[i].Record;
            Ship ship = job.Encoded[i].Ship;
            try
            {
                if (ship.ExistsInSim(game.Sim))
                {
                    // Existing remove contract: dispose:false, handleLostShip:false.
                    game.Sim.Ships.Remove(ship, dispose: false, handleLostShip: false);
                    removed++;
                }
                record.StateBytes = job.Encoded[i].Bytes;
                record.StateBytesVersion = StrategyConstants.MaxStateBytesVersion;
                bytes += job.Encoded[i].Bytes.Length;
                rawTotal += job.Encoded[i].Raw;
                StrategyAdapter.CaptureSummary(ship, record, captureCargo: job.Kind != StrategyRecordKind.Convoy);
                record.Position = StrategyInitializer.ClampToDisk(record.Position, job.MaxR);
                if (unitPosition == null) unitPosition = record.Position;
                record.IsPinned = false;
                _shipsByRecordId.Remove(record.Id);
                _bindings.Remove(record.Id);
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT demat commit error record=" + RecordIdText(job.Kind, job.Id) + " ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
                // Review round 2 minor: Remove may have thrown after the ship was actually removed.
                // If the ship is gone from the sim, finish the registry/record cleanup so SyncRegistry
                // never treats it as a live ship loss; if it is still alive, leave the record intact.
                bool goneFromSim = false;
                try { goneFromSim = !ship.ExistsInSim(game.Sim); } catch { }
                if (goneFromSim)
                {
                    try
                    {
                        record.StateBytes = job.Encoded[i].Bytes;
                        record.StateBytesVersion = StrategyConstants.MaxStateBytesVersion;
                        record.IsPinned = false;
                        _shipsByRecordId.Remove(record.Id);
                        _bindings.Remove(record.Id);
                    }
                    catch (Exception cleanEx)
                    {
                        ModEntry.LogOnce("STRAT demat commit cleanup error record=" + RecordIdText(job.Kind, job.Id) + " ship=" + record.Id + ": " + cleanEx.GetType().Name + ": " + cleanEx.Message);
                    }
                }
                _dematJob = null;
                double failNow = game.Sim != null ? game.Sim.LogicalTime.Seconds : job.Now;
                RecordDematerializeFailure(game, strategy, job.Kind, job.Id, failNow);
                return false;
            }
        }
        ClearNonLivePins(job.Ships);
        _failedMaterializations.Remove(dematKey);
        _failedDematerializations.Remove(dematKey);
        _dematFailureCounts.Remove(dematKey);
        _commandTargets.Remove(dematKey);
        if (unitPosition.HasValue)
        {
            if (job.Kind == StrategyRecordKind.Fleet)
            {
                for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == job.Id) { strategy.Fleets[i].Position = unitPosition.Value; break; }
            }
            else if (job.Kind == StrategyRecordKind.Convoy)
            {
                for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == job.Id) { strategy.Convoys[i].Position = unitPosition.Value; break; }
            }
        }
        if (removed > 0)
        {
            double dematMs = (System.Diagnostics.Stopwatch.GetTimestamp() - job.StartedTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModEntry.Log("STRAT dematerialize record=" + RecordIdText(job.Kind, job.Id)
                + " ships=" + removed.ToString(CultureInfo.InvariantCulture)
                + " bytes=" + bytes.ToString(CultureInfo.InvariantCulture)
                + " raw=" + rawTotal.ToString(CultureInfo.InvariantCulture)
                + " ms=" + dematMs.ToString("0.0", CultureInfo.InvariantCulture));
        }
        return true;
    }

    /// <summary>Clears IsPinned on ship records that have no live Ship behind them (snapshot-only or ghost).</summary>
    private void ClearNonLivePins(List<ShipRecord> ships)
    {
        for (int i = 0; i < ships.Count; i++)
        {
            ShipRecord record = ships[i];
            if (!_shipsByRecordId.ContainsKey(record.Id))
            {
                record.IsPinned = false;
            }
        }
    }

    /// <summary>
    /// Half-live records (some ships live, some snapshot-only) cannot be materialized whole and would
    /// stay stuck near the player: dematerialize the live part so the record becomes a complete snapshot
    /// and can be rematerialized as a whole later.
    /// </summary>
    private bool DematerializeMixedRecords(GameRoot game, StrategyState strategy, float maxR, double now, HashSet<long> pendingKeys, HashSet<long> breakingKeys, HashSet<long> busyKeys)
    {
        if (_shipsByRecordId.Count == 0 || _dematJob != null)
        {
            return false;
        }
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
            if (!StrategyRuntimeRules.ShouldDematerializeMixed(IsMixedRegistry(fleet.Ships), pendingKeys.Contains(key) && !breakingKeys.Contains(key), busyKeys.Contains(key)))
            {
                continue;
            }
            // Review 018: a record in backoff must not block the other mixed records of this pass.
            _lastMixedDematKey = key;
            if (DematerializeMixedUnit(game, strategy, StrategyRecordKind.Fleet, fleet.Id, maxR, now))
            {
                return true; // 018 (F45): at most one record per 0.25 s pass (same budget rule as normal demat)
            }
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
            if (!StrategyRuntimeRules.ShouldDematerializeMixed(IsMixedRegistry(convoy.Ships), pendingKeys.Contains(key) && !breakingKeys.Contains(key), busyKeys.Contains(key)))
            {
                continue;
            }
            _lastMixedDematKey = key;
            if (DematerializeMixedUnit(game, strategy, StrategyRecordKind.Convoy, convoy.Id, maxR, now))
            {
                return true;
            }
        }
        return false;
    }

    private bool IsMixedRegistry(List<ShipRecord> ships)
    {
        int live = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            if (_shipsByRecordId.ContainsKey(ships[i].Id))
            {
                live++;
            }
        }
        return live > 0 && live < ships.Count;
    }

    private bool DematerializeMixedUnit(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int recordId, float maxR, double now)
    {
        long key = MaterializationPlanner.Key(kind, recordId);
        if (_failedDematerializations.TryGetValue(key, out double retryAt) && now < retryAt)
        {
            return false;
        }
        if (_dematJob != null || FindRecordShips(strategy, kind, recordId) == null)
        {
            return false;
        }
        DematerializeRecord(game, strategy, kind, recordId, maxR, now);
        return true;
    }

    private void AdoptExisting(GameRoot game, StrategyState strategy, float maxR)
    {
        var existing = new List<Ship>(game.Sim.Ships);
        var cleanup = new List<Ship>();
        int adopted = 0;
        foreach (Ship ship in existing)
        {
            if (ship.Tags == null || ship.Tags.Count == 0)
            {
                continue;
            }
            int shipRecordId = -1;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out int parsed))
                {
                    shipRecordId = parsed;
                    break;
                }
            }
            if (shipRecordId < 0)
            {
                continue;
            }
            bool isJunk = IsJunkShip(ship);
            bool shipAlive;
            try
            {
                shipAlive = !ship.IsDisposed && ship.ExistsInSim(game.Sim);
            }
            catch
            {
                shipAlive = false;
            }
            ShipRecord? record = isJunk ? null : StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
            bool recordFound = record != null;
            bool mappedSame = false;
            bool mappedAlive = false;
            if (_shipsByRecordId.TryGetValue(shipRecordId, out Ship? mapped))
            {
                if (ReferenceEquals(mapped, ship))
                {
                    mappedSame = true;
                }
                else
                {
                    try
                    {
                        mappedAlive = mapped != null && !mapped.IsDisposed && mapped.ExistsInSim(game.Sim) && !IsJunkShip(mapped);
                    }
                    catch
                    {
                        mappedAlive = false;
                    }
                }
            }
            AdoptDecision decision = StrategyLifecycleRules.ClassifyAdopt(
                isJunk: isJunk,
                hasOurTag: true,
                recordFound: recordFound,
                mappedSameShip: mappedSame,
                mappedAlive: mappedAlive,
                shipAlive: shipAlive);
            if (decision == AdoptDecision.StripTagAndKeep)
            {
                // A destroyed/reduced ship left as junk must survive as a world wreck, not be adopted
                // as a live strategic ship nor deleted as stale on the next load. H2-m2: if the junk
                // still maps to a strategic ship record, report it lost before stripping the tag so
                // the record cannot "resurrect" from its blueprint/summary.
                ShipRecord? lostRecord = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out _);
                if (StrategyLifecycleRules.ShouldNotifyLostOnStrip(lostRecord != null))
                {
                    // 018 (F66): if the disposed ship cannot be read, report the loss at the record's last
                    // known position instead of the world origin (0, 0).
                    WorldVector2 junkPos = lostRecord != null ? lostRecord.Position : default;
                    try { junkPos = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y); }
                    catch (Exception ex)
                    {
                        ModEntry.LogOnce("STRAT junk position error ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                    }
                    StrategySim.NotifyShipLost(strategy, shipRecordId, strategy.Tick, junkPos);
                    ModEntry.LogOnce("STRAT adopt junk lost ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture));
                }
                StripOurTags(ship);
                continue;
            }
            if (decision == AdoptDecision.Skip)
            {
                continue;
            }
            if (decision == AdoptDecision.CleanupStale)
            {
                cleanup.Add(ship);
                continue;
            }
            if (record == null)
            {
                continue;
            }
            _shipsByRecordId[shipRecordId] = ship;
            record.IsPinned = true;
            // The live ship carries its full state: drop any snapshot bytes and sync the record position
            // so the planner/prune see the adopted ship where it actually is.
            record.StateBytes = null;
            record.StateBytesVersion = 0;
            FleetRecord? fleet = null;
            ConvoyRecord? convoy = null;
            StrategyRecordKind ownerKind = StrategyRecordKind.Fleet;
            int ownerId = 0;
            if (StrategyAdapter.TryFindOwnerKey(strategy, shipRecordId, out ownerKind, out ownerId))
            {
                TryFindUnit(strategy, ownerKind, ownerId, out fleet, out convoy);
            }
            StrategyAdapter.SyncOwner(ship, record, ownerKind, ownerId);
            try
            {
                Vector2 c = ship.WorldCenter;
                record.Position = StrategyInitializer.ClampToDisk(new WorldVector2(c.X, c.Y), maxR);
            }
            catch
            {
                // Keep the saved record position when the ship cannot be read.
            }
            bool isLead = !HasLeadBinding(fleet, convoy);
            _bindings[shipRecordId] = new LiveRecordBinding
            {
                ShipRecordId = shipRecordId,
                Record = record,
                Fleet = fleet,
                Convoy = convoy,
                IsLead = isLead,
                MaterializedUnitKey = fleet != null
                    ? RealBattleTracker.UnitKey(StrategyRecordKind.Fleet, fleet.Id)
                    : convoy != null ? RealBattleTracker.UnitKey(StrategyRecordKind.Convoy, convoy.Id) : null
            };
            if (isLead)
            {
                if (fleet != null) fleet.Position = record.Position;
                else if (convoy != null) convoy.Position = record.Position;
            }
            adopted++;
        }
        // Lead ship is deterministic regardless of Sim.Ships enumeration order: ships[0] if live,
        // otherwise the smallest live ShipRecord.Id of the unit.
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            AssignUnitLead(strategy.Fleets[i].Ships, strategy.Fleets[i], null);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            AssignUnitLead(strategy.Convoys[i].Ships, null, strategy.Convoys[i]);
        }
        int stale = 0;
        for (int i = 0; i < cleanup.Count; i++)
        {
            Ship ship = cleanup[i];
            if (!ship.ExistsInSim(game.Sim))
            {
                continue;
            }
            try
            {
                game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                stale++;
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT adopt cleanup error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        if (adopted > 0 || stale > 0)
        {
            ModEntry.Log("STRAT adopt tagged=" + adopted.ToString(CultureInfo.InvariantCulture) + " stale=" + stale.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static bool TryFindUnit(StrategyState strategy, StrategyRecordKind kind, int id, out FleetRecord? fleet, out ConvoyRecord? convoy)
    {
        fleet = null;
        convoy = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id)
                {
                    fleet = strategy.Fleets[i];
                    return true;
                }
            }
            return false;
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            if (strategy.Convoys[i].Id == id)
            {
                convoy = strategy.Convoys[i];
                return true;
            }
        }
        return false;
    }

    private bool HasLeadBinding(FleetRecord? fleet, ConvoyRecord? convoy)
    {
        if (fleet == null && convoy == null) return false;
        foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
        {
            LiveRecordBinding b = kv.Value;
            if (!b.IsLead) continue;
            if (fleet != null && ReferenceEquals(b.Fleet, fleet)) return true;
            if (convoy != null && ReferenceEquals(b.Convoy, convoy)) return true;
        }
        return false;
    }

    /// <summary>If the lead ship of a unit was lost, promote the deterministic next live ship.</summary>
    private void PromoteLead(FleetRecord? fleet, ConvoyRecord? convoy)
    {
        if (fleet != null) AssignUnitLead(fleet.Ships, fleet, null);
        else if (convoy != null) AssignUnitLead(convoy.Ships, null, convoy);
    }

    /// <summary>
    /// Deterministic per-unit lead: ships[0] when live, otherwise the smallest live ShipRecord.Id.
    /// Updates binding.IsLead flags and the unit position from the lead record.
    /// </summary>
    private void AssignUnitLead(List<ShipRecord> ships, FleetRecord? fleet, ConvoyRecord? convoy)
    {
        int leadId = 0;
        LiveRecordBinding? lead = null;
        for (int i = 0; i < ships.Count; i++)
        {
            int id = ships[i].Id;
            if (_shipsByRecordId.ContainsKey(id) && _bindings.TryGetValue(id, out LiveRecordBinding? binding) && binding != null)
            {
                leadId = id;
                lead = binding;
                break;
            }
        }
        for (int i = 0; i < ships.Count; i++)
        {
            if (_bindings.TryGetValue(ships[i].Id, out LiveRecordBinding? binding) && binding != null)
            {
                binding.IsLead = leadId != 0 && ships[i].Id == leadId;
            }
        }
        if (lead != null && lead.Record != null)
        {
            if (fleet != null) fleet.Position = lead.Record.Position;
            else if (convoy != null) convoy.Position = lead.Record.Position;
        }
    }

    private void SyncRegistry(GameRoot game, GlobalWarSaveState state, StrategyState strategy)
    {
        Func<string, float> strengthOf = key => UnitStrength(strategy, key);
        Func<string, int> factionOf = key => UnitFaction(strategy, key);
        // H1-B2 review blocker: battles must be synced every frame (not only when a ship died).
        // Materialized keys include units whose ships die this frame: a wipe is resolved by
        // CloseForWipedUnits BEFORE Sync may treat the pair as separated.
        List<RealBattleResolution> resolutions;
        if (_battles.ActiveCount > 0 || strategy.PendingPairs.Count > 0)
        {
            _materializedKeys.Clear();
            foreach (KeyValuePair<int, LiveRecordBinding> kv in _bindings)
            {
                string? unitKey = kv.Value.MaterializedUnitKey;
                if (unitKey != null) _materializedKeys.Add(unitKey);
            }
            // 7.5: materialized stations participate in real battles under S<id>.
            _stationLod.AppendMaterializedKeys(_materializedKeys);
            // 7.6: silent-close set = pairs Core already closed by zone break + pairs still breaking
            // (PendingBreaks): as soon as one side is dematerialized the tracker must drop the battle
            // silently instead of resolving a draw "separated" before the other side is dematerialized.
            _silentPairsScratch.Clear();
            foreach (string brokenPair in _brokenPairsScratch) _silentPairsScratch.Add(brokenPair);
            if (strategy.PendingBreaks != null)
            {
                for (int i = 0; i < strategy.PendingBreaks.Count; i++)
                {
                    string breakingPair = strategy.PendingBreaks[i];
                    if (!string.IsNullOrEmpty(breakingPair)) _silentPairsScratch.Add(breakingPair);
                }
            }
            resolutions = _battles.Sync(strategy, _materializedKeys, strengthOf, factionOf, _silentPairsScratch);
        }
        else
        {
            resolutions = new List<RealBattleResolution>();
        }
        _brokenPairsScratch.Clear();
        _silentPairsScratch.Clear();
        List<int>? dead = null;
        foreach (KeyValuePair<int, Ship> kv in _shipsByRecordId)
        {
            Ship ship = kv.Value;
            if (!ship.ExistsInSim(game.Sim) || ship.IsDisposed || IsJunkShip(ship))
            {
                dead ??= new List<int>();
                dead.Add(kv.Key);
            }
        }
        if (dead == null)
        {
            ApplyRealBattleResolutions(strategy, state.World!, resolutions);
            UpdateBattleProbe(strategy, state.World != null ? state.World.RadiusMeters : 0f);
            return;
        }
        // Deterministic order: several ships lost in one frame must produce the same event IDs
        // and log order regardless of Dictionary enumeration order.
        dead.Sort();
        var losses = new List<ShipLoss>(dead.Count);
        var deadUnits = new Dictionary<int, string>();
        var deadFleets = new Dictionary<int, FleetRecord?>();
        var deadConvoys = new Dictionary<int, ConvoyRecord?>();
        var deadRecords = new Dictionary<int, ShipRecord?>();
        var deadPositions = new Dictionary<int, WorldVector2>();
        var deadOwnerKeys = new Dictionary<int, long>();
        var deadJunk = new Dictionary<int, bool>();
        foreach (int shipRecordId in dead)
        {
            Ship ship = _shipsByRecordId[shipRecordId];
            WorldVector2 pos = new WorldVector2(0f, 0f);
            try
            {
                pos = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y);
            }
            catch (Exception)
            {
                // Ship may already be disposed; position is informational only.
            }
            deadPositions[shipRecordId] = pos;
            FleetRecord? lostFleet = null;
            ConvoyRecord? lostConvoy = null;
            if (_bindings.TryGetValue(shipRecordId, out LiveRecordBinding? binding))
            {
                lostFleet = binding.Fleet;
                lostConvoy = binding.Convoy;
            }
            deadFleets[shipRecordId] = lostFleet;
            deadConvoys[shipRecordId] = lostConvoy;
            bool junk = IsJunkShip(ship);
            deadJunk[shipRecordId] = junk;
            // T33: use the live binding's record; scan only for orphaned tags without a binding.
            ShipRecord? record;
            string owner = "";
            if (_bindings.TryGetValue(shipRecordId, out LiveRecordBinding? ownerBinding) && ownerBinding.Record != null)
            {
                record = ownerBinding.Record;
            }
            else
            {
                record = StrategyAdapter.FindShipRecord(strategy, shipRecordId, out owner);
            }
            deadRecords[shipRecordId] = record;
            StrategyRecordKind ownerKind = StrategyRecordKind.Fleet;
            int ownerId = 0;
            bool hasOwner = false;
            if (lostFleet != null)
            {
                ownerKind = StrategyRecordKind.Fleet;
                ownerId = lostFleet.Id;
                hasOwner = true;
            }
            else if (lostConvoy != null)
            {
                ownerKind = StrategyRecordKind.Convoy;
                ownerId = lostConvoy.Id;
                hasOwner = true;
            }
            else if (!string.IsNullOrEmpty(owner) && owner.Length > 1
                && int.TryParse(owner.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId))
            {
                ownerKind = owner[0] == 'C' ? StrategyRecordKind.Convoy : StrategyRecordKind.Fleet;
                ownerId = parsedId;
                hasOwner = true;
            }
            if (hasOwner)
            {
                string unitKey = RealBattleTracker.UnitKey(ownerKind, ownerId);
                deadUnits[shipRecordId] = unitKey;
                deadOwnerKeys[shipRecordId] = MaterializationPlanner.Key(ownerKind, ownerId);
            }
            // H1-n2/H2-M5 + T51: player action only when the LOCAL player actually dealt the last damage
            // (tracked via Part.OnHealthChanged -> DamageAttribution), not merely because a ship died nearby.
            if (record != null && state.World != null && float.IsFinite(pos.X) && float.IsFinite(pos.Y)
                && IsNearLocalPlayerShip(game, pos)
                && DamageAttribution.WasLastDamagedBy(ship, game.LocalPlayerIndex))
            {
                int playerFaction = state.World.PlayerFactionId;
                int faction = record.FactionId;
                if (faction != playerFaction && GlobalWar.Core.Factions.FactionModel.IsKnown(faction))
                {
                    StrategySim.RecordPlayerAction(strategy, state.World, GlobalWar.Core.Factions.PlayerActionKind.AttackedFaction, faction, pos, strategy.Tick);
                    ModEntry.Log("STRAT player-action kind=AttackedFaction faction=" + faction.ToString(CultureInfo.InvariantCulture)
                        + " ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture));
                }
            }
            losses.Add(new ShipLoss(shipRecordId, pos));
        }
        // H1-B2: resolve finished battles while both units still exist (ResolveRealBattle contract),
        // then remove ships via the batch API.
        for (int i = 0; i < dead.Count; i++)
        {
            if (deadUnits.TryGetValue(dead[i], out string? unitKey) && unitKey != null)
            {
                _battles.RecordLoss(unitKey);
            }
        }
        var wipedUnits = new List<string>();
        var deadPerUnit = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < dead.Count; i++)
        {
            if (!deadUnits.TryGetValue(dead[i], out string? unitKey) || unitKey == null) continue;
            deadPerUnit.TryGetValue(unitKey, out int count);
            deadPerUnit[unitKey] = count + 1;
        }
        foreach (KeyValuePair<string, int> kv in deadPerUnit)
        {
            int unitShips = UnitShipCount(strategy, kv.Key);
            if (unitShips > 0 && kv.Value >= unitShips)
            {
                wipedUnits.Add(kv.Key);
            }
        }
        wipedUnits.Sort(StringComparer.Ordinal);
        if (wipedUnits.Count > 0)
        {
            resolutions.AddRange(_battles.CloseForWipedUnits(wipedUnits, strengthOf));
        }
        ApplyRealBattleResolutions(strategy, state.World!, resolutions);
        StrategySim.NotifyShipsLost(strategy, losses, strategy.Tick);
        for (int i = 0; i < dead.Count; i++)
        {
            int shipRecordId = dead[i];
            Ship ship = _shipsByRecordId[shipRecordId];
            WorldVector2 pos = deadPositions[shipRecordId];
            _shipsByRecordId.Remove(shipRecordId);
            FleetRecord? lostFleet = deadFleets[shipRecordId];
            ConvoyRecord? lostConvoy = deadConvoys[shipRecordId];
            _bindings.Remove(shipRecordId);
            bool junk = deadJunk[shipRecordId];
            if (junk)
            {
                // Keep the wreck in the world as a plain debris ship (radar shows it as Wreck).
                StripOurTags(ship);
            }
            ShipRecord? record = deadRecords[shipRecordId];
            if (record != null)
            {
                record.IsPinned = false;
            }
            if (deadOwnerKeys.TryGetValue(shipRecordId, out long ownerKey))
            {
                _failedMaterializations.Remove(ownerKey);
                _commandTargets.Remove(ownerKey);
                _commandProgress.Remove(ownerKey);
            }
            if (lostFleet != null || lostConvoy != null)
            {
                PromoteLead(lostFleet, lostConvoy);
            }
            ModEntry.Log("STRAT shiplost ship=" + shipRecordId.ToString(CultureInfo.InvariantCulture)
                + " tick=" + strategy.Tick.ToString(CultureInfo.InvariantCulture)
                + (junk ? " reason=junk" : ""));
        }
        UpdateBattleProbe(strategy, state.World != null ? state.World.RadiusMeters : 0f);
        _liveRevision++;
    }

    /// <summary>7.7 G2 battle probe: starts after both sides are materialized and tracked by
    /// RealBattleTracker (_battles.ActiveCount > 0), ends when the last pending pair resolved/closed or
    /// by the probe timeout. Materialization itself is excluded from the battle FPS metrics.</summary>
    private void UpdateBattleProbe(StrategyState strategy, float radius)
    {
        if (radius <= 0f)
        {
            return;
        }
        // 7.7-prep (02-B1): a timed/long scene probe owns the measurement; an incidental battle
        // must never supersede it. Battle scenes call ResetAll before starting, so they are unaffected.
        if (WorldPerfProbe.IsOtherStickyActive("battle"))
        {
            return;
        }
        if (_battles.ActiveCount > 0)
        {
            if (WorldPerfProbe.IsActive("battle"))
            {
                return;
            }
            if (_matJob != null)
            {
                // 7.7 G2: the tracker can see a partially spawned side while its MaterializeJob is
                // still running; start the battle probe only after both sides are fully materialized.
                return;
            }
            if (_battleProbeLatched)
            {
                return; // this battle's probe already ended (timeout/cancel): do not re-arm
            }
            if (_battleProbeBaseline < 0)
            {
                _battleProbeBaseline = WorldPerfProbe.CompletedCount("battle");
                WorldPerfProbe.BeginBattle("battle", radius);
                return;
            }
            // Probe ended without End("battle") being routed here (timeout/cancel): latch it.
            if (WorldPerfProbe.CompletedCount("battle") > _battleProbeBaseline)
            {
                _battleProbeLatched = true;
                return;
            }
            WorldPerfProbe.BeginBattle("battle", radius);
            return;
        }
        if (WorldPerfProbe.IsActive("battle") && strategy.PendingPairs.Count == 0)
        {
            WorldPerfProbe.End("battle", "closed");
        }
        if (_battles.ActiveCount == 0 && strategy.PendingPairs.Count == 0 && _battleProbeBaseline >= 0
            && !WorldPerfProbe.IsActive("battle"))
        {
            // Next battle (new pending pair) gets a fresh probe.
            _battleProbeBaseline = -1;
            _battleProbeLatched = false;
        }
    }

    private static void ApplyRealBattleResolutions(StrategyState strategy, WorldModel world, List<RealBattleResolution> resolutions)
    {
        // Bugfix (iceman-02 minor): fail closed with a log instead of an NRE when World is missing.
        if (world == null)
        {
            if (resolutions.Count > 0)
            {
                ModEntry.LogOnce("STRAT realbattle skip reason=no-world count=" + resolutions.Count.ToString(CultureInfo.InvariantCulture));
            }
            return;
        }
        var convoyAlerts = new List<ConvoyAlert>();
        for (int i = 0; i < resolutions.Count; i++)
        {
            RealBattleResolution r = resolutions[i];
            if (StrategySim.ResolveRealBattle(strategy, world, r.KindA, r.IdA, r.KindB, r.IdB, r.WinnerFaction, strategy.Tick, r.LostA, r.LostB, r.FactionA, r.FactionB, convoyAlerts))
            {
                ModEntry.Log("STRAT realbattle pair=" + r.PairKey
                    + " winner=" + r.WinnerFaction.ToString(CultureInfo.InvariantCulture)
                    + " lostA=" + r.LostA.ToString(CultureInfo.InvariantCulture)
                    + " lostB=" + r.LostB.ToString(CultureInfo.InvariantCulture)
                    + " reason=" + r.Reason);
            }
            else
            {
                // T57: a rejected resolution (unit gone/not pending) must be visible in the log, not silent.
                ModEntry.LogOnce("STRAT realbattle rejected pair=" + r.PairKey + " reason=resolve-false");
            }
        }
        // 8.3 Q71/Q80: robbery alerts raised by real battles reach the same patrol reaction as abstract ones.
        if (convoyAlerts.Count > 0)
        {
            ConvoyCycle.TickAlerts(strategy, convoyAlerts, strategy.Tick, strategy.Tuning ?? new StrategyTuning());
        }
        if (resolutions.Count > 0 && strategy.PendingPairs.Count == 0 && WorldPerfProbe.IsActive("battle"))
        {
            WorldPerfProbe.End("battle", "resolved");
        }
    }

    private static bool IsNearLocalPlayerShip(GameRoot game, WorldVector2 pos)
    {
        const float RadiusSq = 30_000f * 30_000f;
        if (game.Sim == null) return false;
        foreach (Ship ship in game.Sim.Ships)
        {
            try
            {
                if (ship == null || ship.IsDisposed || IsJunkShip(ship) || !ship.IsLocalPlayerShip) continue;
                Vector2 c = ship.WorldCenter;
                float dx = c.X - pos.X;
                float dy = c.Y - pos.Y;
                if (dx * dx + dy * dy <= RadiusSq) return true;
            }
            catch
            {
                // ignore disposed ship
            }
        }
        return false;
    }

    private static float UnitStrength(StrategyState strategy, string unitKey)
    {
        if (!StrategyUnitKey.TryParse(unitKey, out StrategyRecordKind kind, out int id)) return 0f;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) return AutoBattle.RawStrength(strategy.Fleets[i].Ships);
            }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) return AutoBattle.RawStrength(strategy.Convoys[i].Ships);
            }
        }
        else if (kind == StrategyRecordKind.Station)
        {
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                StationRecord station = strategy.Stations[i];
                if (station.Id == id) return StrategyRuntimeRules.StationBattleStrength(station.Health, station.DestroyedAtTick);
            }
        }
        return 0f;
    }

    private static int UnitFaction(StrategyState strategy, string unitKey)
    {
        return StrategySim.TryGetUnitFaction(strategy, unitKey);
    }

    private static int UnitShipCount(StrategyState strategy, string unitKey)
    {
        if (!StrategyUnitKey.TryParse(unitKey, out StrategyRecordKind kind, out int id)) return 0;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) return strategy.Fleets[i].Ships.Count;
            }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) return strategy.Convoys[i].Ships.Count;
            }
        }
        else if (kind == StrategyRecordKind.Station)
        {
            for (int i = 0; i < strategy.Stations.Count; i++)
            {
                if (strategy.Stations[i].Id == id) return 1;
            }
        }
        return 0;
    }

    private static bool IsJunkShip(Ship ship)
    {
        try
        {
            return ship.IsJunk;
        }
        catch
        {
            return false;
        }
    }

    private static void StripOurTags(Ship ship)
    {
        try
        {
            if (ship?.Tags == null || ship.Tags.Count == 0) return;
            List<ID<SimObjectSpawner>>? remove = null;
            foreach (ID<SimObjectSpawner> tag in ship.Tags)
            {
                if (StrategyAdapter.TryParseTag(tag.ToString(), out _) || StrategyAdapter.TryParseStationTag(tag.ToString(), out _))
                {
                    remove ??= new List<ID<SimObjectSpawner>>();
                    remove.Add(tag);
                }
            }
            if (remove != null)
            {
                for (int i = 0; i < remove.Count; i++) ship.Tags.Remove(remove[i]);
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT strip tag error: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void PruneStateBytes(StrategyState strategy)
    {
        // 1. Drop full state bytes for records far away from every anchor (summary stays).
        long total = 0;
        var candidates = new List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected, bool Priority)>();
        CollectBytesRecords(strategy, ref total, candidates);
        bool changed = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Protected)
            {
                continue;
            }
            if (candidates[i].Dist > StateRetentionMeters)
            {
                if (ClearBytes(strategy, candidates[i].Key))
                {
                    ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id)
                        + " reason=far hp=" + candidates[i].Hp.ToString("0.000", CultureInfo.InvariantCulture));
                    changed = true;
                }
            }
        }
        if (changed)
        {
            candidates.Clear();
            total = 0;
            CollectBytesRecords(strategy, ref total, candidates);
        }
        // 2. Enforce the total StateBytes budget: non-priority records go first (farthest first),
        // CoalitionA is only a priority and is pruned last (T29), hard-protected pinned/pending never.
        if (total <= StateBytesBudgetBytes)
        {
            if (changed)
            {
                _liveRevision++;
            }
            return;
        }
        candidates.Sort((a, b) => StrategyRuntimeRules.ComparePruneCandidates(a.Priority, a.Dist, a.Key, b.Priority, b.Dist, b.Key));
        long budget = total;
        for (int i = 0; i < candidates.Count && budget > StateBytesBudgetBytes; i++)
        {
            if (candidates[i].Protected)
            {
                continue;
            }
            if (ClearBytes(strategy, candidates[i].Key))
            {
                budget -= candidates[i].Bytes;
                changed = true;
                ModEntry.Log("STRAT state prune record=" + RecordLabel(candidates[i].Key, candidates[i].Id)
                    + " reason=cap hp=" + candidates[i].Hp.ToString("0.000", CultureInfo.InvariantCulture));
            }
        }
        if (changed)
        {
            // T67: pruned StateBytes change IntegrityHash-relevant state; bump the live revision.
            _liveRevision++;
        }
    }

    private void CollectBytesRecords(StrategyState strategy, ref long total, List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected, bool Priority)> candidates)
    {
        HashSet<long> pending = _collectPendingKeysScratch;
        BuildPendingKeySet(strategy, pending);
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Fleet, fleet.Id);
            bool priority = StrategyRules.IsCritical(fleet.FactionId);
            bool protectedRecord = StrategyRuntimeRules.IsProtectedFromPrune(StrategySim.IsPinned(fleet.Ships), pending.Contains(MaterializationPlanner.Key(fleet)), priority);
            AddShipsBytes(fleet.Ships, key, fleet.Id, fleet.Position, protectedRecord, priority, ref total, candidates);
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            long key = MaterializationPlanner.Key(StrategyRecordKind.Convoy, convoy.Id);
            bool priority = StrategyRules.IsCritical(convoy.FactionId);
            bool protectedRecord = StrategyRuntimeRules.IsProtectedFromPrune(StrategySim.IsPinned(convoy.Ships), pending.Contains(MaterializationPlanner.Key(convoy)), priority);
            AddShipsBytes(convoy.Ships, key, convoy.Id, convoy.Position, protectedRecord, priority, ref total, candidates);
        }
    }

    /// <summary>H6-1: pending real-battle pairs put every live ship of both units into combat (boost cancelled).</summary>
    private void NotifyAiCombatForPendingPairs(GameRoot game, StrategyState strategy, double now)
    {
        if (game.Sim == null || strategy.PendingPairs.Count == 0 || _shipsByRecordId.Count == 0)
        {
            return;
        }
        for (int i = 0; i < strategy.PendingPairs.Count; i++)
        {
            if (!StrategySim.TryParsePairKey(strategy.PendingPairs[i], out StrategyRecordKind kindA, out int idA, out StrategyRecordKind kindB, out int idB))
            {
                continue;
            }
            NotifyAiCombatForUnit(game, strategy, kindA, idA, now);
            NotifyAiCombatForUnit(game, strategy, kindB, idB, now);
        }
    }

    private void NotifyAiCombatForUnit(GameRoot game, StrategyState strategy, StrategyRecordKind kind, int id, double now)
    {
        if (kind == StrategyRecordKind.Station)
        {
            if (_stationLod.TryGetLiveShip(id, out Ship? stationShip) && stationShip != null)
            {
                try
                {
                    if (!stationShip.IsDisposed && stationShip.ExistsInSim(game.Sim) && !IsJunkShip(stationShip))
                    {
                        BoostManager.NotifyAiCombat(stationShip, now);
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("STRAT boost combat error station=" + id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            return;
        }
        List<ShipRecord>? ships = null;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++) if (strategy.Fleets[i].Id == id) { ships = strategy.Fleets[i].Ships; break; }
        }
        else if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++) if (strategy.Convoys[i].Id == id) { ships = strategy.Convoys[i].Ships; break; }
        }
        if (ships == null) return;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!_shipsByRecordId.TryGetValue(ships[i].Id, out Ship? ship) || ship == null) continue;
            try
            {
                if (!ship.IsDisposed && ship.ExistsInSim(game.Sim) && !IsJunkShip(ship))
                {
                    BoostManager.NotifyAiCombat(ship, now);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT boost combat error ship=" + ships[i].Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private readonly HashSet<long> _pendingKeyScratch = new HashSet<long>();
    private readonly HashSet<long> _collectPendingKeysScratch = new HashSet<long>();
    private readonly HashSet<long> _runPassPendingScratch = new HashSet<long>();

    /// <summary>Parses PendingPairs ("F12:C34") into long unit keys without per-pair Substring allocations.</summary>
    private static void BuildPendingKeySet(StrategyState strategy, HashSet<long> keys)
    {
        keys.Clear();
        if (strategy.PendingPairs == null) return;
        for (int i = 0; i < strategy.PendingPairs.Count; i++)
        {
            string pair = strategy.PendingPairs[i];
            if (string.IsNullOrEmpty(pair)) continue;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            if (TryParseUnitKeyLong(pair.AsSpan(0, colon), out long keyA)) keys.Add(keyA);
            if (TryParseUnitKeyLong(pair.AsSpan(colon + 1), out long keyB)) keys.Add(keyB);
        }
    }

    /// <summary>7.6: parses PendingBreaks pairs into long unit keys for PlannerRecord.IsBreaking.</summary>
    private static void BuildBreakingKeySet(StrategyState strategy, HashSet<long> keys)
    {
        keys.Clear();
        if (strategy.PendingBreaks == null || strategy.PendingBreaks.Count == 0) return;
        for (int i = 0; i < strategy.PendingBreaks.Count; i++)
        {
            string pair = strategy.PendingBreaks[i];
            if (string.IsNullOrEmpty(pair)) continue;
            int colon = pair.IndexOf(':');
            if (colon <= 1 || colon >= pair.Length - 1) continue;
            if (TryParseUnitKeyLong(pair.AsSpan(0, colon), out long keyA)) keys.Add(keyA);
            if (TryParseUnitKeyLong(pair.AsSpan(colon + 1), out long keyB)) keys.Add(keyB);
        }
    }

    private static bool TryGetUnitPosition(StrategyState strategy, StrategyRecordKind kind, int id, out WorldVector2 position)
    {
        position = default;
        if (kind == StrategyRecordKind.Fleet)
        {
            for (int i = 0; i < strategy.Fleets.Count; i++)
            {
                if (strategy.Fleets[i].Id == id) { position = strategy.Fleets[i].Position; return true; }
            }
            return false;
        }
        if (kind == StrategyRecordKind.Convoy)
        {
            for (int i = 0; i < strategy.Convoys.Count; i++)
            {
                if (strategy.Convoys[i].Id == id) { position = strategy.Convoys[i].Position; return true; }
            }
            return false;
        }
        return false;
    }

    private static bool TryParseUnitKeyLong(ReadOnlySpan<char> text, out long key)
    {
        key = 0;
        if (text.Length < 2) return false;
        StrategyRecordKind kind;
        if (text[0] == 'F') kind = StrategyRecordKind.Fleet;
        else if (text[0] == 'C') kind = StrategyRecordKind.Convoy;
        else if (text[0] == 'S') kind = StrategyRecordKind.Station;
        else return false;
        if (text.Length > 2 && text[1] == '0') return false; // 7.5.1: canonical keys only (no leading zeros)
        if (!int.TryParse(text.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0) return false;
        key = MaterializationPlanner.Key(kind, id);
        return true;
    }

    private void AddShipsBytes(List<ShipRecord> ships, long key, int id, WorldVector2 pos, bool protectedRecord, bool priorityRecord, ref long total, List<(long Key, int Id, float Dist, long Bytes, float Hp, bool Protected, bool Priority)> candidates)
    {
        long bytes = 0;
        bool any = false;
        float hpSum = 0f;
        int hpCount = 0;
        for (int i = 0; i < ships.Count; i++)
        {
            if (!string.IsNullOrEmpty(ships[i].StateBytes))
            {
                bytes += ships[i].StateBytes!.Length;
                any = true;
                hpSum += ships[i].HealthFraction;
                hpCount++;
            }
        }
        if (!any)
        {
            return;
        }
        total += bytes;
        float hp = hpCount > 0 ? hpSum / hpCount : 1f;
        candidates.Add((key, id, NearestAnchorDistance(pos), bytes, hp, protectedRecord, priorityRecord));
    }

    private bool ClearBytes(StrategyState strategy, long key)
    {
        bool changed = false;
        StrategyRecordKind kind = (StrategyRecordKind)(int)(key >> 32);
        int id = (int)(uint)key;
        List<ShipRecord>? ships = null;
        switch (kind)
        {
            case StrategyRecordKind.Fleet:
                for (int i = 0; i < strategy.Fleets.Count; i++)
                {
                    if (strategy.Fleets[i].Id == id) { ships = strategy.Fleets[i].Ships; break; }
                }
                break;
            case StrategyRecordKind.Convoy:
                for (int i = 0; i < strategy.Convoys.Count; i++)
                {
                    if (strategy.Convoys[i].Id == id) { ships = strategy.Convoys[i].Ships; break; }
                }
                break;
            case StrategyRecordKind.Station:
                // H1-M6: stations carry no ShipRecord/StateBytes; nothing to clear (stage 7.1/8).
                return false;
            default:
                throw new ArgumentOutOfRangeException(nameof(key), "Unsupported strategy record kind: " + kind);
        }
        if (ships != null)
        {
            for (int i = 0; i < ships.Count; i++)
            {
                ShipRecord s = ships[i];
                if (s.StateBytes != null || s.StateBytesVersion != 0)
                {
                    s.StateBytes = null;
                    s.StateBytesVersion = 0;
                    changed = true;
                }
            }
        }
        if (changed)
        {
            // Pruned bytes are gone: a record that failed permanently because of broken bytes may
            // now materialize from its blueprint/summary, so let the planner retry it.
            _failedMaterializations.Remove(key);
        }
        return changed;
    }

    private static string RecordLabel(long key, int id)
    {
        StrategyRecordKind kind = (StrategyRecordKind)(int)(key >> 32);
        return kind switch
        {
            StrategyRecordKind.Fleet => "F" + id.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Convoy => "C" + id.ToString(CultureInfo.InvariantCulture),
            StrategyRecordKind.Station => "S" + id.ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(key), "Unsupported strategy record kind: " + kind)
        };
    }

    private float NearestAnchorDistance(WorldVector2 pos)
    {
        // No anchors (no local ships and no camera fallback): treat every record as near, otherwise
        // the far-prune would wipe StateBytes of the entire strategic layer.
        if (_anchors.Count == 0)
        {
            return 0f;
        }
        float best = float.MaxValue;
        for (int i = 0; i < _anchors.Count; i++)
        {
            float d = pos.DistanceTo(_anchors[i]);
            if (d < best)
            {
                best = d;
            }
        }
        return best;
    }
}
