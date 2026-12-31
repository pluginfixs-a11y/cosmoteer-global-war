# Bughunt 7.5 — StrategyRuntime commands/registry (iceman-02)

Scope: `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs` (CommandPinnedShips/IssueMoveForPinnedUnit/command issue, pending/boost hooks, registry/sync/materialize-dematerialize, TryParseUnitKeyLong), `src/GlobalWar.Core/Strategy/FleetCommandRules.cs`, `StrategyUnitKey.cs`. Context read: `specs/019-stage7/7.5-fleets/{requirements,plan,audit}.md`, `specs/019-stage7/bughunt-7.5-prewave/{audit.md,reports/INDEX.md}`. No code changed. No nested reviewer subagent run (no separate verified finding beyond direct source check).

## Findings

- [major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1015] — pending-pair Move fallback to a live target is not refreshed while target moves (out-of-radar / invalid-attack case). `cacheKey` is built with `hasTarget=true` so `FleetCommandRules.BuildCacheKey` omits destination (`FleetCommandRules.cs:113-121`); `currentMatches` for fallback is only `MoveCommand.IsValid()` (no destination check, `:1060`). After first issue, next passes keep `cacheChanged=false && currentMatches=true`, so no reissue. Scenario: materialized fleet in pending pair with a moving hostile fleet/convoy, target temporarily outside radar/`CanAttackTarget`; ship gets one MoveCommand to target's old `WorldCenter`, then sails to stale point and may fail to re-engage until pair resolves by separation. Minimal fix: for `hasTarget && !wantAttack` include live `moveTarget` position in cache (or force refresh) while keeping attack case destination-free to avoid Attack spam. Risk: more Move reissues while chasing (command/log churn). Check: unit/integration-style sim where moving target leaves issued point while attacker stays out of radar; assert Move target updates.

- [major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:901] — unit in pending real battle is skipped when strategic destination cannot be resolved. `CommandPinnedShips` `continue`s on `!target.HasValue` before `IssueMoveForPinnedUnit`/boost handling. Scenario: fleet in `Attack` state with `TargetStationId` pointing to destroyed station (`DestroyedAtTick!=0`, so `:880-885` does not set target) but currently in a pending pair with another unit; StrategicAI will not retarget it because `IsUnitInPendingPair` (plan/7.5 rule), and runtime also skips it, so no `AttackCommand`/Move fallback and no per-ship boost control from this pass (only `NotifyAiCombatForPendingPairs` cancels). Minimal fix: if pending/inCombat and target missing, use `fleet.Position`/`PatrolCenter` as fallback destination and still call `IssueMoveForPinnedUnit`. Risk: wrong fallback position in odd states. Check: pinned Attack fleet with destroyed TargetStationId + active pending pair -> command issued to live pair target.

- [minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:720] — `CollectPendingKeys()` allocates a new `HashSet<long>` each pass while runtime already has scratch sets (`_pendingKeyScratch`/`_collectPendingKeysScratch`) and `BuildPendingKeySet`. Scenario: every 0.25s pass allocates unnecessarily. Minimal fix: replace with `BuildPendingKeySet` into `_collectPendingKeysScratch` (or remove dead method). Risk: low. Check: code review / allocation profiler.

## No findings (checked)

- `BuildCacheKey` attack-key stability (`FleetCommandRules.cs:113-121`) prevents Attack spam for moving targets.
- `HasHostileNearby` gated to `modeAllowsBoost && !inCombat` (`StrategyRuntime.cs:1097`), null/disposed/Junk guarded.
- `TryParseUnitKeyLong` accepts only `F/C/S` + positive int (`:2920-2932`); station keys handled in notify/target lookup.
- Pending-key set rebuilt per pass (`:853-856`), so pair changes are seen next pass; NotifyAiCombatForPendingPairs reads current `PendingPairs`.
- `RollbackMaterializeJob` removes only spawned ships (`:1652-1672`); no record mutation/old-crew carryover observed there.
- Dematerialize clears `_commandTargets` on commit (`:2053`); materialize commit clears failed/command cache (`:1745-1746`); dead-owner cleanup removes command cache (`:2596-2600`).
- SyncRegistry applies battle resolutions before/without dead-list loss and also handles wiped units; rejected resolutions logged (`:2612-2631`).

## Residual / not verified

- Real in-game timing for pending-pair + destroyed strategic target window (hypothesis from code; needs runtime repro).
- `MoveCommand.IsValid()` semantics assumed from usage (no destination check in codebase call site).
