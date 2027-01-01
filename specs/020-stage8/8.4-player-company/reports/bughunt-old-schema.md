# Bughunt: save/migration v5->v6 and event roundtrip (base 397ecc7)

Scope: GlobalWarStateCodec/GlobalWarStateRules, StrategyState/ConvoyRecord, StrategyEventText, Clone*, Normalize*, Validate*, strings, WarMapGui event lines.

## Findings

[major] src/GlobalWar.Core/Strategy/StrategyRecords.cs:220-252 + src/CosmoteerGlobalWar/GlobalWarState.cs:258-405 — CloneForSave/CloneEconomy/CloneTuning manually copy every field; 8.4 additions (StrategyState.Company, ConvoyRecord.IsPlayerCompany, new tuning fields) will be dropped on background save unless extended → live vs saved state diverge, money/counters/IsPlayerCompany lost, determinism/hash checks pass on stale data. Fix: add Company clone + IsPlayerCompany copy + CloneCompany/CloneTuning fields. Risk: none if mirrored. Check: Stage84 clone + hash test.

[major] src/GlobalWar.Core/Strategy/StrategyRecords.cs:57-75 + src/GlobalWar.Core/Strategy/StrategyEventText.cs:13-67 — new event kinds ConvoyRobbed/ConvoyArrived (8.4 values 16/17) need explicit KindSuffix cases and a Format branch; default branch supplies only 2 args, so ru/en templates must use only {0},{1} or WarMapGui.FormatStrategyEvent throws FormatException. Fix: add explicit cases/branch and parity-tested templates. Risk: low. Check: StrategyEventTextTests + StringsParityTests.

[major] src/CosmoteerGlobalWar/GlobalWarState.cs:1091-1155 + :1537-1542 — NormalizeStage8 repairs tuning/deposits for v5->v6, but NormalizeEconomyV6 only calls EnsureEconomy; v6 saves from 8.1-8.3 lack Company and new tuning fields. Need NormalizeStage8 to repair new tuning values and backfill Company defaults while explicit null Company stays fail-closed in ValidateStrategy. Fix: extend NormalizeStage8/NormalizeEconomyV6 for new fields, keep null Economy/Company rejected. Risk: low. Check: v6 load tests.

[major] src/CosmoteerGlobalWar/GlobalWarState.cs:187-466 + :470-643 — ValidateStrategy/ValidateEconomy/ValidateTuning have no checks for Company (non-null, Money>=0, counters>=0, finite>=0), company convoy invariants (FactionId==CoalitionA, Kind==Trade), or new tuning fields → corrupt 8.4 saves accepted or legal states rejected. Fix: add validation blocks mirroring Stage84. Risk: medium (false rejects). Check: negative tests.

[minor] src/GlobalWar.Core/Economy/StationEconomy.cs:57-82 — EnsureEconomy repairs NextConvoyOrderId but not NextOrderId (scan ShipOrders) → inconsistent fail-closed behavior for v6 saves with missing/0 NextOrderId. Fix: add scan analogous to lines 72-81. Risk: none. Check: EnsureEconomy unit test. (quickwin)

[minor] mod/strings/ru.rules:135-150 + mod/strings/en.rules:135-150 — no EventConvoyRobbed/EventConvoyArrived keys yet; 8.4 requires ru/en parity and matching placeholders. Fix: add keys with {0},{1} (and {2} only if Format branch passes 3 args). Risk: none. Check: StringsParityTests.

[minor] src/CosmoteerGlobalWar/GlobalWarState.cs:333 — validation `convoy.Aborted && convoy.State != ConvoyState.Returning` may reject legal company abort flows if 8.4 delays the state flip while cargo stays on board. Fix: align condition with CompanyCycle abort semantics. Risk: medium. Check: code inspection (hypothesis until CompanyCycle exists).

[nit] src/GlobalWar.Core/Strategy/StrategyEventText.cs:13-26 — KindSuffix only explicitly maps 6 kinds and relies on ToString for the rest; drift-prone when adding kinds. Fix: explicit case for every kind incl. ConvoyRobbed/Arrived. Risk: none. Check: StrategyEventTextTests.

## Verified
- IntegrityHash/StrategyHash cover new fields automatically because StrategyHash.Compute serializes the whole StrategyState JSON (src/GlobalWar.Core/Strategy/StrategyHash.cs:20-45); no change needed except ensuring fields are not [JsonIgnore].
- MigrateV5ToV6 already creates Economy and runs NormalizeStage8 (src/CosmoteerGlobalWar/GlobalWarState.cs:1032-1064); v6 no-bump means Company defaults come from STJ defaults for missing fields.
- CloneForSave already deep-copies Convoy route/orders/counters/tuning (Stage83Tests.CloneForSave_DeepCopies_AndNormalizeStage8).
