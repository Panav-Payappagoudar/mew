# Mew Browser — Development Log

## 2026-12-28 — v1.0.0 Baseline (Phases 1–6 Completed)

### Environment Audit & Tooling
- **OS**: Windows (`10.0.26300.0`, x64, `96 DPI`)
- **WebView2 Runtime**: `159.0.4402.78`
- **Windows App Runtime**: `2.7.2.0`
- **.NET SDK**: Installed `.NET 10.0.405` SDK (`%LOCALAPPDATA%\Microsoft\dotnet`)
- **Packaging Tools**: Inno Setup `6.7.3` (`ISCC.exe`) and Windows SDK `10.0.19041.0` (`makeappx.exe`)

### Baseline Implementation
- Built `Browser.Core` + `Browser` WinUI 3 shell, single shared `CoreWebView2Environment`, lazy `Unloaded` tabs, `TrySuspendAsync` + LRU `DiscardAndRelease`, SQLite WAL persistence across 9 domain stores, Spaces, 3×3 Grid Split View, Reader Mode, EasyList/hosts `WebResourceRequested` blocking, Private Windows (`Ctrl+Shift+N`), Light/Dark/System themes, benchmarks, and `v1.0.0` installers (`MewBrowserSetup-win-x64.exe`, `MewBrowserSetup-Standalone-win-x64.exe`, `MewBrowser-win-x64.msix`).

---

## 2026-12-28 — v1.1.0 Release: Everyday Polish, Diagnostics, & Windows Integration

### Implemented Enhancements
1. **Command Palette (`Ctrl+K`)**: Instant modal overlay searchable across open tabs (including cross-space switching), bookmarks, history, site allowlist toggling, and shell actions (`PaletteItems`).
2. **Collapsible Tab Group Headers**: Added `SidebarGroupHeaderViewModel` + `SidebarRowTemplateSelector` in `VerticalSidebarView` allowing click-to-collapse/expand (keeping the active tab accessible) and right-click context actions (Rename, Ungroup, Close Group).
3. **Disk Favicon Cache**: Extended `FaviconCacheService` to save non-private PNG favicons under `%LOCALAPPDATA%\MewBrowser\Favicons` and preload icons for unloaded session tabs at startup (`PreloadDiskFaviconsAsync()`). Resolved WinRT `IRandomAccessStream` early-disposal bug during decode + persistence.
4. **Sidebar Inline Download Progress & Split Pane Focus Border**: Added compact live download progress strip at the bottom of `VerticalSidebarView` and top 3px accent focus bars + strip indicators for the active Split View pane.
5. **Native Start Page Quick Pins**: Surfaced top bookmarks and most-visited history as native XAML tiles below the Start Page search box without spawning WebView2 processes.
6. **Installer Size Optimization**: Added `<SatelliteResourceLanguages>en-US;en</SatelliteResourceLanguages>` to strip unused satellite packs (`8.55 MB` lightweight setup, `44.55 MB` standalone setup, `11.21 MB` MSIX). Verified `PublishReadyToRun` trade-off to protect the `< 10 MB` lightweight target.
7. **Per-Tab Renderer Attribution & EcoQoS**: Updated `ProcessMemoryProfiler.CaptureSnapshotAsync()` via `GetProcessExtendedInfosAsync()` (`AssociatedFrameInfos`) and added `ProcessPowerHelper.SetEcoQoS()` (`SetProcessInformation` / `ProcessPowerThrottling`) on suspended non-shared background renderer PIDs.
8. **WebView2 Shortcut Guard**: Wired `WebView2TabHost.PreviewKeyDown` (`ShellShortcutPressed`) to `MainWindow.HandleShellShortcut(...)` so shell shortcuts stay responsive when page elements hold focus.
9. **$domain= Filtering, Cosmetic CSS Hiding & Site Shield Flyout**: Extended `EasyListParser`/`FilterEngine` with `$domain=` include/exclude scopes and safe cosmetic CSS selector injection (`__mew_cosmetic`), plus an inline address-bar Site Shield `Flyout`.
10. **Default Browser Registration & CLI URL Launch**: Registered `HKCU` `StartMenuInternet`, `RegisteredApplications`, `http`/`https`, and `.html`/`.htm` associations in Inno Setup installers and `Package.appxmanifest`, and handled URL/file launch arguments in `App.xaml.cs`.
11. **GitHub Releases Update Checker**: Added `AppUpdateChecker` (`Core` unit-tested version comparison) and integrated update checking into `SettingsDialog`.

---

## 2026-12-28 — v1.1.1 Hotfix Release: Installer Payload Hygiene, Verification Profile Isolation & UI Polish

### Fixed Bugs
- **Mixed Lightweight/Standalone `.NET` Failure**: Added `DeleteAppPayload` pre-install cleanup in `CurStepChanged(ssInstall)` + `CloseApplications=yes` across both `MewBrowser.iss` and `MewBrowser-Standalone.iss` so switching or upgrading between Standalone and Lightweight installers never leaves orphaned `hostfxr.dll` / runtime binaries that trigger false `"You must install or update .NET"` errors. Also added explicit `.NET 10` prerequisite detection in `MewBrowser.iss`.
- **Verification Profile Pollution**: Isolated `--verify-suite` runs in `App.xaml.cs` into `%TEMP%\MewBrowserVerify_<pid>` and cleaned up on exit so automated tests never populate the user's `%LOCALAPPDATA%\MewBrowser\mew.db` with verification tabs (`Gmail`, `Wikipedia`, etc.).
- **Single-Instance Activation & URL Handoff**: Added named OS `Mutex` + `NamedPipeServerStream`/`NamedPipeClientStream` in `App.xaml.cs` so opening Mew again (or opening an external link as default browser) activates the existing window and opens the URL without spawning competing SQLite writers or false `"Session recovered"` crash banners.
- **Sidebar & UI Fixes**: Fixed in-place `SidebarGroupHeaderViewModel.Sync()` updates when renaming groups or collapsing sidebar, mapped collapsed-group tab drag reordering cleanly via next visible neighbor in `SidebarViewModel.CommitDragReorder`, added Performance button to the expanded sidebar utility bar, cleared disk favicons inside `PrivacyService.ClearBrowsingDataAsync()`, added `CommandPaletteOverlay` `Escape` `PreviewKeyDown`, auto-focused Address Bar when toggling Split View onto a blank tab, and synced `WebView2.DefaultBackgroundColor` with Light/Dark theme.

---

## 2026-12-28 — v1.1.2 Hardening Audit & Quality Release

Conducted a full line-by-line engineering, security, reliability, and performance audit across `Browser.Core`, `Browser`, `Tests/Browser.Tests`, and `installer` (zero new features added):

### Fixed Bugs & Hardening Improvements
- **WebView2 Security & Protocol Guards**: Re-enabled Chromium SmartScreen protection (removed `--disable-features=msSmartScreenProtection`), enforced `PipeOptions.CurrentUserOnly` and strict external launch URI filtering (`App.xaml.cs`), blocked `http/https -> file://` redirected navigations and validated `Sender.Source` on `WebMessageReceived` (`WebView2TabHost.cs`), blocked unsafe external protocol schemes (`file`, `ms-msdt`, `shell`, etc.) and custom search schemes (`SearchEngineInfo.cs`), enforced GitHub repository HTTPS URLs in `AppUpdateChecker.IsSafeReleaseUrl`, and added HTTPS + 10 MB payload limits to `FilterListUpdater`.
- **SQLite, WebView2 & Mid-Navigation Recovery**: Added `PRAGMA quick_check(1)` + `.corrupt.<timestamp>` quarantine/rebuild (`SqliteDatabase.cs`), deferred WebView2 directory failures so shell displays error UI (`AppPaths.cs`, `WebView2TabHost.cs`), guarded `_disposed` / `_initLock` disposal races + invalidated crashed browser environments (`WebView2EnvironmentService.cs`), filtered superseded `NavigationId` callbacks + `HttpStatusCode == 0` error overlays so YouTube `ConnectionAborted` and server Cloudflare responses render cleanly without false error pages (`WebView2TabHost.cs`), and cleared `tab.LastErrorText` on new navigation start (`MainWindow.xaml.cs`).
- **Downloads, Concurrency & State Lifecycle**: Added filename / reserved Windows device name sanitization (`CON` -> `_CON.txt`) + safe folder fallback + private download cancellation (`DownloadManagerService.cs`), serialized WinUI `ContentDialog` prompts via `SemaphoreSlim` (`MainWindow.xaml.cs`, `PrivacyService.cs`), moved Private Window profile cleanup onto `AppWindow.Closing` with a 1.5s bounded timeout (`MainWindow.xaml.cs`), added `ITabManager.RemoveSpaceTabsAndGroups` (`TabManager.cs`, `WorkspaceManager.cs`) to eliminate orphan tabs on Space deletion, unified cross-space Command Palette/omnibox switching (`MainWindowViewModel.cs`), and added `XamlRoot.Changed` listener + `AutomationProperties.Name` accessibility polish (`MainWindow.xaml` / `.xaml.cs`, `VerticalSidebarView.xaml.cs`).

### Verification & Release Results
- **Unit Tests**: **33/33 passed** (`0` failed, `0` skipped).
- **Live `--audit-suite` (`v1.1.2`) & Clean Edge Comparison**: **10/10** test sites passed, all 13 feature/reliability gates passed, `2.04%` idle CPU (vs Edge `6.06%`), `-75.4%` Private Commit on 1 blank tab vs Edge (`93.2 MB` vs `378.4 MB`), `-21.5%` Private Commit across 10 active sites vs Edge (`1,352.5 MB` vs `1,722.6 MB`), `-38.5%` Private Commit after closing 9 of 10 tabs vs Edge (`697.7 MB` vs `1,134.7 MB`). See [Hardening Audit Report (v1.1.2)](HARDENING_AUDIT_REPORT.md).
- **Packaged Sizes (`v1.1.2`)**: `MewBrowserSetup-win-x64.exe` (`8.55 MB`), `MewBrowserSetup-Standalone-win-x64.exe` (`44.54 MB`), `MewBrowser-win-x64.msix` (`11.22 MB`).

---

## 2026-12-28 — v1.2.0 UX, Interaction & Windows Native Experience Overhaul

Conducted a full UX, keyboard shortcut, Windows window-management, animation, and visual consistency overhaul (documented in [UX Overhaul Audit](UX_OVERHAUL_AUDIT.md) and [UX Overhaul Report](UX_OVERHAUL_REPORT.md)):

### Key Architectural & UX Fixes
- **Centralized Shortcut System (`ShortcutRegistry`)**: Freed `Ctrl+K` / `Ctrl+E` for Chrome/Edge omnibox search (`? ` mode), moved Command Palette to user-configurable non-conflicting default `Ctrl+Shift+P` (configurable in `SettingsDialog`), added missing `Ctrl+N`, `Ctrl+Shift+R` / `Ctrl+F5` (DevTools `Page.reload` hard reload), `Ctrl+P` (`ShowPrintUI`), `Ctrl+S` (`ShowSaveAsUIAsync`), `Ctrl+O` (`FileOpenPicker`), `Ctrl+NumPad0..9`, `Ctrl+Shift+=`, `F3`/`Shift+F3`/`Shift+Enter`, routed XAML shortcuts deterministically via `RootGrid_PreviewKeyDown`, disabled competing built-in WebView2 browser accelerators (`AreBrowserAcceleratorKeysEnabled = false`), suppressed shortcuts during open modal dialogs/popups, and deferred `Ctrl+B` when web editable DOM elements (`mew:edit:1`) hold focus.
- **Windows Window Management & Multi-Window**: Isolated per-window `TabManager`/`WorkspaceManager`/`SplitViewState` in `App.xaml.cs` so `Ctrl+N` creates independent normal windows and closing any single window keeps IPC/mutex/other windows alive cleanly until the final window closes; added `WindowPlacementHelper` (Win32 `EnumDisplayMonitors`/`GetMonitorInfo` disconnected-monitor clamping, `WM_GETMINMAXINFO` `520x400` DPI-scaled minimum bounds, `window_placement_v1` SQLite persistence), `TitleBarHeightOption.Tall` alignment, and pre-fullscreen maximize restoration across `F11`. *(Fixed unpacked CsWinRT `DisplayArea.FindAll()` `InvalidCastException` caught during initial live test.)*
- **Unified Motion, Design System & Focus**: Created GPU-friendly `MotionSystem` honoring `Windows.UI.ViewManagement.UISettings.AnimationsEnabled` reduced-motion, eliminated sidebar `.Clear()` container rebuilds with minimal `SyncObservableDiff`, removed per-hover brush allocations, serialized sidebar dialogs through `MainWindow.ShowModalDialogAsync` with focus restoration stack, added `TransparentInputTextBoxStyle` & button visual states in `ThemeResources.xaml`, made overlays/dialogs responsive, added empty states, and replaced the `120 ms` omnibox delay hack with descendant focus detection.

### Verification Results (`v1.2.0`)
- **Unit Tests**: **40/40 passed** (`0` failed, `0` skipped).
- **Live `--audit-suite` + `--ux-audit`**: **10/10** sites passed, all 13 audit gates passed, all UX gates (`MinWindowSizeEnforced`, `MaximizeAndFullScreenRestoreVerified`, `MultiWindowIsolationVerified`, `ShortcutCtrlKSearchVerified`, `ShortcutCtrlShiftPPaletteVerified`, `WebEditableCtrlBDeferredVerified`, `HardReloadVerified`, `ThemeSwitchVerified`, `RapidTabChurnVerified`, `SpaceSwitchingVerified`, `SplitViewVerified`, `MenuCycleVerified`) passed, and installed `v1.2.0.0` passed SQLite placement & simulated disconnected-monitor (`X=4600 -> 410,240`) clamping cleanly.
- **Packaged Sizes (`v1.2.0`)**: `MewBrowserSetup-win-x64.exe` (`8.59 MB`), `MewBrowserSetup-Standalone-win-x64.exe` (`44.57 MB`), `MewBrowser-win-x64.msix` (`11.25 MB`).

---

## 2026-12-28 — Daily-Driver Master Plan: Stage 1 Completed (Architecture Validation, Critical Stability Fixes & Regression Infrastructure)

- **SQLite Schema Versioning & Backup (`SqliteDatabase`)**: Added `PRAGMA user_version` baseline (`v1`), ordered `DatabaseMigration` transactional pipeline with automatic pre-upgrade `.bak.v{old}` snapshot creation, `GetSchemaVersion()`, and online WAL-safe `BackupToFile(...)`.
- **Event-Handler Leak & Private Download Isolation Fix (`SidebarViewModel`, `DownloadManagerService`, `LibraryDialog`, `MainWindow`)**: Implemented `IDisposable` on `SidebarViewModel` detaching singleton `_downloadManager`, `ITabManager`, `WorkspaceManager`, and tracked `DownloadItemViewModel` handlers on window close; tagged downloads with `IsPrivate` so private downloads no longer appear in normal window UIs.
- **WebView2 Crash Recovery & Host Disposal (`WebView2TabHost`, `MainWindow`)**: Added `ControlRecreated` recovery when Chromium renderer/browser processes fail (`RenderProcessExited`, `RenderProcessUnresponsive`, `BrowserProcessExited`) so Reload rebuilds a fresh `WebView2` control and resumes navigation cleanly while isolating non-fatal `FrameRenderProcessExited`; fixed mid-init `_initLock` disposal leak and serialized/cleaned `_readerWebView` on exit.
- **Log Rotation & UI Error Guard (`RingFileLoggerProvider`, `MainWindow`)**: Added `2 MB` rolling log rotation (`mew.log` -> `mew.previous.log`) and defensive SQLite error handling on `RecordVisit`.
- **Verification**: `Browser.sln` (`Release | x64`) built with `0` warnings / `0` errors; **44/44** xUnit tests passed; live `--stage1-stability` passed (`STAGE1_EXIT=0`, `ZeroEventHandlerLeaks=true` across 6-window churn, real Chromium renderer kill + recovery `RendererCrashRecoveredReload=true`, Reader cleanup `true`, mid-nav tab close `true`).

---

## 2026-12-28 — Daily-Driver Master Plan: Stage 2 Completed (OAuth, Popups, Multi-Window Auth, Cross-Window Tabs & Omnibox Polish)

- **OAuth / `window.opener` / Popup Lifecycle (`WebView2TabHost`, `PopupBrowserWindow`, `PopupPolicy`, `MainWindow`)**: Replaced destructive `args.Handled = true` stub with deferred `args.NewWindow` child core initialization, `CoreWebView2WindowFeatures` sizing clamped inside monitor bounds, `PopupBrowserWindow` compact OAuth window chrome (HTTPS/origin pill, back/forward/reload, "Open in Tab", theme sync, automatic close via `CoreWebView2.WindowCloseRequested`, and `MaxOpenChildPopups = 6` flood cap), and same-window `window.open` / `target="_blank"` tab opening while preserving `window.opener` and `window.close()`.
- **Unsolicited Popup Blocker & Per-Site Permission (`PopupPolicy`, `MainWindow`, `MainWindow.xaml`)**: Gated non-user-initiated popups (`!args.IsUserInitiated`) against `"Popups"` `SitePermissionStore` rules (and in-memory session-only allowlist for Private windows), surfacing a non-intrusive `InfoBar` with `"Open once"` and `"Always allow"`.
- **Shared Multi-Window Auth Profile (`MainWindow.GetOrCreateTabHost`)**: Unified non-private profile naming to `"Default"` (instead of per-Space random `Space_<guid>`) so logins/SSO/cookies persist seamlessly across `Ctrl+N` windows and Spaces, while retaining strict `Private_<WindowId>` isolation for Private windows.
- **Cross-Window Tab Transfer & Search (`WindowCoordinationCallbacks`, `App.xaml.cs`, `ITabManager.RemoveTabWithoutRecordingHistory`, `OmniboxSuggestionService`, `VerticalSidebarView`)**: Added privacy-enforced `"Move Tab to Window"` (`Move to New Window` or target matching window) without polluting `ClosedHistory`, `@tabs`/`@bookmarks`/`@history` omnibox scope filters with cross-window open-tab activation, Command Palette cross-window tab switching + `"Move Active Tab to New Window"`, and a `2px` top navigation loading `ProgressBar`.
- **Verification**: `Browser.sln` (`Release | x64`) built with `0` warnings / `0` errors; **49/49** xUnit tests passed; live `--stage2-oauth-window` (`14/14` checks true including real OAuth redirect + `window.opener.postMessage` + `window.close()`, unsolicited `!userGesture` popup blocking, shared cross-window SSO cookie, Private cookie isolation, cross-window tab transfer + cross-privacy rejection, `@tabs`, `PublicKeyCredential`, and GitHub/Google/Microsoft login page loads), `--stage1-stability` (`STAGE1_EXIT=0`), and `--ux-audit` (`UX_EXIT=0`) all passed with `%LOCALAPPDATA%\MewBrowser` remaining untouched.

---

## 2026-12-29 — Daily-Driver Master Plan: Stage 3 Completed (Session Persistence, Closed-Tab Recovery, Bookmarks, History & Downloads)

- **Schema v2 Migration & Closed-Tab Session Persistence (`AppDatabaseMigrations`, `SqliteDatabase`, `ClosedTabStore`, `TabManager`, `SessionPersistenceService`)**: Implemented production SQLite v1 -> v2 migration (`bookmarks.order_index`, `bookmarks.show_on_bar`, `bookmark_folders`, `idx_bookmarks_folder_order`) with automatic `.bak.v1` snapshot creation; wired `TabManager.TabClosedRecorded` & `TabManager.LoadClosedHistory` to `ClosedTabStore` so `Ctrl+Shift+T` restores recently closed tabs across browser restarts (`PopLatest()` on reopen), plus fixed `MainWindow.OnAppWindowClosing` / `OnWindowClosed` so closing a Private or secondary window does not cancel unrelated normal downloads.
- **Bookmarks Bar, Nested Folders, HTML Import/Export & Deduplication (`BookmarkStore`, `BookmarkHtmlCodec`, `MainWindow`, `LibraryDialog`, `ShortcutRegistry`, `BrowserSettings`)**: Added hierarchical slash-delimited nested folders (`Work/Engineering/Specs`), inline edit/add/folder creation in `LibraryDialog` (avoiding WinUI nested `ContentDialog` crashes), Chromium-compatible Netscape `bookmarks.html` export & safe scheme-validated import, URL normalization deduplication prioritizing `ShowOnBar`, and slim native Bookmarks Toolbar (`Ctrl+Shift+B`) toggled from menu, shortcut, or `SettingsDialog`.
- **Browsing History Grouping & Time-Period Clearing (`HistoryStore`, `LibraryDialog`)**: Added local date-bucket grouping (`Today`, `Yesterday`, formatted dates) and `DeleteSince(cutoffUtc)` (`Last hour`, `Last 24 hours`, `Last 7 days`, `Last 4 weeks`, `All time`), strictly excluding Private windows.
- **Download Manager Pause/Resume/Retry/Safety (`DownloadManagerService`, `DownloadItemViewModel`, `LibraryDialog`, `SettingsDialog`, `MainWindow`)**: Fixed critical runtime bug discovered against WebView2 `159.0` where `op.Pause()` fires `CoreWebView2DownloadInterruptReason.UserPaused` rather than only `UserCanceled`; added smoothed throughput + ETA display, truthful `CanResume`-gated `Resume()`, `Cancel()`, HTTP `Retry`, crash/restart stale `"InProgress"` -> `"Interrupted"` recovery, duplicate filename numbering, executable confirmation warning banner before launching `.exe`/`.msi`/script downloads, Explorer `/select`, completion `InfoBar` toast with clean unsubscription, and `SettingsDialog` download folder `FolderPicker`.
- **Verification**: `Browser.sln` (`Release | x64`) built with `0` warnings / `0` errors; **53/53** xUnit tests passed; live `--stage3-library-session` (`STAGE3_EXIT=0`, Schema `v2`, Bookmarks Bar + Netscape HTML round-trip, deduplication, normal vs private history & range clearing, closed-tab restore across simulated restart, real HTTP download Pause/Resume/Complete, toast, duplicate `(1)` filename, Cancel/CanRetry, Private download exclusion, and SQLite download persistence), `--stage1-stability` (`STAGE1_EXIT=0`), and `--stage2-oauth-window` (`STAGE2_EXIT=0`, 14/14 true) all passed.

---

## 2026-12-29 — Daily-Driver Master Plan: Stage 4 Completed (Security, TLS Certificates, Site Permissions, Cookies & Private Browsing)

- **TLS Certificate Inspection, Mixed Content & Navigation Security (`WebView2TabHost`, `SecurityNavigationPolicy`, `MainWindowViewModel`, `MainWindow`)**: Integrated CDP `Security.visibleSecurityStateChanged` + `Security.securityStateChanged` and native `CoreWebView2.ServerCertificateErrorDetected` handling (`SiteSecuritySnapshot`), exposing dynamic address-bar security icons (`\uE72E` secure lock, `\uE7BA` HTTP warning, `\uE814` TLS error) and issuer/protocol/expiry + mixed-content warnings inside `SiteShieldFlyout`; blocked untrusted certificates by default (`Cancel`) with explicit user confirmation prompt for local/dev exceptions, and hardened `http/https -> file://` navigation filtering to block renderer-initiated transitions unconditionally while allowing explicit user address-bar / `Ctrl+O` file opens.
- **Granular Site Permissions, Cookie Inspector & Per-Origin Storage (`PrivacyService`, `PrivacyDialog`, `SitePermissionStore`)**: Added profile-wide searchable Cookie Manager (`GetCookiesAsync(string.Empty)`), individual cookie deletion, single-origin wipe (`ClearOriginStorageAsync` clearing origin cookies + `localStorage` + `sessionStorage` + `caches` + `ServiceWorkers` + `indexedDB`), interactive current-site & global permission controls (`Grant`/`Block`/`Revoke` across Camera, Microphone, Location, Notifications, Clipboard, Automatic Downloads, Pop-ups, Autoplay), time-range `Clear Browsing Data` (`Last hour`, `Last 24h`, `Last 7d`, `Last 4w`, `All time`), TLS exception reset, and transparent Private Browsing privacy-scope disclosure.
- **Verification**: `Browser.sln` (`Release | x64`) built with `0` warnings / `0` errors; **56/56** xUnit tests passed; live `--stage4-security-privacy` (`STAGE4_EXIT=0`: `ValidHttpsTlsCertificateInspected=true` observing `"YE2 (TLS 1.3)"`, `UntrustedSelfSignedTlsBlockedByDefault=true`, `RendererHttpToFileBlocked=true`, `ExplicitHostFileAllowed=true`, `SingleCookieDeleteVerified=true`, `OriginStorageClearVerified=true`, `PermissionDenyEnforcedAndRevoked=true`, `PrivateZeroPersistenceAndCrossSessionIsolated=true`), plus `--stage1-stability`, `--stage2-oauth-window`, and `--stage3-library-session` all exited `0` with zero regressions.

---

## 2026-12-29 — Stage 5: Password Manager & Credential Vault — Deferred

- **Status**: **Deferred** by user directive (neither failed nor implemented).
- **Preserved Design Artifact**: `docs/PASSWORD_SECURITY_DESIGN.md` remains preserved as a future security reference specification (DPAPI `CurrentUser` master key + AES-256-GCM credential cipher + exact-origin / top-frame-only bridge restrictions). No password vault, credential autofill, credential storage, or SQLite `v3` credential schema migration was implemented.

---

## 2026-12-29 — Stage 6 Completed (Daily-Driver UX Polish, Shortcuts, Multi-Window Sessions & Full Regression)

- **Chromium Daily-Driver Shortcuts & Navigation (`ShortcutRegistry`, `BrowserSettings`, `AddressInputParser`, `WebView2TabHost`, `MainWindowViewModel`, `MainWindow`)**: Added `F12` / `Ctrl+Shift+I` Developer Tools (`CoreWebView2.OpenDevToolsWindow()`), `Ctrl+U` View Page Source (`view-source:` tab opening with `_isCurrentViewSource` / `EffectiveSourceUrl` preserving the `view-source:` display/history URL when Chromium strips `CoreWebView2.Source`, plus safe `view-source:file://` filtering and skipping cosmetic CSS injection on source views), `Ctrl+Shift+W` Close Window, `Alt+Home` Go Home backed by persisted `HomepageUrl`, `ResetToDefaults()`, newline stripping in `AddressInputParser`, middle-click background opening on Bookmarks Bar & Quick Pins, and consistent `DefaultZoomFactor` initialization in `GetOrCreateTabHost` + post-load CSS zoom application.
- **Audio/Mute & Sidebar Performance (`BrowserTabModel`, `TabItemViewModel`, `VerticalSidebarView`, `SidebarViewModel`, `MainWindow`)**: Surfaced mute speaker glyph (`\uE74F` muted / `\uE767` active) and added O(1) `UpdateTabPropertiesInPlace(Guid)` updates for sidebar rows during navigation state ticks.
- **Multi-Window Session Persistence & Popup Chrome (`SessionPersistenceService`, `App`, `PopupBrowserWindow`, `SettingsDialog`)**: Attached `SessionPersistenceService` + `ClosedTabStore` across secondary non-private windows, added `CollectMultiWindowSessionSnapshot` and remaining-window persistence on close (`OnBrowserWindowClosed`) so closing Window 1 first preserves Window 2 tabs and closed-tab history, added `InputNonClientPointerSource` caption button passthrough + zoom/`F12` shortcuts to `PopupBrowserWindow`, and wired Default Zoom (`80%`–`150%`), Homepage URL, Windows Default Apps shortcut (`ms-settings:defaultapps`), Reset Defaults, and dynamic `AppUpdateChecker.CurrentAppVersion` into `SettingsDialog`.
- **Verification (Run After Final Code Edit)**:
  - **Build (`Release | x64`)**: `Browser.sln` succeeded with `0 Warning(s), 0 Error(s)`.
  - **Unit Tests (`Browser.Tests`)**: **60/60 passed** (`0` failed, `0` skipped, `773 ms`).
  - **Live `--stage6-polish` (`STAGE6_EXIT=0`)**: **7/7** checks passed (`DefaultZoomAppliedAndRendered`, `ViewSourceOpenedNewTab`, `DevToolsInvokedWithoutError`, `GoHomeNavigatedToConfiguredHome`, `MuteSyncedToModelAndSidebar`, `EscStoppedActiveLoad`, `MultiWindowCloseOneThenTwoRestoredWindowTwoAndClosedTab`). Aggregate memory across 4 tabs (3 live WebViews + DevTools): Host `110,186,496 B` private (`105.08 MiB`), WebView2 `333,582,336 B` private (`318.13 MiB`), Aggregate `443,768,832 B` private (`423.21 MiB`) / `870,547,456 B` working set.
  - **Live `--ux-audit` (`UX_EXIT=0`)**: `StartupToActivationMs = 1138 ms`, `IdleCpuPercent = 0.05%`, `SidebarToggleAvgMs = 10.62 ms`, `TabSwitchAvgMs = 10.24 ms`, `CommandPaletteOpenAvgMs = 13.39 ms`, `MenuOpenAvgMs = 51.27 ms`, `WindowResizeAvgMs = 27.52 ms`; all UX checks passed; 4 live active real-web tabs (Microsoft Learn, MDN, GitHub, Wikipedia) measured `627,404,800 B` aggregate private (`598.34 MiB`).
  - **Regression Suites**: `--stage1-stability` (`STAGE1_EXIT=0`), `--stage2-oauth-window` (`STAGE2_EXIT=0`, 14/14 checks true), `--stage3-library-session` (`STAGE3_EXIT=0`, Schema `v2`, 12/12 checks true), and `--stage4-security-privacy` (`STAGE4_EXIT=0`, `"YE2 (TLS 1.3)"`, 8/8 checks true) all passed cleanly.

---

## 2026-12-29 — v1.4.0 Public Browser Productization (Milestones M1–M7 Completed)

- **M1 (Security, Privacy & Stability Hardening)**: Broadcast saved settings across all open `MainWindow` / `PopupBrowserWindow` instances and live WebView2 hosts (`WindowCoordinationCallbacks.BroadcastSettingsChanged`, `ApplyExternalSettingsUpdate`); added `LogSanitizer` across `RingFileLogger`, `crash.log`, `WebView2TabHost`, `DownloadManagerService`, `TabLifecycleCoordinator`, `WebView2EnvironmentService`, and `MainWindow` so queries, tokens, private targets, download filenames, and user paths are redacted; isolated Private-window site permissions (`PrivacyService._privateSessionPermissions` + `Popups` isolation) and cleared per-window state on close; locked `AreHostObjectsAllowed = false`, restricted WebMessage script to same-origin top frames, and validated `args.Source` in `IsAllowedTopLevelWebMessage`; added `StartupRecoveryPolicy` consecutive-crash recovery prompt (`Safe Mode`, `Reset Session Tabs` with WAL backup, or `Restore Session`).
- **M2 (Platform Alignment & Public Project Infrastructure)**: Aligned `TargetPlatformMinVersion` (`10.0.19041.0`) across all projects and `app.manifest` (`1.4.0.0`); published `LICENSE`, `PRIVACY.md`, `SECURITY.md`, `THIRD_PARTY_NOTICES.md`, `CONTRIBUTING.md`, `docs/SECURITY_THREAT_MODEL.md`, `docs/USER_GUIDE.md`, `docs/TROUBLESHOOTING.md`, `.github/ISSUE_TEMPLATE/*`, and `.github/dependabot.yml`.
- **M3 & M6 (GitHub Release Pipeline, Provenance & Signing Readiness)**: Added `.github/workflows/ci.yml` (`Release x64` build, `Browser.Tests`, NuGet CVE scan); upgraded `.github/workflows/release.yml` to support stable vs prerelease (`v*-*`) channels, `SHA256SUMS.txt`, `update-manifest.json`, `sbom-dotnet.json`, `actions/attest-build-provenance@v2`, and optional secret-gated Authenticode signing (`docs/RELEASE_AND_SIGNING.md`).
- **M4 (Secure In-App Updater)**: Implemented `UpdateManifestParser`, `AuthenticodeVerifier` (`wintrust.dll` `WinVerifyTrust`), resumable HTTPS asset download with SHA-256 checksum verification + signature checks + fail-closed tamper rejection + pre-update SQLite backup (`BackupDatabaseBeforeUpdate`) + inline consent UI inside `SettingsDialog`.
- **M5 (Everyday Completeness & Installer Ergonomics)**: Added SQLite `v3` `site_zoom` migration + `SiteZoomStore` per-origin zoom memory; added non-destructive `ChromiumProfileImporter` (Microsoft Edge / Google Chrome bookmarks JSON + locked-safe History SQLite copy) wired in `LibraryDialog`; added `MainWindow` file/link drag-and-drop; added interactive uninstaller keep-profile choice in `MewBrowser.iss` and `MewBrowser-Standalone.iss`.
- **M7 (`v1.4.0` Verification & Packaging)**:
  - **Build (`Release | x64`)**: `0 Warning(s), 0 Error(s)`.
  - **Unit Tests (`Browser.Tests`)**: **68/68 passed** (`0` failed, `0` skipped, `845 ms`).
  - **Dependencies**: `0` vulnerable NuGet packages (`dotnet list package --vulnerable --include-transitive`).
  - **Live Harnesses (All Exited `0`)**: `--m1-security` (`8/8` true), `--stage1-stability`, `--stage2-oauth-window` (`14/14` true), `--stage3-library-session` (Schema `v3`, `12/12` true), `--stage4-security-privacy` (`8/8` true), `--stage6-polish` (`7/7` true), `--ux-audit` (`StartupToActivationMs = 1223 ms`, `IdleCpuPercent = 0.14%`).
  - **Packaged `v1.4.0` Artifacts**: `MewBrowserSetup-Standalone-win-x64.exe` (`44.66 MB`), `MewBrowserSetup-win-x64.exe` (`8.65 MB`), `MewBrowser-win-x64.msix` (`11.36 MB`), plus `SHA256SUMS.txt`, `update-manifest.json`, and `sbom-dotnet.json`.
  - **QA Boundaries**: Remaining manual, physical-hardware (`125%–200%` DPI, multi-monitor, ARM64), external-cert signing, and signed-in account checks are documented explicitly in [QA_MATRIX.md](QA_MATRIX.md).






