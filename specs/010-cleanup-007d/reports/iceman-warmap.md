# WarMap audit (iceman)

Scope: `Gui/WarMapGui.cs`, `WarMapPatches.cs`, `GlobalWarModeManager.cs` (CreateModeSpecificGui/OnToggleMap), `GlobalWar.Core/World/Map*`, `docs/Tech_World.md` §8. Checked 009 WarMapGui deferred items.

| severity | path:line | issue | fix |
|---|---|---|---|
| major (open, 009) | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:846-847,912,939,1415-1594` | Selection/clear/visibility refresh sets `_cacheValid=false` and forces full `RebuildCache` (all quads + label measure/layout). Perf risk on busy maps (known 009). | Split static world cache from selection/label layout; rebuild layout only on selection/order/zoom/viewport/layer/visibility changes. |
| minor (open, 009) | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:1603-1683,2072-2081` | Selected/order label candidates are not filtered by visible map `rect` (only pending labels are filtered at 1622-1627). Offscreen anchors still participate in layout and can be drawn off-map. | Skip selected/order label when anchor/label rect is outside `rect` (margin) before adding to candidates and before draw. |
| minor (open, 009) | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:716-718` | Route preview picks `PickRouteShip(...)` but passes `commands[0]` to `ComputeRoute`; avoidable-doodad tags come from wrong ship when selected ships differ. | Track command for the chosen route ship (or build command from `routeShip`) and pass it. |
| minor (open, 009) | `src/CosmoteerGlobalWar/WarMapPatches.cs:50-74` | If war map exists but is not top `Director` state, click does nothing (no pop/push). `NetManager==null`/replay/MP-spectator returns `false`, blocking vanilla map and also not opening GW map. | If buried, pop to it or pop it explicitly; decide whether null-net/replay/spectator should show read-only GW map or explicit no-op feedback. |
| minor (open, 009) | `tests/GlobalWar.Tests/*` (no match) | `WarMapGui.FormatStrategyEvent` has no tests covering all 6 `StrategyEventKind` (BattleResolved, BattlePendingReal, FleetDestroyed, ConvoyRaided, ShipLost, StationResupplied). | Add pure formatter tests for all kinds/placeholder counts (extract formatter or test via helper). |
| minor (new) | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:570-591` | `UpdateHeadingLog(WorldModel world)` never uses `world`; dead parameter hides intent and adds noise. | Remove param or use it (e.g. radius/debug context). |
| minor (new) | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:821-826` | `OnWorldVisibilityMaybeChanged` clears `_hover` on any visibility-hash change even when hover is still valid. | Revalidate hover against current world/hit-test instead of unconditional clear. |
| info | `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:193-197` | 009 issue fixed: `BeforeFrameInput` unsubscribed in `PoppedDelayed`. | No action. |
| info | `src/GlobalWar.Core/World/MapSelectionInfo.cs:82-88` | 009 issue fixed: `FactionKey` maps factions 2/3 to `Faction2/Faction3`. | No action. |

## Недоделанные механики
- Route preview is one-shot on order/restore only; no live reroute when ship moves/path changes (acceptable but limits preview accuracy).
- Map order always issues `MoveCommand` to free/object target; no attack/escort/object-interaction orders from map (by design for current stage).
- Event summary shown only when no selection (`WarMapGui.cs:1122-1126`); selected-object view has no recent-events block.

## Quick wins
- Filter selected/order labels by `rect` before layout/draw (`WarMapGui.cs:1603-1683`) - cheap, removes offscreen draw/layout noise.
- Pass route-ship-matching command into `ComputeRoute` (`WarMapGui.cs:716-718`).
- Drop unused `world` arg from `UpdateHeadingLog` and remove duplicate `_cacheValid=false` in `IssueOrder` (`WarMapGui.cs:570,713,724`).
- Add 6-case tests for `FormatStrategyEvent` templates/arg counts (covers 009 deferred test gap).

Checks: WarMap strings present in RU/EN (`mod/strings/*rules`), key placeholders match 6 event kinds; BuildTopBar fixed widths ~930px (fits 1280 nominally, but long-loc crowding not runtime-verified). No code/config/docs changed.
