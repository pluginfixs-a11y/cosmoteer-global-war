# Iceman audit: World / perf

Scope: `src/CosmoteerGlobalWar/World/*`, `GlobalWarModeManager.cs` (visibility/anchors/spawn/save hooks), `src/GlobalWar.Core/World/*`, `mod/mod.rules`, `docs/Tech_World.md`, `docs/Tech_Perf.md`. Code read-only; no tests run.

## Findings
| severity | path:line | issue | fix |
|---|---|---|---|
| major | `src/CosmoteerGlobalWar/World/WorldSpawner.cs:102-108`, `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:56-63` | Confirmed known: `NetManager==null` is treated as SP by spawner (no rocks, relies on LOD) but LOD disables itself (`reason=no-netmanager`) => 0 asteroids in any SP context where NetManager is null. | In LOD disable only on real MP: `if (game.NetManager != null && game.NetManager.IsMultiplayer) return;` keep spawner/LOD condition identical. |
| major | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:240-254`, `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:349-373`, `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:82-95` | Confirmed known: DevShow anchor mismatch. Visibility/LOD prefer local player ship (fallback camera); StrategyRuntime excludes DevShow from ship collection and anchors to camera only. DevShow spawns starter ship (`GlobalWarModeManager.cs:167-175`) => fog/rocks follow ship, strategy materializes around camera. | Use one rule: `if (playMode != Observer) collect local player ships; if empty fallback camera` in StrategyRuntime (and keep visibility/LOD same). |
| minor | `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:349-373` | Visibility picks only first local player ship (`break`), while StrategyRuntime/LOD use all local player ships as anchors. SP same today; future co-op/extra local ships can desync fog reveal from materialization/LOD. | Share one anchor collector (all local ships, camera fallback) for visibility, LOD, strategy. |
| minor | `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:395-408` | `SyncProfileFromGame` copies `Money` from game to state but copies `Reputation` only into cache from state (never reads game). Asymmetric profile sync can leave stale reputation if game-side value changes. | Also read/write reputation from `PlayerState` (or document why money-only). |
| minor | `src/GlobalWar.Core/World/WorldGenerator.cs:1003-1075` | `Validate` checks point assignment count and sector control sums, but not that sector `StrategicPointIds` contain existing IDs nor that each point's hex actually maps to that sector. Corrupt/tampered saves can pass validation. | Validate `id exists` and `WorldToHex(point.Position)==(Q,R)` for sector members; reject unknown IDs. |
| minor | `src/GlobalWar.Core/World/HexSectors.cs:171-178` | Sector weight key is `Q*100000+R` (int). Safe for current radii (~±10 coords) but collides for large coords; hacky invariant. | Key by `(Q,R)` tuple/HashCode.Combine or `long` packed key. |
| low | `docs/Tech_World.md:51` | Doc states visibility anchor "Main - локальный корабль, Observer - `Sim.Camera.WorldLocation`", omits DevShow (code: Main/DevShow ship-preferred, camera fallback). | Add DevShow to doc sentence to match code. |
| low | `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:170-233` | Candidate search allocates `List<Vector2>/List<Candidate>` and regenerates no layouts (cached) but runs every 0.25s while room>0; also scans all fields. Small GC churn, acceptable now. | Reuse buffers (`Clear`) and keep a nearby-field shortlist by anchor cell/radius. |

## Недоделанные механики
- MP asteroid LOD disabled (`AsteroidFieldLod` returns on multiplayer; spawner uses 3-rock fallback). Stage 13 work pending.
- Visibility is revealed by ship/camera sight + friendly radar coverage only; no nebula/storm fog gameplay beyond radar path (007a scope) and no exploration persistence rules beyond Visible->Explored.
- DevShow has no dedicated camera-anchor mode despite being a debug/show mode; behavior depends on starter ship existence.
- `WorldPerfProbe` is real-time based; pause/menu skews `fpsAvg` (known in docs). No explicit pause-aware probe.

## Quick wins
- Fix NetManager-null condition in `AsteroidFieldLod` (1-line, removes 0-rock SP case). 
- Unify anchor selection helper used by visibility/LOD/strategy (removes DevShow mismatch and future drift).
- Add sector-member existence/hex-consistency checks in `WorldGenerator.Validate` (cheap, fail-loud on corrupt saves).
- Reuse LOD anchor/candidate lists to cut per-tick allocations.
- Update `Tech_World.md` visibility-anchor bullet to include DevShow.
