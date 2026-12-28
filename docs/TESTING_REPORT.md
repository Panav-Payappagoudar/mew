# Mew Browser — Testing Report (`v1.1.1`)

## 1. Automated Unit Tests (`Browser.Tests`)

Executed via `dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64`:
- **Total**: 30 tests | **Passed**: 30 | **Failed**: 0 | **Skipped**: 0

### Coverage Breakdown
- `AddressInputParserTests` (7 tests): Empty input, bare domain auto-HTTPS upgrade, `localhost` port handling, multi-word & single-word search query fallback, explicit `http://`, and `mew://newtab`.
- `TabManagerTests` (8 tests): Tab creation & ordering, close & closed-tab stack restoration, closing last tab resets to Start Page, pinning partition & boundary clamping during drag-reorder, Close Other Tabs keeping pinned tabs, Tab Group creation/assignment/ungrouping, and Private tab exclusion from closed-tab history.
- `TabLifecycleEvaluatorTests` (4 tests): Active/audio/loading tab protection, unsaved form input (`HasUnsavedInputHint`) protection against auto-suspend/discard, LRU reclamation when exceeding `MaxActiveLiveWebViews`, and `MemoryMetricsSnapshot` role aggregation.
- `StorageAndReaderTests` (6 tests): SQLite `SettingsStore`, `BookmarkStore`, `HistoryStore`, `SessionStore` (excluding private tabs, restoring `Unloaded`), `WorkspaceManager` space switching, `OmniboxSuggestionService` ranking, and `ReaderHtmlBuilder` HTML encoding & `javascript:` URL filtering.
- `AdBlockFilterEngineTests` (5 tests): EasyList/hosts rule parsing, `$third-party` + allowlist evaluation, `$domain=inc|~ex` domain scoping & safe cosmetic CSS selector filtering (`BuildCosmeticHideCssForHost`), non-breakage across major web properties, and `AppUpdateChecker` semantic version comparison.

## 2. Live Browser Integration & Compatibility Verification

Executed against the `v1.1.1` Release publish binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`) in an isolated temp profile directory (`%LOCALAPPDATA%\MewBrowser` remained absent afterward: `USER_DATA_DIR_EXISTS_AFTER_VERIFY=False`):

| Target / Scenario | Status | Measured Details |
|---|---|---|
| **Wikipedia** (`en.wikipedia.org/wiki/Web_browser`) | **Pass** | Loaded in `1,829 ms`, title verified |
| **GitHub** (`github.com/microsoft/WindowsAppSDK`) | **Pass** | Loaded in `2,230 ms`, title verified |
| **Google Search** (`google.com/search?q=...`) | **Pass** | Loaded in `2,239 ms`, title verified |
| **Reddit** (`reddit.com/r/programming/`) | **Pass** | Navigated in `1,250 ms` (reached Reddit challenge page; did not bypass anti-bot gate) |
| **YouTube** (`youtube.com/`) | **Pass** | Loaded in `2,966 ms`, title verified |
| **Gmail** (`mail.google.com/`) | **Pass** | Loaded in `2,515 ms`, 2 trackers blocked, login flow intact |
| **Google Docs** (`docs.google.com/`) | **Pass** | Loaded in `1,757 ms`, sign-in flow intact |
| **Command Palette (`Ctrl+K`)** | **Pass** | Modal opened, populated items, filtered by query, closed cleanly (`CommandPaletteVerified = true`) |
| **Collapsible Tab Groups** | **Pass** | Header rendered in `RegularRows`, collapse hid non-active group tabs, rename & ungroup succeeded (`CollapsibleGroupsVerified = true`) |
| **Disk Favicon Cache** | **Pass** | Persisted **7** real `.png` favicons under isolated temp `Favicons\` (`CachedFaviconFiles = 7`) |
| **Per-Tab Process Attribution** | **Pass** | Attributed live renderer processes via `GetProcessExtendedInfosAsync()` (`PerTabProcessAttributionVerified = true`) |
| **Split View & Active Pane Focus** | **Pass** | Enabled cleanly, verified active secondary focus (`SplitViewVerified = true`) |
| **Reader Mode** | **Pass** | Extracted structured content blocks from Wikipedia (`ReaderModeVerified = true`) |
| **Ad & Tracker Blocking** | **Pass** | Blocked `google-analytics.com` script & `doubleclick.net` pixel on local HTTP test (`AdBlockVerified = true`) |
| **Background Suspension + EcoQoS** | **Pass** | Suspended 6/6 eligible background tabs + applied EcoQoS on non-shared renderers (`-39.5%` aggregate WS) |
| **Tab Reclamation & Restore** | **Pass** | Discarded 6/6 eligible background WebViews (`-56.3%` aggregate WS, `-46.7%` aggregate private commit) |
| **Private Window Isolation** | **Pass** | Private sentinel URL absent from SQLite `history` after closing Private window (`PrivateIsolationVerified = true`) |
| **Sustained Churn (8-Tab Cycle)** | **Pass** | Opened, navigated, and closed 8 consecutive tabs; Host App Working Set settled at `40.0 MB`, zero crash logs |
| **Profile Isolation** | **Pass** | Real `%LOCALAPPDATA%\MewBrowser` completely untouched (`USER_DATA_DIR_EXISTS_AFTER_VERIFY=False`) |

## 3. Installer, Cross-Upgrade, & Single-Instance Verification

- **Standalone Package**: `artifacts\installer\MewBrowserSetup-Standalone-win-x64.exe` (`44.54 MB` / `46,701,844` bytes).
- **Lightweight Package**: `artifacts\installer\MewBrowserSetup-win-x64.exe` (`8.54 MB` / `8,956,348` bytes).
- **MSIX Package**: `artifacts\installer\MewBrowser-win-x64.msix` (`11.21 MB` / `11,754,497` bytes).
- **Cross-Upgrade Cleanup (`DeleteAppPayload`)**:
  - Installed Standalone -> confirmed `HAS_HOSTFXR=True` and clean launch (`TITLE=Mew`).
  - Installed Lightweight directly over Standalone without uninstalling -> confirmed stale `hostfxr.dll` was purged (`LEFT_HOSTFXR=False`) and launched cleanly (`NORMAL_ENV_LIGHTWEIGHT_ALIVE=True`, zero `.NET` errors).
  - Reinstalled Standalone over Lightweight -> confirmed clean launch (`NORMAL_ENV_STANDALONE_ALIVE=True`, `TITLE=Mew`).
- **Single-Instance & CLI URL Handoff**: Launching a 2nd `MewBrowser.exe https://example.com/` while Instance 1 was running forwarded the URL over named pipe (`M2_EXITED=True`, `M1_ALIVE=True`, `M1_TITLE=Example Domain — Mew`) with zero duplicate processes or false crash-recovery banners.
- **Display Scaling Environment**: Verified on `1920x1200` at `96 DPI` (100% scale); `PerMonitorV2` DPI awareness enabled in `app.manifest`.
