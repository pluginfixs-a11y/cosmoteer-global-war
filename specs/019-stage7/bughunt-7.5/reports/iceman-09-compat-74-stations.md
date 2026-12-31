# Bughunt 7.5 — 09 compat 7.4 stations (iceman-contributor-free)

Base: 6a4b4be (7.4) vs HEAD 14f94f2 (7.5 6d87cbb). Read-only. Compared: `git diff 6a4b4be..HEAD` for `StrategySim.cs`, `StationLod.cs` (mod), `StrategyRuntime.cs`, `StrategyAdapter.cs`, `GlobalWarState.cs`, `StrategyRecords.cs`, `StationLodTests.cs` (no diff), `Stage75Tests.cs` (new), `docs/Tech_Sim.md`; read `StationLod.cs` (core), `StrategyUnitKey.cs`, `FleetCommandRules.cs`, `PirateRespawnRules.cs`, `StrategyConstants` in `StrategySim.cs:65-72`, `7.4-stations/audit.md`, `bughunt-7.5-prewave/audit.md`+`INDEX.md`, `7.5-fleets/{requirements,plan,audit}.md`.

## Findings

- [minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:323] — NaN/Inf station health normalization mutates `record.Health`/`LastHealth` but does not call `OnRecordMutated` (LiveRevision bump). -> Scenario: corrupted v4 station record (`Health=NaN`) is normalized in `SyncLive`; if ship health is finite the values equalize and the ship-wins branch (337-343) does not fire, if ship health is NaN record becomes `1f`; in both cases integrity hash cache stays stale until some later real health/position change. -> Minimal fix: after normalization, if value actually changed vs pre-normalized state, invoke `OnRecordMutated` (or always invoke in this rare branch) and keep `LastHealth` aligned. -> Risk: low, rare corruption path; extra hash recompute only on repair. -> Check: code read (no runtime repro; hypothesis on stale-hash window, same class as prewave iceman-05 fix).

## 7.4 compat checks (no regression found)

- Station LOD budget/radii unchanged: `StationSlotBudget=16`, `StationMaterializeRadiusMeters=30000`, `StationDematerializeRadiusMeters=35000`, `RealShipBudget=200` (`StrategySim.cs:67-72`); fleet planner is separate `StrategyMaterializationPlanner.cs` (no name/behavior collision with core `StationMaterializationPlanner`).
- Tags/adopt/demat/remat/QuickSave: `StationTagRules`/`StationLodRuntime` unchanged in format; `AdoptExisting` still tags/binds/budget-caps (16) and captures HP; demat/remat keep HP; `IsMaterialized` remains `[JsonIgnore]` and not cloned (`StationLodTests` roundtrip still covers). `FinishStation` adds `RefreshCanExecuteCommands` + position-mutation bump (safe).
- 7.4 "no abstract damage/capture for materialized station" replaced by real-siege pair logic: `TickStationSieges` materialized branch (1004-1038) does no abstract damage/destruction; it only allows coalition capture through real `S:fleet` pending pair (`CaptureStationByShip`) with range/defense/health/immunity checks. Non-materialized path preserved (1040-1085), plus skip when fleet is in any pending real battle (iceman-03 fix, intended).
- Stations never enter abstract battle grid: stations not added to `units`/grid; only separate station loop creates pending S:F pairs for attacking hostile fleets (768-808). Convoys cannot form S pairs.
- Pending pair S-key validation/prune: `GlobalWarState.ValidPendingUnit`/`PruneInvalidPendingPairs` accept `StrategyUnitKey` S keys with `stationIds` (410-461); `StrategySim.PendingPairExists` takes `stationIds` (1881-1903); `TickContacts` prunes by materialized+alive station id set (643-656).
- Station destroyed/captured events/territory/news: `DestroyStation` still emits event/news/stats/territory/retarget and now also clears S pending pairs + sets `IsMaterialized=false` (1254-1271). `CaptureStationByShip` wraps `CaptureStation` (event/news/stats/territory/retarget/immunity) + removes S pair + resets order (1109-1147).
- Station owner sync: `SyncStationOwner` still called in `SyncLive` (314) and `FinishStation` (840).
- Station HP sync 0..1: `SyncLive` clamps ship-wins health `Math.Clamp(shipHealth,0,1)` (338); `GlobalWarState` validates `Health <= 1f` (226); `ApplyStationHealth` clamps.
- Station materialization after destroyed: planner skips `DestroyedAtTick>0 || Health<=0` (core `StationLod.cs:172-189`); `DestroyStation` sets `DestroyedAtTick>0, Health=0, IsMaterialized=false`; `SyncLive` despawns destroyed/zero-health records.
- Pirate bases respawn vs 7.4: `PirateRespawnRules.Tick` only spawns fleets near living pirate bases/fields, no station mutation/destruction (PirateRespawnRules.cs whole file).
- Station crew vs CrewFromShip: `CrewFromShip` is `ShipRecord`-only; no station record/LOD use.
- StationLodTests unchanged by 7.5 diff and still match contracts (tag, catalog 16, hysteresis/budget/eviction/busy/dead-remat, materialized siege suppression, destroyed-by-ship, v4 roundtrip drops IsMaterialized).

## Not checked

- No build/test run (read-only audit; task did not request). No in-game smoke. RealBattleTracker mod-side station battle closure beyond ResolveRealBattle signature/read.
