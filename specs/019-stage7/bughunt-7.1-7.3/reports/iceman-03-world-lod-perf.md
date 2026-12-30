# Bughunt 7.1-7.3 — world LOD/spawn/anchors/perf (iceman-03)

Scope: `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs`, `WorldAnchors.cs`, `WorldPerfProbe.cs`, `WorldSpawner.cs`, `WorldPatches.cs`; `src/GlobalWar.Core/World/WorldGenerator.cs`, `AsteroidFieldLayout.cs`, `HexSectors.cs`, `MapCamera.cs` (+ `WorldRadarSources.cs` for visibility call). Read also `specs/019-stage7/7.3-giant-asteroids/audit.md`, `specs/019-stage7/bughunt-7.1-7.2/audit.md`, `specs/019-stage7/reports/INDEX.md`, `docs/Tech_World.md`, `docs/Tech_Perf.md`, smoke `D:\Temp\gw73_smoke_final4.txt`.

No per-frame heavy work found in `WorldAnchors`/`WorldPerfProbe`: `WorldAnchors.Collect` is 4Hz (LOD tick) + 1Hz (visibility) + strategy pass (`GlobalWarModeManager.cs:359-363,391-398`, `AsteroidFieldLod.cs:236`, `StrategyRuntime.cs:667`); `WorldPerfProbe.Tick` is per-frame but only Stopwatch reads over active probes (`WorldPerfProbe.cs:63-121`). `WorldSpawner`/`WorldPatches`/`WorldGenerator` generation are not per-frame.

## Findings

[minor] [AsteroidFieldLod.cs:278-301,343,389-447,754-780] — Redundant multi-pass field/layout scans each LOD tick (0.25s). `HasFieldNear`, `FindInsideField`, `HasFieldCombatNear` each loop all `world.AsteroidFields`; `HasPendingGiantCandidate` loops fields and near-field layouts again; materialization loop loops fields/layouts again. → Main-thread CPU every 0.25s scales with field count and rock count (34 fields × ~80-400 specs) and duplicates giant-candidate/layout work on settle/approach; on weaker PC this adds to hitch budget. → Fold into one field pass (near/inside/combat flags + candidate collection + giant-pending) or reuse pending result. → Risk low (refactor, behavior must stay identical). → Verification: code; perf delta not measured (hypothesis on weaker PC).

[minor] [AsteroidFieldLod.cs:278,712-739] — `BuildBlockers()` scans all `sim.Ships` every LOD tick unconditionally. → 4Hz full-ship scan even when no field is near (anchors far away) or no candidate checks needed; combined with `WorldAnchors.Collect` full-ship scans (LOD+visibility+strategy) gives repeated O(all ships)/sec on main thread. → Build blockers lazily only when near-field spawn/adopt/candidate path needs them (gate on "any field in range"). → Risk low. → Verification: code.

[minor] [AsteroidFieldLod.cs:415,487,540,602-660] — Spawn path does extra uncached full-ship scans. Candidate selection already uses cached blockers (`IsBlockedByCached`, line 415), but `SpawnRock` rechecks with `IsBlockedByShip` (line 487) then post-spawn with `IsBlockedByShipExcept` (line 540), each scanning all `sim.Ships`. → During settle/approach up to 4 spawns/tick => up to 8 full ship scans/tick plus batch recheck work; increases hitch chance on large ship counts. → Keep post-spawn real-radius/self-exclusion check; replace pre-spawn recheck with cached blocker check (or shared helper) preserving batch safety. → Risk medium-low (spawn safety / batch race). → Verification: code; needs smoke on settle.

[quickwin] [AsteroidFieldLod.cs:493-503] — Per-spawn `new HashSet<ID<SimObjectSpawner>>()` + tag copy. → Small GC allocation per spawn (max 4/tick). → Reuse a cleared HashSet field. → Risk low. → Verification: code.

[minor] [AsteroidFieldLod.cs:806-960] — `AdoptExisting` (load/init, retry on exception) allocates temp lists/hashset and stringifies IDs/tags (`ship.Rules.ID.ToString()`, `tag.ToString()`) per tagged rock. → One-time load spike/GC when loading a world with many tagged asteroids (77 stale rocks observed in smoke). → Reuse buffers; compare IDs without string alloc where API allows. → Risk low. → Verification: code; smoke `gw73_smoke_final4.txt` shows `adopt tagged=0 snapped=0 stale=77 ...` load path.

[minor] [HexSectors.cs:314-359, GlobalWarModeManager.cs:391-398] — Visibility update rebuilds radar sources every 1Hz call (`WorldRadarSources.Build` allocates list/dict/hashset) and scans all sectors. → Small periodic main-thread allocation/CPU (151 sectors @425k). Not per-frame but avoidable churn. → Cache radar sources until strategy/world radar inputs change. → Risk low-medium (cache invalidation). → Verification: code.

## Notes / not findings
- LOD tick is throttled to 0.25s (`TickIntervalSeconds`, line 33/221-225); `WorldPerfProbe` is per-frame but cheap. `AsteroidFieldLayout.Generate` allocates but is cached per `(seed,fieldId)` (`GetLayout`, line 785-794); first-approach generation can spike one tick (hypothesis, not measured).
- Smoke evidence (final4): `asteroid-field fpsAvg=162.2 fpsMin=53.6 frameMsAvg=6.16 frameMsMax=18.67` after settle; startup window `145.8/19.4` included re-LOD of 77 stale + spawn 73 rocks. No per-frame WorldAnchors work observed.

## Self-check
- Nested `reviewer` (same model `opencode-go/iceman-contributor-free`) not run: subagent runtime unavailable from this session (no `subagent` tool exposed here). Manual recheck: all cited lines/behaviors verified against source above; no code changes made.
