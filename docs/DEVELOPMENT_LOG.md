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

