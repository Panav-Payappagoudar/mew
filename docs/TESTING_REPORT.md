# Mew Browser — Testing Report (`v1.1.2`)

*(See also [Hardening Audit Report (v1.1.2)](HARDENING_AUDIT_REPORT.md) and [Performance Benchmarks](BENCHMARKS.md).)*

## 1. Automated Unit Tests (`Browser.Tests`)

Executed via `dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build` after the final code edits:
- **Total**: 33 tests | **Passed**: 33 | **Failed**: 0 | **Skipped**: 0

### Coverage Breakdown
- `AddressInputParserTests` (8 tests): Empty input, bare domain auto-HTTPS upgrade, `localhost` port handling, multi-word & single-word search query fallback, explicit `http://`, `mew://newtab`, and custom search engine `http`/`https` scheme restriction (`SearchEngineRegistry`).
- `TabManagerTests` (9 tests): Tab creation & ordering, close & closed-tab stack restoration, closing last tab resets to Start Page, pinning partition & boundary clamping during drag-reorder, Close Other Tabs keeping pinned tabs, Tab Group creation/assignment/ungrouping, Private tab exclusion from closed-tab history, and `RemoveSpaceTabsAndGroups` cleanly deleting spaces without orphan `"New Tab"` models.
- `TabLifecycleEvaluatorTests` (4 tests): Active/audio/loading tab protection, unsaved form input (`HasUnsavedInputHint`) protection against auto-suspend/discard, LRU reclamation when exceeding `MaxActiveLiveWebViews`, and `MemoryMetricsSnapshot` role aggregation.
- `StorageAndReaderTests` (6 tests): SQLite `SettingsStore`, `BookmarkStore`, `HistoryStore`, `SessionStore` (excluding private tabs, restoring `Unloaded`), `WorkspaceManager` space switching, `OmniboxSuggestionService` ranking, `ReaderHtmlBuilder` HTML encoding & `javascript:` URL filtering, and `SqliteDatabase` corrupted database quarantine + clean rebuild (`WasDatabaseRecovered = true`).
- `AdBlockFilterEngineTests` (6 tests): EasyList/hosts rule parsing, `$third-party` + allowlist evaluation, `$domain=inc|~ex` domain scoping & safe cosmetic CSS selector filtering (`BuildCosmeticHideCssForHost`), non-breakage across major web properties, `AppUpdateChecker` semantic version comparison, and `AppUpdateChecker.IsSafeReleaseUrl` GitHub HTTPS URL enforcement.

## 2. Live Website Compatibility & End-to-End Audit (`--audit-suite`)

Executed against the `v1.1.2` Release build (`artifacts\audit-final-v1.1.2.json`, `AUDIT_EXIT=0`) in an isolated temp profile directory (`%TEMP%\MewBrowserVerify_<pid>`):

| Website / Scenario | Status | Measured Details |
|---|---|---|
| **Wikipedia** (`en.wikipedia.org/wiki/Web_browser`) | **Pass** | Loaded in `1,612 ms`, Reader Mode verified |
| **GitHub** (`github.com/microsoft/WindowsAppSDK`) | **Pass** | Loaded in `2,041 ms` |
| **Google Search** (`google.com/search?q=...`) | **Pass** | Loaded in `1,716 ms`, `1` tracker blocked |
| **YouTube** (`youtube.com/`) | **Pass** | Loaded in `4,320 ms`, `1` tracker blocked (`ConnectionAborted` race fixed) |
| **MDN Web Docs** (`developer.mozilla.org/...`) | **Pass** | Loaded in `871 ms` |
| **Reddit** (`reddit.com/r/programming/`) | **Pass** | Reached challenge page cleanly in `1,765 ms` (did not bypass anti-bot check) |
| **Gmail** (`mail.google.com/`) | **Pass** | Loaded in `2,086 ms`, `2` trackers blocked, sign-in flow intact |
| **Google Docs** (`docs.google.com/`) | **Pass** | Loaded in `1,732 ms`, sign-in flow intact |
| **Stack Overflow** (`stackoverflow.com/questions`) | **Pass** | Settled in `933 ms` without spurious error overlay on Cloudflare challenge |
| **Microsoft Learn** (`learn.microsoft.com/.../winui3/`) | **Pass** | Loaded in `1,807 ms`, `1` tracker blocked |
| **Simultaneous Downloads & Filename Sanitization** | **Pass** | Concurrent loopback downloads (`mew_audit_1.txt` + `CON.txt` -> sanitized `_CON.txt`) completed (`Downloads=True(2)`) |
| **Network Disconnect / Reconnect Recovery** | **Pass** | Failed navigation (`nonexistent.mew.invalid`) cleanly surfaced error state & cleared on recovery to local HTTP `200` (`DisconnectRec=True`) |
| **Suspended Tab Restoration** | **Pass** | Suspended 8 background tabs + EcoQoS, discarded & restored cleanly (`SuspRestore=True`) |
| **Rapid Tab Churn & Closure** | **Pass** | Rapid tab create/switch/close completed cleanly (`Churn=True`) |
| **Workspace Switching & Deletion** | **Pass** | Space switch & `DeleteSpace` verified (`Workspace=True`) |
| **Split View & Active Pane Focus** | **Pass** | Enabled & verified active secondary focus (`Split=True`) |
| **Reader Mode** | **Pass** | Extracted readable article blocks (`Reader=True`) |
| **Ad & Tracker Blocking** | **Pass** | Verified domain + cosmetic blocking on live sites and loopback suite (`AdBlock=True`) |
| **Private Window Isolation** | **Pass** | Ephemeral history/cookies isolated & cleaned (`Priv=True`) |
| **Command Palette (`Ctrl+K`)** | **Pass** | Populated, filtered & closed (`Palette=True`) |
| **Collapsible Tab Groups** | **Pass** | Rendered, collapsed, renamed & ungrouped (`Groups=True`) |
| **Per-Tab Renderer Attribution** | **Pass** | Mapped live WebView2 renderers (`Attr=True`) |
| **Disk Favicon Cache** | **Pass** | Cached **10** `.png` favicons in isolated temp storage (`Favs=10`) |

## 3. Reliability, Failure Recovery & Installed `v1.1.2` Verification

- **Packages Verified**:
  - `MewBrowserSetup-Standalone-win-x64.exe` (**44.54 MB** / `46,707,658` bytes)
  - `MewBrowserSetup-win-x64.exe` (**8.55 MB** / `8,970,067` bytes)
  - `MewBrowser-win-x64.msix` (**11.22 MB** / `11,765,706` bytes)
- **Clean Install & Upgrade Preservation**: Installed `v1.1.2.0` (`INSTALLED_VER=1.1.2.0`, `FINAL_LOCAL_INSTALL_EXIT=0`, `UPGRADE_TO_112_EXIT=0`), verifying seeded SQLite bookmark (`UpgradeSentinel`) survived an in-place upgrade intact (`USER_DATA_PRESERVED_ON_UPGRADE=True`).
- **Corrupted Database Recovery**: Planted corrupted `mew.db` in user data folder; `v1.1.2.0` quarantined the bad file (`mew.db.corrupt.<timestamp>`) via `PRAGMA quick_check(1)`, rebuilt schema cleanly, and kept shell alive (`INSTALLED_CORRUPT_ALIVE=True TITLE=Mew`).
- **WebView2 Init Failure Resilience**: Simulated uncreatable WebView2 user-data directory; `AppPaths` / `WebView2TabHost` caught initialization failure safely and kept the shell responsive (`WV2_INIT_FAILURE_ALIVE=True TITLE=New Tab — Mew`).
- **3-Tab Restart & Lazy Session Restoration**: Relaunched installed `v1.1.2.0` with 3 saved tabs (`Restored 3 tabs across 1 spaces (all background tabs lazy/unloaded)`), initializing only **1** active `WebView2TabHost` (`865 ms` warm startup vs `1,367 ms` cold).
- **Mid-Navigation Graceful Shutdown**: Closed installed `v1.1.2.0` while page loads were in-flight; process exited cleanly (`INSTALLED_MID_NAV_EXIT=True LOG_ERRORS=0 CRASH_LOG=False LOCK=False`).
- **Display Scaling Environment**: Verified on `1920x1200` at `96 DPI` (100% scale); `PerMonitorV2` DPI awareness + `XamlRoot.Changed` recalculation implemented for multi-DPI systems.
