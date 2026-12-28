# Mew Browser — Testing Report (`v1.1.0`)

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

Executed against the `v1.1.0` Release publish binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`) with real Microsoft Edge WebView2 Runtime `159.0.4402.78`:

| Target / Scenario | Status | Measured Details |
|---|---|---|
| **Wikipedia** (`en.wikipedia.org/wiki/Web_browser`) | **Pass** | Loaded in `1,953 ms`, title `Web browser - Wikipedia` verified |
| **GitHub** (`github.com/microsoft/WindowsAppSDK`) | **Pass** | Loaded in `1,286 ms`, title verified |
| **Google Search** (`google.com/search?q=...`) | **Pass** | Loaded in `1,702 ms`, 1 tracker blocked |
| **Reddit** (`reddit.com/r/programming/`) | **Pass** | Navigated in `1,851 ms` (reached Reddit challenge page; did not bypass anti-bot gate) |
| **YouTube** (`youtube.com/`) | **Pass** | Loaded in `3,021 ms`, title `YouTube` verified |
| **Gmail** (`mail.google.com/`) | **Pass** | Loaded in `2,501 ms`, 2 trackers blocked, login flow intact |
| **Google Docs** (`docs.google.com/`) | **Pass** | Loaded in `2,724 ms`, sign-in flow intact |
| **Command Palette (`Ctrl+K`)** | **Pass** | Modal opened, populated items, filtered by query `"Settings"`, closed cleanly (`CommandPaletteVerified = true`) |
| **Collapsible Tab Groups** | **Pass** | Header rendered in `RegularRows`, collapse hid non-active group tabs, rename & ungroup succeeded (`CollapsibleGroupsVerified = true`) |
| **Disk Favicon Cache** | **Pass** | Persisted **7** real `.png` favicons under `%LOCALAPPDATA%\MewBrowser\Favicons` (`CachedFaviconFiles = 7`) |
| **Per-Tab Process Attribution** | **Pass** | Attributed **8** processes via `GetProcessExtendedInfosAsync()` (`PerTabProcessAttributionVerified = true`, `AttributedProcessCount = 8`) |
| **Split View & Active Pane Focus** | **Pass** | Enabled cleanly, verified active secondary focus (`SplitViewVerified = true`) |
| **Reader Mode** | **Pass** | Extracted **46** structured content blocks from Wikipedia (`ReaderModeVerified = true`) |
| **Ad & Tracker Blocking** | **Pass** | Blocked `google-analytics.com` script & `doubleclick.net` pixel on local HTTP test (`AdBlockLocalBlockedCount = 2`) |
| **Background Suspension + EcoQoS** | **Pass** | Suspended 6/6 eligible background tabs + applied EcoQoS on non-shared renderers (`-36.9%` aggregate WS) |
| **Tab Reclamation & Restore** | **Pass** | Discarded 6/6 eligible background WebViews (`-59.9%` aggregate WS, `-48.7%` aggregate private commit) |
| **Private Window Isolation** | **Pass** | Private sentinel URL absent from SQLite `history` after closing Private window (`PrivateIsolationVerified = true`) |
| **Sustained Churn (8-Tab Cycle)** | **Pass** | Opened, navigated, and closed 8 consecutive tabs; Host App Working Set settled at `26.0 MB` (`134.2 MB` Private), zero crash logs |
| **Application Shutdown** | **Pass** | Exit code `0`, `running.lock` removed, `crash.log` absent |

## 3. Installer, Registry & Deployment Verification

- **Lightweight Installer Tested**: `artifacts\installer\MewBrowserSetup-win-x64.exe` (`8.55 MB` / `8,965,862` bytes).
- **Standalone Installer Verified**: `artifacts\installer\MewBrowserSetup-Standalone-win-x64.exe` (`44.55 MB` / `46,716,339` bytes) — standalone smoke launch `STANDALONE_ALIVE=True`.
- **Silent Install**: `SETUP_EXIT=0`, `EXE_EXISTS=True`.
- **Default Browser (`HKCU`) Registration**: Verified `HKCU:\Software\RegisteredApplications\MewBrowser`, `URLAssociations\https = MewBrowserHTML`, and `HKCU:\Software\Classes\MewBrowserHTML\shell\open\command`.
- **CLI URL Launch**: Launching installed `MewBrowser.exe https://example.com/` succeeded (`INSTALLED_ALIVE=True`, window title `'Example Domain — Mew'`).
- **Clean Uninstall**: `UNINSTALL_EXIT=0`, executable removed (`REMAINING_EXE=False`), `HKCU` registration & class keys cleanly removed (`REMAINING_REG_APP=False`, `REMAINING_REG_CLS=False`).
- **MSIX Package**: Built cleanly via `makeappx.exe` (`artifacts\installer\MewBrowser-win-x64.msix`, `11.21 MB` / `11,750,518` bytes).
- **Display Scaling Environment**: Verified on `1920x1200` at `96 DPI` (100% scale); `PerMonitorV2` DPI awareness enabled in `app.manifest`.
