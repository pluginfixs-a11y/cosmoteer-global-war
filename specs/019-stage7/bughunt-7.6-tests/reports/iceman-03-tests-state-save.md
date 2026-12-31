# Bughunt 7.6 tests: state/save (iceman-03)

Scope: `GlobalWarStateTests.cs`, `Iteration015Tests.cs`, `Iteration016Tests.cs`, `StrategyLifecycleTests.cs`, `StrategySeamTests.cs` vs `GlobalWarState.cs`, `StrategyRecords.cs`, `StrategyProtocol.cs`, `StrategyHash.cs` @ 5fa9a8f. Code not changed. Nested reviewer (subagent `reviewer`, model=`opencode-go/iceman-contributor-free`, session `ses_d348ab3e8ffeGVCCItE8Qfez83`) подтвердил находки 1-6, явных ложных нет; нюанс: п.3 косвенно защищён валидацией Deserialize, но явного assert на pendingGrace/pendingBreaks нет.

## Verdict по 7.6-prewave
- v2/v3/v4 -> v5 migration tests: **valid** after bugfixes. `Codec_MigratesV3ToV4_BackfillsFactionsWarSectorControl` uses only whitelist-allowed nulls (`defense/destroyedAtTick/targetStationId/huntPlayer/lastOrderTick/controlA/B/fullControlTicks/ownerSinceTick` + `factions/tuning/war` objects) — matches `MigrateV3ToV4` whitelist (`GlobalWarState.cs:~820-860`). It sets no negative `LastEventId`; negative-LastEventId guard is new in ValidateStrategy but no existing test asserts negative accepted.
- `State_V4DevShowMoney_NormalizedOnLoad` (Iteration016) correctly models real v4 payload (schemaVersion=4, removes `pendingGrace/pendingBreaks`) and exercises v4->v5 step. Valid.
- `Migrate_MissingStep4_ThrowsInvalidData` (Iteration015) already updated for 4->5 and rejects 5->6. Valid.
- "whitespace delta" fix is in `StrategyProtocol.ValidateDelta` (rejects whitespace-only op JSON for non-Remove) — none of these 5 test files cover ValidateDelta; no broken test, coverage gap only.

## Findings

[minor] [tests/GlobalWar.Tests/GlobalWarStateTests.cs:351] — `Production_Migrations_SchemaV3ContainsV1AndV2Steps` name/intent stale (says V3, asserts schema v5 and steps 1-4) and hardcodes `CurrentSchemaVersion==5`. → On next schema bump this fails mechanically and misleads about scope; can hide missing step assertion during rename/edit. → Fix: rename to reflect v5/production steps; keep step checks, replace exact constant mirror with `>=5` or explicit step-range assertion. → Risk: low (test-only). → Проверка: код.

[minor] [tests/GlobalWar.Tests/Iteration015Tests.cs:336] — `CloneForSave_EqualHash_AndIsolated` proves hash equality but isolation only for Tick/position/IsPinned/Reputation/War.Stats; no mutation check for 7.6 fields `PendingGrace`/`PendingBreaks` (and not for PendingPairs list contents). → Aliased `PendingGrace`/`PendingBreaks` would pass (hash is computed from separate clone snapshot only; aliasing not exercised). A 7.6-prewave CloneForSave regression on these fields could slip if hash path changed. → Fix: add entries to `PendingGrace`/`PendingBreaks` before clone, mutate original lists/entries after clone, assert clone unchanged. → Risk: low. → Проверка: код (`CloneForSave` copies both: `StrategyRecords.cs:257-258`).

[minor] [tests/GlobalWar.Tests/GlobalWarStateTests.cs:608] — `Assert.Equal(originalTick + 123, s.Tick);` uses `originalTick` (from fresh NewMain, expected 0) instead of literal/clear intent. → Obscures that migration must preserve the payload tick value 123; if default tick changes, assertion silently shifts. → Fix: `Assert.Equal(123L, s.Tick);` (or assert `originalTick == 0` separately). → Risk: low. → Проверка: код.

[nit] [tests/GlobalWar.Tests/GlobalWarStateTests.cs:204] — roundtrip test builds expected playMode JSON token by manual camelCase (`Substring` lowercasing). → Duplicates serialization naming rule; test fails on intentional enum naming-policy change for the wrong reason. → Fix: assert parsed enum value (already done below) or serialize expected token via same serializer. → Risk: low. → Проверка: код.

[quickwin] [tests/GlobalWar.Tests/GlobalWarStateTests.cs:435] — no test covers new 7.6-prewave guard `LastEventId < 0` rejected for empty events list (`ValidateStrategy`/state validation path). → Regression would allow corrupted negative LastEventId through load/validate. → Fix: add one case mutating `strategy.LastEventId = -1` with empty events and assert `ValidateState` contains `lastEventId is negative`. → Risk: low. → Проверка: код (guard at `GlobalWarState.cs:~347-349`).

## Notes
- Duplicates/tautologies: none found that are always-true. Dense multi-assert tests exist (e.g. `ValidateStrategy_RejectsBrokenStage6Fields`) but each subcase resets and checks a specific error.
- StrategyLifecycle/StrategySeam tests: behavioral and deterministic; no stale v5 schema assumptions detected.
- Not checked by running tests (no code/build run requested beyond reading); findings are source-comparison.
