# Mew Browser — Historical Testing Report (`v1.2.0` Baseline)

> **Historical Baseline Notice**: This report covers the `v1.2.0` testing baseline. For current `v1.4.x` verification coverage, see [QA_MATRIX.md](QA_MATRIX.md).

*(See also [UX Overhaul Report (v1.2.0)](UX_OVERHAUL_REPORT.md), [Hardening Audit Report (v1.1.2)](HARDENING_AUDIT_REPORT.md), and [Performance Benchmarks](BENCHMARKS.md).)*

## 1. Automated Unit Tests (`Browser.Tests`)

Executed via `dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64` after the final code edit:
- **Total**: 40 tests | **Passed**: 40 | **Failed**: 0 | **Skipped**: 0

### Coverage Highlights
- `ShortcutRegistryTests` (5 tests): `Ctrl+K`/`Ctrl+E` Omnibox Search routing, configurable Command Palette shortcut resolution & reserved chord rejection (`Ctrl+K`, `Alt+Space`, `Ctrl+C`), `ModalDialogOpen`/`PopupMenuOpen` suppression, `WebPageEditable` deferral for `Ctrl+B` while keeping browser shortcuts (`Ctrl+Shift+R`), and all 26+ standard Chromium/Edge chords.
- `AddressInputParserTests` (8 tests): Empty, HTTPS auto-upgrade, `localhost`, search query, single-word search, explicit HTTP, `mew://newtab`, `? ` search-prefix parsing for domain-like input (`? node.js`), and safe custom search schemes.
- `StorageAndReaderTests` (7 tests): SQLite `SettingsStore`, Bookmark/History/Session stores, WorkspaceManager, Omnibox suggestions, Reader HTML sanitization, `SqliteDatabase` `.corrupt.<timestamp>` quarantine recovery, and `WindowPlacementCalculator` multi-monitor disconnected clamping & `1.5x`/`2.0x` DPI scale min-bounds clamping.
- `TabManagerTests` (9 tests), `TabLifecycleEvaluatorTests` (4 tests), `AdBlockFilterEngineTests` (6 tests), plus group/pin/private exclusion coverage.

## 2. Live Website Compatibility & Audit Suite (`--audit-suite`, `v1.2.0`)

Executed post-final-edit (`FINAL_AUDIT_EXIT=0`) in an isolated temp profile directory:

| Website / Scenario | Status | Measured Details |
|---|---|---|
| **Wikipedia** | **Pass** | Loaded in `1,637 ms`, Reader Mode verified |
| **GitHub** | **Pass** | Loaded in `1,435 ms` |
| **Google Search** | **Pass** | Loaded in `2,559 ms`, `1` tracker blocked |
| **YouTube** | **Pass** | Loaded in `6,723 ms`, `2` trackers blocked |
| **MDN Web Docs** | **Pass** | Loaded in `831 ms` |
| **Reddit** | **Pass** | Reached challenge page cleanly in `1,720 ms` (did not bypass anti-bot gate) |
| **Gmail** | **Pass** | Loaded in `2,285 ms`, `2` trackers blocked |
| **Google Docs** | **Pass** | Loaded in `2,011 ms` |
| **Stack Overflow** | **Pass** | Settled in `655 ms` without false Error overlay |
| **Microsoft Learn** | **Pass** | Loaded in `1,869 ms`, `1` tracker blocked |
| **All 13 Feature / Reliability Gates** | **Pass** | Suspended restore, rapid churn, workspace switch/delete, simultaneous downloads (`2`, reserved filename sanitized), disconnect/reconnect recovery, Split View, Reader Mode, AdBlock, Private Window isolation, Command Palette, Collapsible Groups, Per-tab attribution, 10 disk favicons all `True` |

## 3. UX Overhaul, Window Management & Real Win32 Verification (`--ux-audit` + Installed `v1.2.0.0`)

Executed post-final-edit (`UX_AUDIT_POST_EDIT_EXIT=0`):
- **Min Window Track Size (`WM_GETMINMAXINFO`)**: Attempted `220x180` resize; OS clamped cleanly to `520x400` (`MinWindowSizeEnforced = True`).
- **Maximize + `F11` FullScreen Roundtrip**: Entered fullscreen from maximized and restored `OverlappedPresenterState.Maximized` (`MaximizeAndFullScreenRestoreVerified = True`).
- **Multi-Window Isolation (`Ctrl+N`)**: Independent `TabManager`/`WorkspaceManager` contexts verified (`MultiWindowIsolationVerified = True`).
- **Shortcut & Editable Deferral**: `Ctrl+K` `? ` search (`ShortcutCtrlKSearchVerified = True`), `Ctrl+Shift+P` Command Palette + empty state (`ShortcutCtrlShiftPPaletteVerified = True`), `<textarea>` `Ctrl+B` deferral (`WebEditableCtrlBDeferredVerified = True`), DevTools `Page.reload` Hard Reload (`HardReloadVerified = True`), Light/Dark theme switch (`ThemeSwitchVerified = True`), and 30-tab churn (`RapidTabChurnVerified = True`).
- **Installed `v1.2.0.0` Win32 Persistence & Off-Screen Clamping**:
  - `INSTALL_EXIT=0`, `VER=1.2.0.0`.
  - Window placement `{"X":290,"Y":170,"Width":1340,"Height":860,"IsMaximized":false}` persisted cleanly in SQLite.
  - Disconnected external monitor simulation (`X=4600, Y=260`) clamped cleanly on relaunch to `(410, 240, 1100x720)` (`CLAMPED_OK=True`).
  - Clean exit (`CRASH_LOG=False`, `LOCK=False`, `PROFILE_CLEAN=True`).
