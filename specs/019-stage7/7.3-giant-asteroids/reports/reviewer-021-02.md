# Reviewer 021-02 (round 2): stage 7.3 giant ore asteroids

Verdict: round-1 findings closed; code regressions not found; 1 doc finding open. Static review only (no build/test run).

## Round-1 closure
1. major slot starvation: closed. `AsteroidFieldLod.cs:343-382` `HasPendingGiantCandidate` + eviction of farthest regular `Weight<8` rocks down to `72` (terminates via `need -= active.Weight`, `found` break; deterministic key tie-break `CompareRockKey`; skips giants; no `_destroyedRocks` add; counts slots/removed) and `:443-447` regular cap `>=72` while giant pending. Order: demat -> BuildBlockers -> pending/evict -> roomSlots/candidates -> giant pass; eviction leaves room 8 for same-tick giant spawn; no thrash (giant stays active to 3592 > 3296 candidate range).
2. minor preflight exception: closed. `AsteroidFieldLod.cs:176-191` try/catch, `_preflightDone=true` after call, logs `disabled reason=giant_rules error=exception`.
3. minor adopt tolerance: closed. `AdoptToleranceMeters=100` (`:35`), `LayoutVersionTag="globalwar.rockv.3"` (`AsteroidFieldLayout.cs:61`) added in `SpawnRock` (`:503,516`) and MP `WorldSpawner.cs:172`; `AdoptExisting` rejects ships without version tag as stale (`:820-842`); `globalwar.rockv.3` does not collide with `TagPrefix "globalwar.rock."` (TryParseTag false); Smoke reload `adopt tagged=73 snapped=0 stale=0`, old save `tagged=0 stale=77`.
4. minor hashes/smoke: closed. build4 531/531, 0 errors; `build\mod` hashes `E36563FB…`/`A7B4A613…`/`AC6C065D…` == audit == installed profile `Mods\globalwar` (8 giants + giant_asteroid.rules identical); backup `settings.rules.bak-globalwar-20261230-192258` exists; final4/reload/traverse lines match audit; no `DEVGIANT` in GlobalWar.dll.
5. nit tests: closed. Tautology removed; ModRules check scopes the 8 files to the Doodads AddMany block (count==8 both in block and file).
6. nit comments/name: closed (`AsteroidLodRules` doc 8 slots, `GiantMaxOffset` comment fixed, test renamed `...WeighsEightSlots...`, spec comment updated).

## Remaining findings
- minor | `AGENTS.md:17` (+ `docs/plans/roadmap.md:173`, `specs/019-stage7/breakdown.md:132`) | source-of-truth подэтапа 7.3 всё ещё говорит `AdoptTolerance=10`, `asteroid-field 162.7/73.3`, бэкап `…190736`; в коде `AdoptToleranceMeters=100` + `rockv.3`, финал `162.2/53.6`, бэкап `…192258` (аудит/Tech_Perf верны). Фикс: строка в AGENTS.md (без превышения 60 строк) и числа/бэкап в roadmap/breakdown.

## Read
AsteroidFieldLod.cs (diff+300-490, 800-969), WorldSpawner.cs, AsteroidFieldLayout.cs, AsteroidFieldLayoutTests.cs, GiantAsteroidRulesTests.cs, Tech_World.md, Tech_Perf.md, Tech_Base.md, audit.md/plan.md/breakdown.md/roadmap.md, AGENTS.md, logs gw73_build4/final4/reload/traverse2, gw_sim_50h_024.json, hashes build vs profile. Not verified: live run of tests/game.
