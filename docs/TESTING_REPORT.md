# Mew Browser — Testing Report

## 1. Automated Unit Tests (`Browser.Tests`)

Executed via `dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64`:
- **Total**: 28 tests | **Passed**: 28 | **Failed**: 0 | **Skipped**: 0

### Coverage Breakdown
- `AddressInputParserTests` (7 tests): Empty input, bare domain auto-HTTPS upgrade, `localhost` port handling, multi-word & single-word search query fallback, explicit `http://`, and `mew://newtab`.
- `TabManagerTests` (8 tests): Tab creation & ordering, close & closed-tab stack restoration, closing last tab resets to Start Page, pinning partition & boundary clamping during drag-reorder, Close Other Tabs keeping pinned tabs, Tab Group creation/assignment/ungrouping, and Private tab exclusion from closed-tab history.
- `TabLifecycleEvaluatorTests` (4 tests): Active/audio/loading tab protection, unsaved form input (`HasUnsavedInputHint`) protection against auto-suspend/discard, LRU reclamation when exceeding `MaxActiveLiveWebViews`, and `MemoryMetricsSnapshot` role aggregation.
- `StorageAndReaderTests` (6 tests): SQLite `SettingsStore`, `BookmarkStore`, `HistoryStore`, `SessionStore` (excluding private tabs, restoring `Unloaded`), `WorkspaceManager` space switching, `OmniboxSuggestionService` ranking, and `ReaderHtmlBuilder` HTML encoding & `javascript:` URL filtering.
- `AdBlockFilterEngineTests` (3 tests): EasyList/hosts rule parsing, `$third-party` + allowlist evaluation, and non-breakage across essential Google, YouTube, GitHub, Reddit, and Wikipedia hosts.

## 2. Live Browser Integration & Compatibility Verification

Executed against the Release publish binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`) with real Microsoft Edge WebView2 Runtime `159.0.4402.78`:

| Target / Scenario | Status | Measured Details |
|---|---|---|
| **Wikipedia** (`en.wikipedia.org/wiki/Web_browser`) | **Pass** | Loaded in `1,801 ms`, title verified |
| **GitHub** (`github.com/microsoft/WindowsAppSDK`) | **Pass** | Loaded in `2,801 ms`, title verified |
| **Google Search** (`google.com/search?q=...`) | **Pass** | Loaded in `571 ms`, 1 tracker blocked |
| **Reddit** (`reddit.com/r/programming/`) | **Pass** | Navigated in `1,931 ms` (reached Reddit challenge page; did not bypass anti-bot gate) |
| **YouTube** (`youtube.com/`) | **Pass** | Loaded in `3,000 ms`, title verified |
| **Gmail** (`mail.google.com/`) | **Pass** | Loaded in `2,488 ms`, 2 trackers blocked, login flow intact |
| **Google Docs** (`docs.google.com/`) | **Pass** | Loaded in `2,257 ms`, Google sign-in intact |
| **Split View** | **Pass** | Enabled & switched panes cleanly (`SplitViewVerified = true`) |
| **Reader Mode** | **Pass** | Extracted **46** structured content blocks from Wikipedia (`ReaderModeVerified = true`) |
| **Ad & Tracker Blocking** | **Pass** | Blocked `google-analytics.com` script & `doubleclick.net` pixel on local HTTP test (`AdBlockLocalBlockedCount = 2`) |
| **Background Suspension** | **Pass** | Suspended 6/6 eligible background tabs (`-43.1%` aggregate WS) |
| **Tab Reclamation & Restore** | **Pass** | Discarded 6/6 eligible background WebViews (`-62.8%` aggregate WS) |
| **Private Window Isolation** | **Pass** | Private sentinel URL absent from SQLite `history` after closing Private window |
| **Sustained Churn (8-Tab Cycle)** | **Pass** | Opened, navigated, and closed 8 consecutive tabs; Host App Private settled at `115.38 MB`, zero crash logs |
| **Application Shutdown** | **Pass** | Exit code `0`, `running.lock` cleaned, `crash.log` absent |

## 3. Installer & Deployment Verification

- **Installer Tested**: `artifacts\installer\MewBrowserSetup-win-x64.exe` (`8.54 MB`).
- **Silent Install**: `SETUP_EXIT=0`, `MewBrowser.exe` deployed cleanly to target directory.
- **Installed Launch**: `INSTALLED_ALIVE=True`, window title `'Mew'`.
- **Clean Uninstall**: `UNINSTALL_EXIT=0`, executable cleanly removed (`REMAINING_EXE=False`).
- **MSIX Package**: Generated cleanly via `makeappx.exe` (`artifacts\installer\MewBrowser-win-x64.msix`, `11.18 MB`).
- **Display Scaling Environment**: Verified on `1920x1200` at `96 DPI` (100% scale); `PerMonitorV2` DPI awareness enabled in `app.manifest`.
