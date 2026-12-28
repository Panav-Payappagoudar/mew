# Mew Browser — Architecture

## Overview

Mew separates pure domain logic, persistence, and filter matching (`Browser.Core`) from WinUI 3 presentation and WebView2 runtime hosting (`Browser`).

```
Browser.sln
├── Browser.Core/               # Platform-independent domain & SQLite engine (xUnit-testable)
│   ├── Core/                   # AppPaths (including Favicons/), BrowserSettings
│   ├── Navigation/             # AddressInputParser, SearchEngineRegistry, OmniboxSuggestionService
│   ├── Tabs/                   # BrowserTabModel, TabGroupModel (IsCollapsed), TabManager, SplitViewState
│   ├── Workspaces/             # SpaceModel, WorkspaceManager
│   ├── Storage/                # SqliteDatabase + 9 domain stores (WAL mode, parameterized SQL)
│   ├── AdBlocking/             # EasyListParser ($domain=, ##cosmetic), FilterEngine, DefaultTrackerRules, FilterListUpdater
│   ├── ReaderMode/             # ArticleExtractorScript, ReaderHtmlBuilder (HTML-encoded safe renderer)
│   ├── Performance/            # TabLifecycleEvaluator, MemoryMetricsSnapshot (+ per-tab attribution labels)
│   └── Utilities/              # LruCache, Debouncer, AppUpdateChecker
├── Browser/                    # WinUI 3 Desktop Shell (.NET 10, Windows App SDK 2.7.2)
│   ├── App/                    # App.xaml(.cs), DI container, crash-lock recovery, CLI URL/verify launcher
│   ├── BrowserEngine/          # WebView2EnvironmentService, WebView2TabHost (PreviewKeyDown guard, cosmetic CSS), ErrorPageInfo
│   ├── AdBlocking/             # WebResourceBlockerService (WebResourceRequested + cosmetic CSS builder)
│   ├── Privacy/                # PrivacyService (Tracking Prevention, Cookies, Permissions, InPrivate)
│   ├── Downloads/              # DownloadManagerService (CoreWebView2.DownloadStarting)
│   ├── Services/               # TabLifecycleCoordinator (+ EcoQoS), ProcessPowerHelper, ProcessMemoryProfiler,
│   │                           # SessionPersistenceService, FaviconCacheService (disk PNG cache),
│   │                           # WindowSessionContext, RingFileLogger, LiveVerificationRunner
│   ├── UI/                     # ThemeResources.xaml, Converters.cs, SidebarRowTemplateSelector
│   ├── ViewModels/             # MainWindowViewModel (+ QuickPins, CommandPalette, SiteShield),
│   │                           # SidebarViewModel (+ groups, downloads strip), SidebarGroupHeaderViewModel,
│   │                           # TabItemViewModel, SpaceItemViewModel
│   ├── Views/                  # MainWindow, VerticalSidebarView, PerformanceDialog, LibraryDialog,
│   │                           # PrivacyDialog, SettingsDialog
│   └── Assets/                 # Mew.ico (multi-size), Mew.png
├── Tests/Browser.Tests/        # xUnit automated test suite
├── installer/                  # MewBrowser.iss, MewBrowser-Standalone.iss, Package.appxmanifest, Build-Msix.ps1
└── docs/                       # Architecture, Benchmarks, Testing Report, Known Limitations, Dev Log
```

## Key Architectural Decisions

### 1. Single Shared `CoreWebView2Environment`
`WebView2EnvironmentService` initializes one shared `CoreWebView2Environment` in `%LOCALAPPDATA%\MewBrowser\WebView2`. Normal Spaces and Private Windows both use `CoreWebView2ControllerOptions` (`ProfileName`, `IsInPrivateModeEnabled`) on that single environment so Chromium's browser and GPU processes are never duplicated across tabs, spaces, or private windows.

### 2. Lazy WebView2 Instantiation, EcoQoS, & Disk Favicon Cache
Tabs transition through:
`Unloaded` (metadata only, zero WebView2) → `Active` (live `WebView2TabHost`) → `LowMemory` (`MemoryUsageTargetLevel.Low`) → `Suspended` (`TrySuspendAsync()` + Windows EcoQoS on non-shared renderer PIDs) → `Discarded` (scroll Y & URL saved, `WebView2.Close()` + handler detachment).

- Opening a New Tab displays native XAML (`StartPageOverlay` with bookmark/history **Quick Pins**) without creating a `WebView2`.
- Restoring a saved session restores all tabs as `Unloaded` while preloading PNG favicons asynchronously from `%LOCALAPPDATA%\MewBrowser\Favicons`.
- Form-dirty detection injects a passive listener (`mew:dirty:1`) so background tabs with unsaved input are never auto-suspended or discarded.
- `ProcessPowerHelper` uses Win32 `SetProcessInformation(ProcessPowerThrottling)` to apply EcoQoS (`PROCESS_POWER_THROTTLING_EXECUTION_SPEED`) only to renderer processes not shared by any active visible tab, restoring normal scheduling on tab reactivation.

### 3. Per-Tab Process Attribution & Split View
- `ProcessMemoryProfiler.CaptureSnapshotAsync()` uses `CoreWebView2Environment.GetProcessExtendedInfosAsync()` (`AssociatedFrameInfos`) to match WebView2 Renderer PIDs back to Mew's open tab titles without guessing.
- `WebViewContainer` uses a 3×3 `Grid` with top accent focus bars; entering or toggling Horizontal/Vertical Split View updates `Grid.Column` / `Grid.Row` on existing `WebView2` controls rather than recreating or reloading DOM state.

### 4. Keyboard Forwarding Inside WebView2
`WebView2TabHost` attaches a lightweight `PreviewKeyDown` guard (`ShellShortcutPressed`) forwarding browser shell shortcuts (`Ctrl+K`, `Ctrl+T`, `Ctrl+W`, `Ctrl+L`, `Ctrl+B`, `Ctrl+F`, `Ctrl+\`, `Alt+Left/Right`, `F11`, etc.) to `MainWindow.HandleShellShortcut(...)` even when page elements hold focus.

### 5. SQLite Schema & Storage Modules
`SqliteDatabase` initializes SQLite in WAL mode (`PRAGMA synchronous = NORMAL; busy_timeout = 5000;`) across 9 dedicated repositories: `SettingsStore`, `WorkspaceStore`, `SessionStore`, `BookmarkStore`, `HistoryStore`, `DownloadStore`, `ClosedTabStore`, `AdBlockStore`, and `SitePermissionStore`.

### 6. Modular Windows App SDK Packaging & Default Browser Registration
`Browser.csproj` references `Microsoft.WindowsAppSDK.WinUI` + `Microsoft.WindowsAppSDK.Runtime` (`2.7.2`) with `<SatelliteResourceLanguages>en-US;en</SatelliteResourceLanguages>`, enabling an **8.54 MB** lightweight Inno Setup installer, a **44.54 MB** self-contained standalone installer, and an **11.21 MB** MSIX package. Inno Setup scripts purge stale payload files prior to extraction and register `HKCU` `StartMenuInternet`, `RegisteredApplications`, `http`/`https`, and `.html`/`.htm` associations cleanly for per-user installs without UAC elevation.
