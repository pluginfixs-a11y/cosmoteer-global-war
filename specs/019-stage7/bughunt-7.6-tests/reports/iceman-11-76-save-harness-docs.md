# Bughunt 7.6 — save/migrations/protocol/harness/docs (iceman-11)

Scope: `GlobalWarState.cs` (v5 schema/migrate/validate/prune/codec), `StrategyProtocol.cs`, `StrategyHash.cs`, `tests/GlobalWar.SimHarness/Program.cs` (--observer-zones/Validate), `scripts/build.ps1`, `scripts/prepare-test-profile.ps1`, docs `Tech_Sim.md`/`Tech_Mode.md`/`Tech_War.md`/`Tech_Perf.md`, `specs/019-stage7/breakdown.md` §7.6, `specs/019-stage7/7.6-observer/audit.md`. Out of scope: 7.7 perf, 7.8, MP, deferred minors from `bughunt-7.6-prewave/audit.md`.

## Findings

[major] [docs/Tech_Sim.md:1-8] — stale schema/migration contract in current-feeling header. File says "стратегический слой (Этап 5...) ... schema v3, `Strategy`, миграция v2->v3" while code is `CurrentSchemaVersion=5` with `MigrateV4ToV5` and pendingGrace/pendingBreaks (`GlobalWarState.cs:756-800,1009-1065`; `StrategySim.cs:56-120`). -> Dev reading Tech_Sim as schema reference implements next migration/validation against v3 mental model. -> Минимальный фикс: update header/§1 to v5 + v4->v5 facts (or mark §1 as historical and point to §18). -> Риск: doc-only. -> Проверка: код (GlobalWarStateCodec.CurrentSchemaVersion=5).

[major] [docs/Tech_Mode.md:171-190,201-214] — stale current schema/patch count. §11 states "Схема: v3" and "Патчей стало 18"; §12 states "Схема: v3..." and "Патчи: 18 (`PATCHES applied=18 failed=0`)"; §13 states "Схема: v4..." but code/audit show schema v5 and 7.6 smoke/audit report `PATCHES applied=30 failed=0` (`specs/019-stage7/7.6-observer/audit.md:63-68`). -> Operator expects 18 patches/schema v4 and misdiagnoses load or patch-count regression. -> Минимальный фикс: add dated 7.6/v5 section (or update §13/§14 status lines) with schema v5 and current patch count from actual log/build. -> Риск: doc-only. -> Проверка: код+audit (schema v5; audit shows PATCHES applied=30).

[minor] [scripts/build.ps1:7-63] — `-SkipTests` bypasses unit tests and all SimHarness smoke gates but still assembles payload and prints `Build ready`. -> Accidental `-SkipTests` run can ship untested build/mod folder. -> Минимальный фикс: when `-SkipTests` print explicit warning `GATES SKIPPED` and/or require `-SkipTests -IUnderstand`. -> Риск: workflow friction. -> Проверка: код (build.ps1).

[minor] [tests/GlobalWar.SimHarness/Program.cs:403-560,633-637] — observer-zones end condition requires both `PendingPairs.Count==0 && PendingBreaks.Count==0`, but failure/result checks only `pendingEnd` (PendingPairs count) and no PendingBreaks counter. -> A future regression leaving orphan PendingBreaks with empty PendingPairs can pass the gate if it exits by time limit. -> Минимальный фикс: record/report `pendingBreaksEnd` and fail when non-zero; include in determinism comparison. -> Риск: test-harness only. -> Проверка: код (RunObserverZones/RunObserverZonesOnce).

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:1073-1082] — DevShow non-Main money is silently normalized to 0 for any schema version (`version < 4 || state.PlayMode == GlobalWarPlayMode.DevShow`), while Observer v4+ money!=0 is rejected. -> Tampered/corrupt v5 DevShow save with money!=0 is accepted after mutation, hiding corruption (Observer equivalent would be rejected). -> Минимальный фикс: если это не нужно для обратной совместимости, ограничить нормализацию legacy-диапазоном (<=4) и отклонять v5+ non-zero DevShow money как Observer; иначе оставить и явно зафиксировать как intentional compatibility. -> Риск: ужесточение может отклонить старые DevShow сейвы. -> Проверка: код (Deserialize); намерение задокументировано комментарием 015 v4 DevShow (reviewer подтвердил факт, риск формулировки уточнён).

[retracted] [src/GlobalWar.Core/Strategy/StrategyRecords.cs:236-275] — исходная находка "CloneForSave drops null PendingGrace entries but copies PendingBreaks verbatim" неверна. Reviewer проверил: `ClonePendingGrace` при `g == null` делает `list.Add(null!)` (сохраняет null), `PendingBreaks` копируются as-is; поведение симметрично. -> Не баг. -> Проверка: код (StrategyRecords.cs:374-385) + reviewer.

## Checked (no issue found)

- `MigrateV4ToV5` only adds missing empty `pendingGrace`/`pendingBreaks`; step wrapped by migrator into InvalidDataException; v4->v5 keeps other fields untouched (`GlobalWarState.cs:768-800,709-739`).
- `ValidateStrategy` rejects null/malformed/unsorted/duplicate/out-of-range PendingGrace/PendingBreaks, membership in PendingPairs, break+grace overlap, negative LastEventId (`GlobalWarState.cs:285-365`).
- `PruneUnknownPendingPairs` removes unknown-unit pairs and prunes orphan grace/break metadata (`GlobalWarState.cs:486-520`).
- `StrategyHash.Compute` serializes full StrategyState (includes PendingGrace/PendingBreaks); `CloneForSave` copies both (`StrategyHash.cs:26-43`, `StrategyRecords.cs:236-275`).
- `build.ps1` observer-zones gate checks exit code + `DETERMINISM ok` + counters (`invariants=0 pendingEnd=0 breaks=[1-9] demat=[1-9] mat=[1-9] autobattles=[1-9]`) (`build.ps1:59-67`).
- `--observer-zones` harness compares all counters on determinism pass and fails on invariant/negative/nan/outside/counter thresholds (`SimHarness/Program.cs:403-448`); Validate checks PendingGrace/PendingBreaks (`Program.cs:1200-1235`).
- `StrategyProtocol`/`StrategyAuthority` validation bounds/shape checks present (`StrategyProtocol.cs:70-170`); not changed by 7.6.
- `prepare-test-profile.ps1` validates source before cleanup, refuses same src/dst, copies required payload only (`scripts/prepare-test-profile.ps1:1-72`).

## Reviewer

Nested `reviewer` (model `opencode-go/iceman-contributor-free`, ses_d3487c906ffeYIhcJhU16h9wZl) проверил находки по исходнику: 1-4 подтверждены, 5 подтверждён факт/уточнён риск (намерение задокументировано), 6 отозвана (неточно). Расхождения отражены выше.
