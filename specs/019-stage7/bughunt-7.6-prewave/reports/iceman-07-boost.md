# Bughunt 7.6 prewave — iceman-07 (boost/super-engine/Q113)

Base: `b696ce8` (7.5.1). Scope (read-only): `BoostManager.cs`, `BoostMath.cs`, `BoostPatches.cs`, `BoostNetwork.cs`, `BoostNetRules.cs`, `BoostConfig.cs`, `BoostState.cs`, `BoostGui.cs`, `Boost*Tests.cs`, `docs/Tech_Base.md`, `docs/plans/base-boost.md`. Audit/INDEX checked: `specs/019-stage7/bughunt-7.5/audit.md`, `bughunt-7.5/reports/INDEX.md`, `bughunt-7.5/reports/iceman-04-boost-q113.md` (04-1/04-2 already fixed/not duplicated).

## Findings

[major] [src/CosmoteerGlobalWar/BoostManager.cs:799-807] — `HandleToggle` rejects ineligible ship, but Active boost has no self-exit and Tick never rechecks eligibility → manual boost can stick with systems disabled. → Scenario: player starts manual boost (Charging->Active), then loses last engine/reactor during Active (weapons/shields already off by boost); `IsEligible` becomes false (179-214), GUI hides button (BoostGui.cs:315-323), toggle returns early (799-807), `Tick` does not force exit (294-359), and `BoostTimers.Update` never ends Active (BoostMath.cs:112-128). Charging is partly mitigated by damage->Recovery (847-855), Active is not. Ship stays in Active indefinitely (no weapons/shields, turn cap/drag applied) until save normalization or destruction. → Minimal fix: allow cancel/force-recovery when `state.Timers.Phase != Idle` even if ineligible, or in `Tick` force Recovery/Idle when non-idle and `!IsEligible`. → Risk fix: must still block *starting* boost on ineligible ship. → Проверка: code trace; no runtime test (Unity-dependent). Гипотеза по частоте (combat damage destroying last reactor during Active).

[minor] [src/CosmoteerGlobalWar/BoostManager.cs:325-333] — time-rewind path resets with `ForceIdle+SyncPhase` only, skipping shield-snapshot restore and `AiStarted` clear (unlike `ForceCancelToIdle`, 645-664). → Scenario: logical time rewinds during Charging/Active/Recovery on same ship object (rollback/reuse case noted in comment) -> transition to Idle zeroes shields and clears snapshots (545-547) without restoring captured shield charge; `AiStarted` remains stale true while phase is Idle. → Minimal fix: on rewind use the same cancel path as forced cancel (save snapshot copy, sync, restore, clear AiStarted) or explicitly restore+clear. → Risk fix: low. → Проверка: code trace; гипотеза (rollback path).

[minor] [src/CosmoteerGlobalWar/BoostManager.cs:685-718] — `TryStartAiBoost` toggles boost but does not bind drag solver. → Scenario: AI boost starts between ticks; state is created/toggled (multiplier/recovery set) but `BoostDragSolver` is not installed until next `Tick` visit (323-324). First tick(s) after start can apply no drag change, so boost speed effect is delayed/missing briefly. `HandleToggle` binds (809). → Minimal fix: call `BindDrag(ship, state)` before/after toggle in `TryStartAiBoost`. → Risk fix: none (BindDrag is idempotent). → Проверка: code trace.

[minor] [src/CosmoteerGlobalWar/BoostManager.cs:234-237,221-232; BoostMath.cs:203-226] — NaN mass propagates to NaN multiplier/recovery/drag factor. → Scenario: corrupted `ship.Physics.Body.Mass` is NaN -> `NormalizedSize/SizeScale/ComputeMultiplier/ComputeRecoveryDuration` return NaN (`Math.Clamp/Max` keep NaN), timers store NaN multiplier/recovery, drag factor becomes NaN. → Minimal fix: finite/positive guards in `MassOf`/`ComputeMultiplier`/`ComputeRecoveryDuration` with safe fallback (1.0/default). → Risk fix: low. → Проверка: code trace; гипотеза (corrupted physics).

[minor] [src/CosmoteerGlobalWar/BoostManager.cs:392-394,475-500] — NaN position/target/radius can poison flight assist and make auto-cancel unreliable. → Scenario: `WorldBoundingRadius` or destination component is NaN -> `arriveDist/leadDist` become NaN (`Math.Max(1.0, NaN)` is NaN in .NET); NaN flows into `BoostAutoCancel.DecideForCommand` (398) so cancel outcome не гарантирован. In `ApplyFlightAssist` NaN length/speed bypass `< 1e-3` checks and NaN is written to `LinearVelocity` (475-507). → Minimal fix: `IsFinite` guards for dist/speed/arrive/lead and skip assist/cancel on invalid values. → Risk fix: low (fail-safe). → Проверка: code trace; reviewer подтвердил (нюанс: auto-cancel зависит от DecideForCommand). Гипотеза (corrupted command/body).

## Notes (not reported as bugs)

- [known tradeoff] `StrategyRuntime.PrepareBoostSnapshotsForSave` skips MP (StrategyRuntime.cs:502-508) to avoid G1 desync; MP save can persist zeroed shields while boost state is not serialized. Stage 13.
- 04-1/04-2 из prewave уже в b696ce8 (Q113 no-target cancel есть; station demat `PrepareForSnapshot` есть). 04-2 не дублирую.

## Checked / no finding

- `BoostMath`/`BoostTimers`: transitions, no cooldown, Active has no timer limit by design, brake math/distance, drag scalar clamp, auto-cancel table (Attack/MoveWithoutLocation -> CancelToIdle, no-destination manual stays). Tests cover core math/policy.
- Q113: `TryStartAiBoost` gates human/eligibility/policy (modeAllowsBoost, inCombat, Idle, MoveWithLocation, config). `NotifyAiCombat`/`CancelAiBoost` only for `AiStarted`. `HandleToggle` clears `AiStarted` (manual takeover). StrategyRuntime cancels AI boost on no-target / not-mode-allowed / combat / hostile-nearby (b696ce8 fixed 04-1).
- Network rules: sender/index validation, Creative sentinel `-4`, tuning signature match, strict payload parse (len/count/hex/dedup), MP input allowed only in Career/Creative/GlobalWar. Force flag does not bypass sender validation.
- Save/demat/remat: save prep calls `PrepareBoostSnapshotsForSave` (SP); demat paths call `PrepareForSnapshot` (fleet/convoy/station fixed). Boost state is CWT (weak-keyed), not serialized.
- Patches: thruster force/activation clamps avoid NaN force; Recovery skips thrust apply; weapons/shields disabled off-idle; tick errors rate-limited.

## Verification

- Reviewer subagent (`reviewer`, model `opencode-go/iceman-contributor-free`, session `ses_d3641edebffexgZSWOBDc1as51`) подтвердил 5/5 находок по b696ce8; нюанс по #5 внесён (NaN в auto-cancel уходит в `DecideForCommand`, поведение не проверялось отдельно).
- Self-check: каждая находка сверена с исходником b696ce8 (`git show b696ce8:<path>`).
