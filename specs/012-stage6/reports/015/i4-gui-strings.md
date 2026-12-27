# I4 (iceman): GUI/settings/strings - iteration 015

Model: `opencode-go/iceman-contributor-free`, read-only (code edits none). Baseline: `git diff HEAD 1a3651c` empty (HEAD `1a3651c`). Scope: `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs`, `src/CosmoteerGlobalWar/Gui/WarMapGui.cs`, `src/CosmoteerGlobalWar/BoostGui.cs`, `mod/strings/ru.rules`, `mod/strings/en.rules` (+ read-only evidence from `BoostConfig.cs`, `RadarHotkey.cs`, `RadarTuning.cs`).

## Findings

- [minor] `src/CosmoteerGlobalWar/Gui/WarMapGui.cs:475-501` - `RefreshSelectionInfo()` updates/clears selection on strategy-hash change but sets only `_inspectorDirty` (no `_labelsDirty`). Static cache key excludes strategy hash (`1580-1588`) and labels are re-laid out only on cache rebuild / `_labelsDirty` (`1609-1617`), so changed/cleared selected title can keep stale overlap layout (`_showSelectedLabel`, static label keep decisions) until pan/zoom/layer/visibility rebuild. Draw reads live title/selection, so no ghost text; impact is overlap/spacing only. Fix: set `_labelsDirty = true` when selection/title/info changes or clears.
- [minor] `src/CosmoteerGlobalWar/BoostConfig.cs:129-143` - `LoadOrCreate()` loads+migrates existing config (`Load()` bumps v0/v1->v2, applies RWR/AI-boost migration) but never writes it back; only missing-file path is written. Disk stays on old schema, migration re-runs every boot until explicit settings Apply. Current migration is idempotent, but on-disk state does not match active config. Fix: after successful load, atomically resave when migrated/version bumped (same tmp+move pattern as `Save()`).
- [minor] `src/CosmoteerGlobalWar/BoostConfig.cs:139` vs `160-164` - new default config is written with `File.WriteAllText` (non-atomic), while `Save()` uses tmp+move. Interrupted first-run write can leave partial JSON; next boot fails load and GUI falls back to defaults but broken file remains. Fix: use the same atomic write helper/path as `Save()`.
- [minor] `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:203-215` + `src/GlobalWar.Core/Radar/RadarTuning.cs:163-164` - GUI strips `Radar.ModeHotkey`/`Radar.PassiveHotkey` core errors and replaces them with `SettingsRadar*HotkeyInvalidFmt` whenever `RadarHotkey.IsValid()` is false. Empty key therefore becomes "unknown radar ... key: \"\"" instead of a "must not be empty" message (core distinguishes these). Save still blocked correctly. Fix: special-case empty/whitespace before generic invalid-key message.

## Checked OK

- RU/EN key parity: 210/210 keys, no missing, no duplicates (`mod/strings/en.rules`, `mod/strings/ru.rules`).
- Forbidden chars scan: no emoji, no em dash (`U+2014`), no en dash (`U+2013`), no middle dot (`U+00B7`) in scoped GUI/strings files.
- Settings save/load: `ApplyDraft` validates via `CollectErrors`/`ValidateAll`, saves atomically, applies clone, logs; tab/dialog load errors fall back to defaults and surface one dialog; Revert reloads from disk and does not pop dialog during cancel; RequiresRestart compares against `StartupForceUnlimitedLinearVelocity`.

## Not verified

No build/tests/runtime/UI launch; no in-game save/load or hotkey capture; no check of non-scoped settings GUIs (`GlobalWarModeConfigGui.cs`) or `ModEntry.ApplyLiveConfig` behavior.
