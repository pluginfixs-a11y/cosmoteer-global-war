# Bughunt 020-stage8 (8.8) — perf/FPS, save + materialize

Scope (read-only): `StrategyRuntime.cs` (SyncLive/PrepareSaveAsync/FlushJobs/mat-demat jobs), `GlobalWarState.cs` (Save/Load/StateJson/CloneForSave/validation/migration v5->v6), `Strategy/StationLod.cs` (SyncLive/adopt/IO retry/map cleanup), `Strategy/WreckRuntime.cs` (scan/removal budget), `GlobalWar.Core/Strategy/StrategyRecords.cs` (`CloneForSave`), `StrategyMaterializationPlanner.cs` (planner). No gzip/compress path found in src.

## Findings

- [major] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:744] — save/bind flush blocks main thread up to 10 s on in-flight station blueprint load → frame freeze/hitch during save or bind when station IO is slow/stuck.
  Evidence: `FlushJobs` calls `AdvanceMatJob(..., blockWait: true)` (StationLod.cs:583); when `!task.IsCompleted` it does `task.Wait(10000)` (StationLod.cs:744-752) then marks timeout and abandons task. `StrategyRuntime.PrepareSaveAsync` calls `_stationLod.FlushJobs` on main thread (StrategyRuntime.cs:762,772 path is save prep). `Reset` already abandons instead of waiting (StationLod.cs:587-602).
  Fix (1-2 lines): in save flush path, do not `Wait(10000)` on main thread; if not completed, `AbandonMatJob()`/queue abandon and treat as transient retry (leave record snapshot-only) so save completes without blocking.
  Risk: station may remain dematerialized until next pass after save; avoids 10s stall.
  Check: code path + existing abandon/dispose contract (`_abandonedLoads`/`DisposeAbandoned`).

- [major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:762] — `PrepareSaveAsync` does heavy synchronous main-thread work before background serialization → save-frame stall scales with live ships/state size.
  Evidence: on main thread it flushes jobs with `double.MaxValue` budget (`FlushJobs`, 2630-2694; demat encodes ships 2830-2883, mat creates ships 2248-2361), runs `PrepareBoostSnapshotsForSave` over all `game.Sim.Ships` (863-893), `RefreshLiveSummaries` over all bindings (896-929), station sync/summary (772-780), then deep-clones whole strategy (`CloneForSave()`, 799; StrategyRecords.cs:304+ copies fleets/convoys/ships/stations/sectors/events/wrecks/economy). Only `GlobalWarStateCodec.Serialize(clone)` is backgrounded (802-809).
  Fix: keep main-thread capture minimal/consistent but move pure clone+serialize to background as one unit (clone inside Task.Run from an already-captured immutable snapshot) or split into smaller staged work; at minimum avoid full-state clone+summary+boost scan in same frame spike (instrument ms).
  Risk: medium (save consistency); current design clones on main thread to avoid live mutation races.
  Check: code inspection; needs runtime timing on large save to size stall.

- [minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2697] — `SyncLivePositions` syncs owner for every live binding every frame even when unchanged.
  Evidence: loop over all `_bindings` sets position and always calls `StrategyAdapter.SyncOwner(...)` for fleet/convoy bindings (2724-2733) regardless of `moved`; only `_liveRevision` is gated (2739-2742).
  Fix: gate `SyncOwner` on actual owner/position change or dirty flag.
  Risk: low; semantics must stay identical.
  Check: code inspection (perf micro, linear in bound ships).

- [minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:445] — load validation has O(B*G) scan for pending breaks vs pending grace.
  Evidence: for each `PendingBreaks` entry it linearly scans `PendingGrace` to detect duplicates (445-452); `seenPairs` is already a HashSet but grace pairs are not indexed.
  Fix: build `HashSet<string>` of grace pairs once before break loop.
  Risk: very low; load-time only, lists normally small.
  Check: code inspection.

## Not confirmed / no evidence
- No gzip/deflate per write found (`GZip`/`Deflate` search: none). Save is one JSON serialize in background task.
- No unbounded per-frame loop found in WreckRuntime: scan throttled by wall clock (0.05s) and removals budgeted (16/frame, nuggets 1024/frame) (WreckRuntime.cs:101-137,246-256,299+).
- Demat/mat jobs are frame-budgeted in normal pass (6ms/6ms); unbounded completion happens only in save flush (`double.MaxValue`) by design (FlushJobs 2635-2693) — covered above.
- O(n^2) validation on full load not observed overall; dominant validation is linear over entities (HashSets for ids). Only small B*G pending-break/grace check noted.
