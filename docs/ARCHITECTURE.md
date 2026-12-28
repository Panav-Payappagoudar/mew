# Mew Browser — Architecture

## Overview

Mew separates pure domain logic, persistence, and filter matching (`Browser.Core`) from WinUI 3 presentation and WebView2 runtime hosting (`Browser`).

```
Browser.sln
├── Browser.Core/               # Platform-independent domain & SQLite engine (xUnit-testable)
│   ├── Core/                   # AppPaths, BrowserSettings
│   ├── Navigation/             # AddressInputParser, SearchEngineRegistry, OmniboxSuggestionService
│   ├── Tabs/                   # BrowserTabModel, TabGroupModel, TabManager, SplitViewState
│   ├── Workspaces/             # SpaceModel, WorkspaceManager
│   ├── Storage/                # SqliteDatabase + 9 domain stores (WAL mode, parameterized SQL)
│   ├── AdBlocking/             # EasyListParser, FilterEngine, DefaultTrackerRules, FilterListUpdater
│   ├── ReaderMode/             # ArticleExtractorScript, ReaderHtmlBuilder (HTML-encoded safe renderer)
│   ├── Performance/            # TabLifecycleEvaluator, MemoryMetricsSnapshot
│   └── Utilities/              # LruCache, Debouncer
├── Browser/                    # WinUI 3 Desktop Shell (.NET 10, Windows App SDK 2.7.2)
│   ├── App/                    # App.xaml(.cs), DI container, crash-lock recovery, CLI verifier
│   ├── BrowserEngine/          # WebView2EnvironmentService, WebView2TabHost, ErrorPageInfo
│   ├── AdBlocking/             # WebResourceBlockerService (CoreWebView2.WebResourceRequested)
│   ├── Privacy/                # PrivacyService (Tracking Prevention, Cookies, Permissions, InPrivate)
│   ├── Downloads/              # DownloadManagerService (CoreWebView2.DownloadStarting)
│   ├── Services/               # TabLifecycleCoordinator, ProcessMemoryProfiler, SessionPersistenceService,
│   │                           # FaviconCacheService, WindowSessionContext, RingFileLogger, LiveVerificationRunner
│   ├── UI/                     # ThemeResources.xaml, Converters.cs
│   ├── ViewModels/             # MainWindowViewModel, SidebarViewModel, TabItemViewModel, SpaceItemViewModel
│   ├── Views/                  # MainWindow, VerticalSidebarView, PerformanceDialog, LibraryDialog,
│   │                           # PrivacyDialog, SettingsDialog
│   └── Assets/                 # Mew.ico (multi-size), Mew.png
├── Tests/Browser.Tests/        # xUnit automated test suite
├── installer/                  # MewBrowser.iss (Inno Setup), Package.appxmanifest, Build-Msix.ps1
└── docs/                       # Architecture, Benchmarks, Testing Report, Known Limitations, Dev Log
```

## Key Architectural Decisions

### 1. Single Shared `CoreWebView2Environment`
`WebView2EnvironmentService` initializes one shared `CoreWebView2Environment` in `%LOCALAPPDATA%\MewBrowser\WebView2`. Normal Spaces and Private Windows both use `CoreWebView2ControllerOptions` (`ProfileName`, `IsInPrivateModeEnabled`) on that single environment so Chromium's browser and GPU processes are never duplicated across tabs, spaces, or private windows.

### 2. Lazy WebView2 Instantiation & Lifecycle State Machine
Tabs transition through:
`Unloaded` (metadata only, zero WebView2) → `Active` (live `WebView2TabHost`) → `LowMemory` (`MemoryUsageTargetLevel.Low`) → `Suspended` (`TrySuspendAsync()`) → `Discarded` (scroll Y & URL saved, `WebView2.Close()` + event detachment).

- Opening a New Tab displays native XAML (`StartPageOverlay`) without creating a `WebView2`.
- Restoring a saved session restores all tabs as `Unloaded` and only instantiates the active visible tab.
- Form-dirty detection injects a passive listener via `AddScriptToExecuteOnDocumentCreatedAsync` (`mew:dirty:1`) so background tabs with unsaved form input are never auto-suspended or discarded.

### 3. Split View Without Visual-Tree Reloading
`WebViewContainer` uses a 3×3 `Grid`. Entering or toggling Horizontal/Vertical Split View updates `Grid.Column` / `Grid.Row` on the existing `WebView2` controls rather than removing/re-parenting them, preserving active DOM state without flicker or reloads.

### 4. SQLite Schema & Storage Modules
`SqliteDatabase` initializes SQLite in WAL mode (`PRAGMA synchronous = NORMAL; busy_timeout = 5000;`) with dedicated repositories:
- `SettingsStore` (`settings`)
- `WorkspaceStore` (`spaces`)
- `SessionStore` (`session_tabs`, `tab_groups`)
- `BookmarkStore` (`bookmarks`)
- `HistoryStore` (`history`)
- `DownloadStore` (`downloads`)
- `ClosedTabStore` (`closed_tabs`)
- `AdBlockStore` (`adblock_allowlist`, `adblock_filter_lists`)
- `SitePermissionStore` (`site_permissions`)

### 5. Modular Windows App SDK Packaging
`Browser.csproj` references `Microsoft.WindowsAppSDK.WinUI` + `Microsoft.WindowsAppSDK.Runtime` (`2.7.2`) instead of the full `Microsoft.WindowsAppSDK` metapackage, omitting unused AI/ML/Widgets components and enabling an **8.54 MB** LZMA2 Windows installer.
