# Bughunt 7.3 regression (giant asteroids / seams)

Scope: `AsteroidFieldLayout.cs`, `AsteroidFieldLod.cs`, `WorldSpawner.cs` (asteroid parts), `StrategyInitializer.cs` (pirate/giant clearance), giant rules/ship, build/install/prepare scripts, `Tech_World.md` 7.3 facts. Code not changed.
Audits read: `specs/019-stage7/bughunt-7.1-7.3/audit.md`, `specs/019-stage7/bughunt-7.1-7.3/reports/INDEX.md`, `specs/019-stage7/7.4-stations/audit.md`. No nested reviewer (no clear second finding needing external verdict).

## Findings

[minor] [src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:816] — `AdoptExisting` accesses `ship.Rules.IsAsteroid` / `ship.Rules.ID` and `ship.WorldCenter` without null/disposed guards, unlike `BuildBlockers`/`IsBlockedByShip(Except)` in same class. -> Scenario: a disposed or weird ship in `sim.Ships` makes `AdoptExisting` throw; `Tick` catches, logs once, leaves `_initialized=false` and retries every tick (L208-214), so adoption/LOD never completes and stale tagged rocks are not cleaned. -> Minimal fix: skip when `ship == null || ship.IsDisposed || ship.Rules == null || ship.Tags == null || ship.Tags.Count == 0`; also guard the snap/read with the existing try/catch per ship. -> Risk: low, defensive only. -> Check: code read (lines 724-727, 604-617, 635-648 show the guarded pattern); hypothesis on real disposed-null-Rules occurrence.

[minor] [src/CosmoteerGlobalWar/World/WorldSpawner.cs:182] — MP fallback verifies spawned rock has our tag but does not verify `AsteroidFieldLayout.LayoutVersionTag` (and does not verify `IsAsteroid`), while SP `SpawnRock` verifies both tags + `IsAsteroid` + rule ID (`AsteroidFieldLod.cs:511-537`). -> Scenario: if `SpawnAt` drops version tag but keeps our tag (unlikely engine edge), MP-spawned rock is accepted; loading same save in SP makes `AdoptExisting` treat it as old-layout rock (no version tag, L839-842) and delete/re-LOD it once. -> Minimal fix: require version tag and `rockShip.Rules.IsAsteroid` in the same check; keep existing rule-ID check. -> Risk: low. -> Check: code comparison; hypothesis (SpawnAt tag-drop not observed).

[nit] [src/GlobalWar.Core/Strategy/StrategyInitializer.cs:276] — comment says "Pirates spawn inside their field on purpose", but `maxDist = Max(minDist+500, 4000)` (L280) is not bounded by `field.RadiusMeters`; for small 100k fields (radius ~1000-1200m, minDist ~2472-2488m) pirates spawn outside the field (test only asserts min giant clearance, `StrategySeamTests.cs:37-44`). -> Scenario: on 100k worlds pirate fleets sit ~1.5km outside their small field, contradicting comment/intent text. -> Minimal fix: either clamp `maxDist` to `min(maxDist, field.RadiusMeters - margin)` with fallback, or update comment to "near their field (inside on large radii)". -> Risk: low (gameplay placement only). -> Check: code + radius math (`WorldGenerator.cs:409` gives 1000-1200m at 100k); hypothesis on gameplay impact.

## Already deferred / fixed (not reported as new)

- Destroyed rocks/giants respawn after load because `_destroyedRocks` is session-only (cleared on start/reset, not serialized) — уже отложено в 7.5/8 (v5 schema), per `bughunt-7.1-7.3/audit.md`.
- MP LOD / old unversioned MP rock fallback — уже отложено (этап 13), per audit.
- Perf refactors (LOD scan passes, lazy BuildBlockers, cache/radar/GUI scratch etc.) — уже отложено в 7.7.
- Giant rule preflight fail-closed, version-tag re-LOD, MP fallback rule-id check, pirate/coalition giant clearance, deterministic rock seed — проверено, выглядит исправленным/соответствующим 7.3 doc.

## Evidence checked

- Read: `AsteroidFieldLayout.cs` (all, 606 lines), `AsteroidFieldLod.cs` (key sections: reset/preflight/update/spawn/adopt/blockers), `WorldSpawner.cs` (asteroid/MP fallback), `StrategyInitializer.cs` (fleet/pirate placement + clearance helpers), `mod/doodads/giants/*.rules`, `mod/ships/giant_asteroid/giant_asteroid.rules`, `mod/mod.rules` giant entries, `scripts/build.ps1|install-mod.ps1|prepare-test-profile.ps1` giant/doodads checks, `docs/Tech_World.md` 7.3 lines, `tests/GlobalWar.Tests/StrategySeamTests.cs` (relevant test), audits/INDEX above.
- Not run: build/tests (not requested; no code changed). MP 2-PC / live gameplay not verified.
