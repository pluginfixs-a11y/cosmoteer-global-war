# beam-01 perf storm/tunnels (stage 8.8)

## Findings

- [minor] [TunnelManager.cs:65,357-361,553] `_hasAnyState` is latched true after the first corridor state is created and never cleared, so `Tick` keeps scanning all `sim.Ships` every fixed update even with no active tunnel and no ship inside (perf §7.7.1). → Fix: `_hasAnyState = anyInside;` at 553 and `_anyInside = false;` before the early return at 360. → Risk: lost-ship cleanup only while scanning; CWT is weak so GC reclaims. → Check: source.

- [minor] [TunnelManager.cs:220-274] `AlignTick` iterates the whole `States` CWT and filters `state.Inside`; exited ships remain in the table, so past tunnel users keep O(states) per frame while `_anyInside`. → Fix: drop exited ships from `States`/`Factors` on exit or keep an inside-list. → Risk: preserve `LastNow` rewind detection. → Check: source.

- [minor] [AnchorManager.cs:180-191] `Tick` scans all `sim.Ships` every fixed update with no "no anchor-capable ship present" latch, so zero-anchor fleets pay O(n) per tick. → Fix: add `_hasAnyAnchorCapable` + `_lastShipCount` gate, rescan when count changes. → Risk: same-count remove+add may delay detection by one scan. → Check: source.

- [minor] [AnchorManager.cs:197-215] For anchor-capable ships, `Tick` loops all `ship.Parts` every tick to find an active anchor, including ships that never had one. → Fix: keep `EverHadAnchor` and skip the full part scan once it is false and no anchor part is found. → Risk: repaired/added anchor parts detected on next eligibility pass. → Check: source.

- [minor] [WreckRuntime.cs:366-377] `LinkedWreckId` reparses wreck tags for every junk ship on every 0.05s scan. → Fix: cache the parsed wreck id in `JunkInfo` after first parse. → Risk: tags are fixed once the ship becomes junk. → Check: source.

- [minor] [CombatPatches.cs:209] `ArcShield.GetAllOnShip(ship).Max(...)` runs per ship per fixed update inside the sun heat range. → Fix: skip when the ship has no shields or cache the shield radius. → Risk: shield destruction changes radius; refresh on part health change. → Check: source.

- [minor] [StationLod.cs:477-489] `RunPass` allocates `busyIds`/`breakingIds` lists every 0.25s. → Fix: reuse instance buffers. → Risk: none in single-threaded pass. → Check: source.

- [quickwin] [TunnelManager.cs:357-361] The no-state early return leaves `_anyInside` stale, so `AlignTick` can run one extra frame with no inside ship. → Fix: set `_anyInside = false;` before return. → Risk: none. → Check: source.

- [quickwin] [TunnelManager.cs:79-84] Live disable calls `ResetStates` but does not clear `_hasAnyState`/`_anyInside`, so flags can stay latched after re-enable. → Fix: clear both flags in the disable branch. → Risk: none. → Check: source.

- [quickwin] [TunnelManager.cs:63-66] `_hasAnyState` semantics ("ever had state") vs guard ("no state to scan") mismatch; the latch never clears. → Fix: rename/repurpose to "currently has inside state" and assign `_hasAnyState = anyInside;`. → Risk: depends on fix #1. → Check: source.

## Read/checked
TunnelManager.cs, AnchorManager.cs, WreckRuntime.cs, StationLod.cs, CombatPatches.cs (sun section), BoostPatches.cs (SimTickPostfix), WarMapGui.cs (player ship cache), WorldAnchors.cs, docs/Tech_Perf.md §7.7.2, docs/Tech_Stations.md, docs/Tech_Tunnels.md, specs/020-stage8/8.7-stations/audit.md.