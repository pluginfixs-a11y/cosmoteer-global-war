# Bughunt 04 — save/load seams (7.1/7.2/7.3)

Scope: `src/CosmoteerGlobalWar/GlobalWarState.cs`, `src/GlobalWar.Core/Strategy/{StrategyRecords,StrategyHash,StrategyLifecycleRules,StrategyRuntimeRules}.cs`, `src/CosmoteerGlobalWar/World/{AsteroidFieldLod,WorldSpawner}.cs`, `src/CosmoteerGlobalWar/Strategy/{StrategyAdapter,StrategyRuntime}.cs`. Also checked audits `specs/019-stage7/{bughunt-7.1-7.2/audit.md,7.3-giant-asteroids/audit.md,reports/INDEX.md}` to avoid duplicates.

## Findings

- [major] [World/AsteroidFieldLod.cs:75-79,307-316,401-405] — destroyed field rocks are memory-only (`_destroyedRocks` cleared in `OnGameStarting`; only set when a rock is missing from sim) and not serialized. → Scenario: player mines/destroys a 7.3 giant ore rock (or any field rock), QuickSave/Load (or load save) -> rock respawns at layout position, duplicating ore/progress loss. → Minimal fix: persist destroyed rock keys (fieldId,rockIndex) in save state (or per-world blob) and restore before LOD tick; keep current clear only for true new game. → Fix risk: schema/compat bump + migration/default for old saves. → Verification: mine giant, QuickSave, QuickLoad, confirm rock does not reappear (code read + repro in-game; not run here).

- [minor] [World/AsteroidFieldLod.cs:210-233] — giant-rule preflight failure disables LOD before `AdoptExisting`/cleanup and returns every tick. → Scenario: broken/missing giant doodad rule on load -> LOD logs `disabled reason=giant_rules` but existing tagged rocks stay in sim unadopted/untracked (no slot accounting, no stale cleanup/re-snap). → Minimal fix: on preflight fail still run stale-tag cleanup (or remove only our tagged rocks) / or run adopt path in read-only cleanup mode. → Fix risk: may delete recoverable rocks on transient rules issue. → Verification: simulate missing giant rule and load save containing tagged rocks (hypothesis; no runtime repro).

- [minor] [World/WorldSpawner.cs:145-193, World/AsteroidFieldLod.cs:116-124] — MP fallback spawns version-tagged rocks only on fresh world spawn; AsteroidFieldLod is disabled in multiplayer before adopt/cleanup. → Scenario: pre-7.3 multiplayer save loaded after 7.3 keeps old unversioned 3-rock fallback ships with old layout positions; no reconciliation path (harmless now because MP LOD/stage 13 is off, but leaves stale-layout rocks across upgrade). → Minimal fix: on MP load run a one-shot tag/version reconcile or accept as stage-13 debt. → Fix risk: touching MP load behavior. → Verification: code trace only (hypothesis for real MP save).

- [minor] [World/WorldSpawner.cs:165-193] — MP fallback does not verify spawned rock `ship.Rules.ID` matches `AsteroidFieldLayout.ShipRulesIdFor(spec)` (LOD does at `AsteroidFieldLod.cs:527-537`). → Scenario: wrong/mismatched doodad rule resolves to unexpected ship rules id -> MP fallback silently keeps wrong rock type. → Minimal fix: add same rule-id check and rollback ship on mismatch. → Fix risk: low (defensive). → Verification: code read.

- [quickwin] [Strategy/StrategyRuntime.cs:387-392,1578-1580] — `PrepareSaveAsync` falls back to `_gameRef` but `FlushJobs` returns immediately when `game == null`, so an active mat/demat job with no game ref would be cloned mid-flight. → Scenario: save prep called before runtime bound to game while job active -> cloned strategy may carry inconsistent pinned/StateBytes state. → Minimal fix: if jobs active and game null, throw `InvalidOperationException` (fail save loudly) instead of silent skip. → Fix risk: low, turns hidden corruption into explicit save failure. → Verification: code read (edge-case hypothesis).

## Checked (no new defect found)

- v3->v4 migration keeps world/strategy, normalizes stage 6, removes null props, rejects bad seed/radius before migrate (`GlobalWarState.cs:651-960`).
- unknown pending pairs pruned only for pre-v4 loads (`GlobalWarStateCodec.Deserialize` line ~969-973); v4 corrupt pairs rejected by validation.
- `RoundtripMatches` ignores crew only when `expectedCrew < 0` (legacy) and uses 0.02 health tol (`StrategyRuntimeRules.cs:45-52`); matches current Crew=-1 contract.
- old rocks without `LayoutVersionTag` are treated stale and cleaned (`AsteroidFieldLod.cs:823-876`); adopted rocks require version tag + rule+distance match + blocked-snap guard.
- MP/LOD spawn paths both add `ourTag` + `LayoutVersionTag` (`WorldSpawner.cs:170-173`, `AsteroidFieldLod.cs:501-535`); no other rock spawn path found.
- save prep flushes mat/demat jobs on main thread, refreshes summaries, clones strategy (`StrategyRuntime.cs:387-430`, `1578-1667`); demat/mat commits are all-or-nothing per job.
- strategic adopt strips junk tags, notifies lost, cleans stale duplicates, clears StateBytes for live adopted ships (`StrategyRuntime.cs:1951-2140`, `StrategyLifecycleRules.cs:55-75`).

## Self-review (nested reviewer, same model)

- Reviewer: `reviewer` subagent, explicit `model: opencode-go/iceman-contributor-free`, session `ses_d37bb6d9bffeSjvODT4aBzRjiH` (completed).
- Confirmed: findings 1,2,4,5 supported by cited source. Finding 3 partially confirmed (core MP-disable-before-cleanup confirmed; “pre-7.3 save keeps unversioned rocks” remains hypothesis). 
- Discrepancies fixed in report: finding 3 cite corrected to `AsteroidFieldLod.cs:116-124`; finding 4 LOD range corrected to `527-537`. No false core claims.

## What was read / not verified

- Read: listed source files + 3 audit/index files above; grep for `LayoutVersionTag`/`TagFor`/`MaxStateBytesVersion`/`RoundtripMatches`.
- Not verified: in-game QuickSave/Load mining-respawn repro, MP pre-7.3 save load, broken giant-rule runtime repro, build/tests (forbidden to change tree / not run).
