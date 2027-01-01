# 8.7 Core bughunt: AnchorRules / SolarGravityRules / Wrecks / Economy/Strategy seam

Scope (read): AnchorRules.cs, SolarGravityRules.cs, Wrecks.cs, StrategyTuning.cs, StrategyRecords.cs (Wrecks/NextWreckId/CloneForSave/CloneEconomy/CloneTuning), StrategySim.cs (WreckRules.Tick placement, DestroyStation wreck share, RecordShipLosses, DropLostConvoy, mining retarget, CaptureStationByShip NextBattleTick), EconomyCycle.cs, EconomyTypes.cs, StationEconomy.cs (SalvageShares/SalvageShip), Stage87Tests.cs, GlobalWarState.cs (NormalizeWrecksV6/ValidateWrecks/ValidateTuning/NormalizeStage8). Plan/requirements: specs/020-stage8/8.7-stations/{plan,requirements}.md. Git diff reviewed.

## Findings

[major] src/GlobalWar.Core/Strategy/StrategySim.cs:921-935 — mining convoy home dies/captured while `State == Unloading`; code retargets `FromStationId` to alt station but does not change state/ticks (comment says "never unload remotely"), then Unloading branch (L975-999) unloads ore into `alt` via `AddStock`.
Risk: ore is teleported to a station the convoy is not at (remote unload), breaks convoy position/inventory consistency; reproducible when home is destroyed during mining unload.
Fix: when retargeting and `convoy.State == ConvoyState.Unloading`, set `convoy.State = ConvoyState.Returning; convoy.StateTicks = 0;` (travel to alt, unload on arrival). Also consider same guard if future states need it.
Check: add Stage87 test mirroring trade "destination died while unloading" case for mining convoy (assert no stock increase at alt until arrival).

[major] src/CosmoteerGlobalWar/GlobalWarState.cs:1385-1388 vs 1043-1045 — `NormalizeStage8` resets invalid `WreckSalvageDelayTicks` to default 600, but if `WreckLifetimeTicks` is valid and < 600 (e.g. 100) the result keeps `delay >= lifetime`; `ValidateTuning` then rejects.
Risk: manual edit/corrupt save with small lifetime + invalid delay fails load after normalization (normalizer/validator disagree).
Fix: after default reset, clamp: `if (t.WreckSalvageDelayTicks >= t.WreckLifetimeTicks) t.WreckSalvageDelayTicks = Math.Max(0, t.WreckLifetimeTicks - 1);`.
Check: normalize+validate with `WreckLifetimeTicks=100, WreckSalvageDelayTicks=200`.

[minor] src/GlobalWar.Core/Stations/Wrecks.cs:103-112 — on `NextWreckId/maxId == int.MaxValue`, `maxId + 1` overflows (unchecked int) to `int.MinValue`, code falls back to id 1 while a wreck with id MaxValue may exist; NextWreckId then becomes 2.
Risk: duplicate wreck id / non-sorted ids / ValidateWrecks failure in extreme long run.
Fix: if `maxId == int.MaxValue` return null (do not create) or keep explicit saturated terminal state; avoid `maxId + 1` overflow.

[minor] src/GlobalWar.Core/Economy/EconomyCycle.cs:199-209 — `RecordShipLosses` increments `economy.WrecksCreated` even if `AddWreck` returns null (e.g. normalized cargo empty) and uses local `new EconomyState()` when `state.Economy` is null without assigning back.
Risk: counter drift on empty-cargo edge; on invalid null-economy state Lost counters go to throwaway object while wreck is added to state (salvage would credit stock but not Recycled stats). Low likelihood (economy validated non-null).
Fix: increment only on non-null AddWreck result; guard/ensure `state.Economy` consistently.

## Notes / gaps (not reported as bugs)

- WreckRules.Tick expiry wins over salvage; salvage credits nearest living station within radius and records overflow as Lost (matches tests). No double-count verified: ship loss records `cost-share` as Lost now, share deferred in wreck; station destroy records `lostNow+uninsured` as Lost now, `wreckPart` deferred, insurance kept.
- AnchorRules/SolarGravityRules: finite/rewind/phase guards look fail-closed; no ordering/id/hash issue in these files.
- StrategyRecords.CloneForSave deep-copies Wrecks/Cargo and copies NextWreckId + economy wreck counters + tuning wreck fields; StrategyHash serializes full state (includes Wrecks/NextWreckId).
- Gaps: no test for mining unload-retarget remote drop; no test for NormalizeStage8 small-lifetime/invalid-delay case; no test for NextWreckId saturation. No runtime/sim execution performed (read-only audit).
