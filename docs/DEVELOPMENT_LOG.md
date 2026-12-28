# Mew Browser — Development Log

## 2026-12-28 — Phases 1 through 6 Completed & Renamed to Mew

### Environment Audit & Tooling
- **OS**: Windows (`10.0.26300.0`, x64, `96 DPI`)
- **WebView2 Runtime**: `159.0.4402.78`
- **Windows App Runtime**: `2.7.2.0`
- **.NET SDK**: Installed `.NET 10.0.405` SDK (`%LOCALAPPDATA%\Microsoft\dotnet`)
- **Packaging Tools**: Inno Setup `6.7.3` (`ISCC.exe`) and Windows SDK `10.0.19041.0` (`makeappx.exe`)

### Phase Progress & Completed Features
- **Phase 1 — Browser Foundation**: Native WinUI 3 window, custom borderless title bar with `InputNonClientPointerSource` passthrough regions, single shared `CoreWebView2Environment`, `AddressInputParser` (auto-HTTPS + search fallback), navigation controls, native Start Page, and inline error overlay.
- **Phase 2 — Vertical Tab Shell**: Collapsible vertical sidebar (`54px` compact / `238px` expanded), pinned tabs, drag-and-drop reordering, tab duplication, tab groups, `FaviconCacheService` (`GetFaviconAsync` + LRU cache), audio/mute controls, closed-tab history stack (`Ctrl+Shift+T`), context menus, and global shortcuts.
- **Phase 3 — Performance Engineering**: `TabLifecycleEvaluator` + `TabLifecycleCoordinator`, passive form-dirty detection via `WebMessageReceived`, `TrySuspendAsync` + `MemoryUsageTargetLevel.Low`, LRU `DiscardAndRelease` with scroll-Y preservation, `ProcessMemoryProfiler` (Host App + WebView2 Browser/Renderer/GPU/Utility breakdown), and `PerformanceDialog`.
- **Phase 4 — Productivity Features**: SQLite WAL persistence across 9 domain stores (`Settings`, `Bookmarks`, `History`, `Downloads`, `Workspaces`, `Session`, `ClosedTabs`, `AdBlock`, `SitePermissions`), Spaces switcher, 3×3 Grid Split View (horizontal/vertical + draggable divider), sanitized JSON-based Reader Mode, `OmniboxSuggestionService`, `CoreWebView2.Find`, `DownloadManagerService`, external protocol prompt, and `LibraryDialog`.
- **Phase 5 — Privacy & Blocking**: `EasyListParser` + `FilterEngine` + `DefaultTrackerRules` + `FilterListUpdater`, targeted `WebResourceRequested` blocking with zero-allocation null streams, per-site allowlist, `PrivacyService` (`PreferredTrackingPreventionLevel`, `CookieManager`, `PermissionRequested`, `ClearBrowsingDataAsync`, autofill/password-autosave integration), isolated Private Windows (`Ctrl+Shift+N`), and `PrivacyDialog`.
- **Phase 6 — Final Polish, Branding & Packaging**: Custom multi-size `Mew.ico`/`Mew.png` icon, Light/Dark/System themes, `SettingsDialog` (`Ctrl+,`), crash-lock recovery banner, restrained list transitions, live WebView2 verification/benchmark run, comprehensive documentation, **8.54 MB** Inno Setup installer (`MewBrowserSetup-win-x64.exe`), and **11.18 MB** MSIX package (`MewBrowser-win-x64.msix`).

### Outstanding / Future Enhancements
- Code-signing certificate provisioning for direct MSIX sideloading without Developer Mode / local cert trust.
- Multi-DPI (`125%`, `150%`, `200%`) physical validation across external high-DPI monitors.
- Optional bookmark folder tree & HTML bookmark import/export.
