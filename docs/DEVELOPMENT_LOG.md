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

