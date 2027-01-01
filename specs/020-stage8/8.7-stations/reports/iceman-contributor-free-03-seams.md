# 8.7 seam bughunt (iceman-contributor-free-03)

Scope: `StationLod.cs`, `StrategyRuntime.cs`, `GlobalWarState.cs`, `TunnelManager.cs`, `CombatPatches.cs`, `SimHarness/Program.cs` (read full) + git diff + `plan.md`/`requirements.md` (1.4/1.5/1.8). Build/tests not run (read-only).

## Findings

[major] `src/CosmoteerGlobalWar/Strategy/StationLod.cs:176-187` — `AdoptExisting` strips station tag from junk wreck but never links `globalwar.wreck.<id>` (unlike SyncLive 306/349). Core WreckRecord may exist/be created here, but physical junk stays unlinked → `WreckRuntime` cannot remove it on Core salvage/expiry (only age/cap cleanup), so salvaged Core wreck can leave ghost debris after load/adopt. Fix: after `MarkStationDestroyedSafe`/strip, call `LinkStationWreckTag(strategy, stationId, ship)` (and make `LinkStationWreckTag` create `ship.Tags` when null, since it currently returns 0 on null tags). Risk: low, same path as SyncLive. Check: load/adopt a save where station died (Core wreck exists), confirm wreck tag added and junk removed when Core wreck salvaged/expired.

[major] `src/CosmoteerGlobalWar/TunnelManager.cs:398-410` — new quickwin early-return (`hit==null && !existingState.Inside && !needsRewindCheck`) skips the `else` branch that clears factor cache. If a previous frame threw after `cache.Active=true`/scale set but before `state.Inside=true` (entering path 431-463), cache stays Active while Inside is false; early return never heals it, so `TryGetTunnelDrag` can keep tunnel drag/super factor applied outside corridor. Fix: also fall through when existing cache is active, e.g. `bool staleCache = Factors.TryGetValue(ship, out TunnelFactorCache? ec) && ec.Active;` and require `!staleCache` before continuing (no cache creation). Risk: low. Check: inject/force entering exception then move ship outside corridor; factor must clear.

[minor] `tests/GlobalWar.SimHarness/Program.cs:1624-1652` — WRECK mirror checks id/kind/source/faction/ticks/cargo/NextWreckId but omits position validity (`ValidateWrecks` rejects out-of-0.9R/NaN positions). Harness can report `invariants=0` for states Core validation would reject. Fix: add `ValidPosition(w.Position, maxR)` (or same finite+disk check) to mirror. Risk: very low. Check: craft wreck with NaN/outside position; harness should flag.

## Checked, no confirmed bug

- Despawn/alive-dead branches (`StationLod.cs:292-360`): station tag stripped before/around unlink; wreck linked after Core mark; `removeShip:false` keeps junk. HashSet tag add is idempotent.
- Core WreckRecord absent (empty cargo / fail-closed mark): `LinkStationWreckTag` returns 0, junk remains unlinked but `WreckRuntime` age/cap cleanup applies (bounded by 7200s/12) — accepted fallback, not a 8.7 regression.
- `WreckRuntime` (`WreckRuntime.cs`): skips station-tagged junk and asteroids; removes linked junk only when core id missing; rewind clears first-seen; null `Wrecks` => no core-gone deletion (fail-closed).
- Save/load/migration (`GlobalWarState.cs:793-806,1391,1770`): `NormalizeWrecksV6` backfills null list and `NextWreckId` on v6 load and NormalizeStage8; `ValidateWrecks` tolerates null pre-backfill and rejects duplicates/unsorted/bad cargo/ticks. Clone copies `Wrecks`+`NextWreckId`+counters (`StrategyRecords.cs:316,394-418,608-611`).
- Tunnel station/anchor guard (`TunnelManager.cs:233-237,367-372,567-579`): both AlignTick and Tick clear state/cache and skip; `ClearShip` resets factors and logs exit only when Inside.
- CombatPatches (`CombatPatches.cs:129-160`): per-ship null/disposed/exists/rules guards + try/catch prevent one bad ship breaking sun-kill loop.

## Unverified suspicion

- [minor, unverified] `StationLod.cs:339-352` / `176-187`: if `ship.Tags` is null, `LinkStationWreckTag` returns 0 so link is skipped. I did not confirm a runtime case where junk station ship has null Tags; fix in Finding 1 covers this if `LinkStationWreckTag` also initializes Tags.

## Evidence

- Files read: scoped files above (full) + `WreckRuntime.cs` + `Wrecks.cs` + `StrategyRecords.cs` (Wreck/clone sections) + `StrategySim.cs` (DestroyStation/WreckRules.Tick via grep).
- Commands: `git diff --name-only`, `git diff --unified=5 -- <scoped files>`, `Select-String` for symbol/usage checks (rg unavailable in shell).
- No code changed. No tests/build run.
