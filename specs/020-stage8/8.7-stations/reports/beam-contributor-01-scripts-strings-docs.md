# Bughunt: scripts, strings, tests, Tech docs

- Scope: scripts/build.ps1, prepare-test-profile.ps1, install-mod.ps1, mod/mod.rules, mod/strings/ru.rules, mod/strings/en.rules, tests/GlobalWar.Tests/**, docs/Tech_*.md.
- Verified: `dotnet test` 760/760 passed; `build.ps1 -SkipTests` exit 0; `StringsParityTests` 4/4 passed; manual ru/en key order + placeholders parity OK (229 keys); PS parser OK for 3 scripts.

Findings:
- minor docs/Tech_Sim.md:8 — overview says schema v5, but code `GlobalWarStateCodec.CurrentSchemaVersion = 6` (src/CosmoteerGlobalWar/GlobalWarState.cs:1646) → update stale schema reference to v6 → doc-only, low risk → verified by source.
- minor docs/Tech_Mode.md:5 — header calls §14 (7.6) current with schema v5 and PATCHES applied=30, but current code is schema v6 and 32 patches (docs/Tech_Tunnels.md:38, ModEntry applies 32) → update stale "актуальные правила" line → doc-only, low risk → verified by source.
- minor docs/Tech_Radar.md:132 — says 222 keys / 220 unique, actual 229 keys in both ru/en (StringsParityTests passed with 229) → update count to 229 → doc-only, low risk → verified by test/run.
- minor docs/Tech_Sim.md:261 — states 724/724 tests for Stage85, current suite is 760/760 (Stage87) → update historical count or mark as historical → doc-only, low risk → verified by `dotnet test`.
- quickwin docs/Tech_Sim.md:224 — smoke note says "Не проверено в игре: синхронизация склада..." while 8.7 added station sync; clarify/check status → doc-only → hypothesis (not verified in game).
- nit mod/strings/ru.rules:62 and mod/strings/en.rules:62 — `ZoomOut = "−"` uses U+2212 instead of ASCII `-`; not forbidden by StringsParityTests (only middle dot/em dash) but inconsistent with `ZoomIn = "+"` → replace with `-` if font/UX allows → 1-char change, low risk → verified by scan.
- minor tests/GlobalWar.Tests/** — no automated coverage for install-mod.ps1/prepare-test-profile.ps1 payload assembly and settings.rules mutation; add smoke tests if desired → test gap, not runtime bug → hypothesis (not verified).

Conclusion: no blocker/major found in scoped scripts/strings/tests/docs; build and tests green.
