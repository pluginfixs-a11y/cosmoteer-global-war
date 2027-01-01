# Stage 8.8 bughunt (bugs lens, Core stage-8)

Scope: `src/GlobalWar.Core` stage-8 logic (Economy/Convoys/Company/Stations/Tunnels/StrategySim/StrategyRecords). Read-only audit by code reading.

## Findings

- [major] [src/GlobalWar.Core/Economy/StationEconomy.cs:72-81] — `EconomyRules.EnsureEconomy` recomputes `NextConvoyOrderId = max + 1` with no `int.MaxValue` guard. If any convoy order id reaches `int.MaxValue`, this overflows to `int.MinValue` (unchecked), leaving a permanently invalid counter (<=0) and breaking deterministic order id allocation. → Next convoy order placement can reuse/produce negative ids and corrupt ordering. → Minimal fix: mirror ship-order guard (`max >= int.MaxValue ? int.MaxValue : max + 1`) and clamp stored counter to `>=1`. → Risk: low; only touches id backfill. → Check: code path; add/confirm test with convoy order id at `int.MaxValue`.

- [major] [src/GlobalWar.Core/Convoys/ConvoyCycle.cs:96-118] — `TryOrderConvoys` assigns `Id = economy.NextConvoyOrderId++` with no overflow/exhaustion guard and no "id already MaxValue" check. At `int.MaxValue` it inserts that id then increments counter to `int.MinValue` (unchecked), unlike `EconomyRules.TryPlaceOrder` which rejects on overflow. → Duplicate/negative convoy-order ids after exhaustion; convoy order list/order processing becomes inconsistent. → Minimal fix: before allocation reject/skip when `NextConvoyOrderId >= int.MaxValue` (or when `<=0` after sanitize), same as ship orders. → Risk: low. → Check: code path; edge test for exhausted convoy-order id space.

- [minor] [src/GlobalWar.Core/Company/CompanyCycle.cs:49-57] — `TransportCount` returns `Math.Max(1, transports)` when no transport ships exist. `LoadCompanyCargo` then computes hold/capacity from this phantom transport and can buy cargo for an escort-only/corrupted convoy. → Cargo can be purchased without transport capacity backing it; masks corrupted convoy composition. → Minimal fix: return actual transport count (0) and let caller treat 0 as no capacity / fail to load. → Risk: low-medium (changes behavior for corrupted convoys). → Check: code path; unit case with convoy containing only escorts.

- [minor] [src/GlobalWar.Core/Company/CompanyRules.cs:198-240] — `TryAssembleConvoy` charges full `cargoCost` from `kv.Value` but takes `TakeStock(..., kv.Value)` and loads `taken` with no reconciliation when `taken != kv.Value`. The pre-check allows epsilon slack (`have + 0.0001f < kv.Value` passes). → On epsilon-short stock, player can be charged for a tiny amount not actually loaded/transported (metric/money drift). → Minimal fix: after take, if `taken != kv.Value` recompute cargo cost/paid for actual taken (same pattern as `CompanyCycle.BuyGood`). → Risk: low. → Check: code path; epsilon stock case (unlikely with Round3-normalized stocks, but reachable with non-normalized float).

- [minor] [src/GlobalWar.Core/Convoys/ConvoyCycle.cs:96-105] — convoy order placement checks cost with epsilon (`CoversCost`) but records `ShipyardSpend` using full requested `kv.Value` while consuming/recording only `taken`. → Small shipyard-spend vs consumed-resource drift on epsilon-short stocks. → Minimal fix: base spend on `taken` (or require exact cover before mutation). → Risk: low. → Check: code path.

## Notes / not proven

- Schema v6 migration/validation/backfill named in task is mostly in mod layer (`src/CosmoteerGlobalWar/GlobalWarState.cs`: `MigrateV5ToV6`, `NormalizeStage8/Json`, `ValidateState`, `NormalizeWrecksV6`), not in `GlobalWar.Core`. Core backfills checked: `DepositRules.EnsureDeposits`, `EconomyRules.EnsureEconomy`, `WreckRules.NormalizeCargo/AddWreck/Tick`.
- `ConsumeTripSupplies` takes partial station fuel/supplies and still allows departure (no hard gate) — looks intentional/abstract but is a design seam (company also pays money operating expense separately in `LoadCompanyCargo`).
- No blocking build/tests run (read-only audit; no code changes).
