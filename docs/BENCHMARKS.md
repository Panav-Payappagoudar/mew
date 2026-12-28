# Mew Browser — Performance Benchmark Report

All measurements for `v1.1.1` were captured directly on the target Windows machine (`Windows 10.0.26300.0`, x64, `96 DPI`, WebView2 Runtime `159.0.4402.78`, `.NET 10.0.16`) against the published Release binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`) using an isolated temporary profile directory (`%TEMP%\MewBrowserVerify_<pid>`).

Memory values distinguish between the WinUI 3 host process (`MewBrowser.exe`) and the WebView2 child processes owned specifically by Mew's `CoreWebView2Environment` (`GetProcessExtendedInfosAsync()` / `GetProcessInfos()`), queried via Win32 `GetProcessMemoryInfo` (`PrivateUsage` commit and `WorkingSetSize`).

## Startup & Packaging Summary (`v1.1.1`)

| Metric | Measured Result | Notes |
|---|---|---|
| **Lightweight Installer (`MewBrowserSetup-win-x64.exe`)** | **8.54 MB** (`8,956,348` bytes) | Inno Setup 6 LZMA2/Ultra64, framework-dependent, excludes WebView2 Runtime |
| **Standalone Installer (`MewBrowserSetup-Standalone-win-x64.exe`)** | **44.54 MB** (`46,701,844` bytes) | **Recommended for most PCs** — bundles self-contained .NET 10 + Windows App Runtime (`SatelliteResourceLanguages=en-US;en`); excludes WebView2 Runtime |
| **MSIX Package Size (`MewBrowser-win-x64.msix`)** | **11.21 MB** (`11,754,497` bytes) | `makeappx.exe` Deflate package (excludes PDBs) |
| **Window Activation Time** | **784 ms** | From `App()` constructor to `MainWindow.Activate()` with isolated SQLite schema init |

*Packaging trade-off note*: Global `PublishReadyToRun=true` was intentionally omitted from `Browser.csproj` because ReadyToRun native image precompilation expands the lightweight package above the 10 MB engineering target without improving steady-state memory consumption; `SatelliteResourceLanguages=en-US;en` is enabled to strip unused .NET satellite assemblies.

## Memory Consumption Across Browser States (`v1.1.1`)

| Scenario | Live WebViews | WebView2 Procs | Host App Private | Host App WS | WebView2 Private Total | Aggregate Private | Aggregate Working Set |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Idle (Start Page, 0 WebView2)** | 0 | 0 | **94.9 MB** | **182.8 MB** | **0.0 MB** | **94.9 MB** | **182.8 MB** |
| **1 Loaded Tab (`Wikipedia`)** | 1 | 5 | **100.8 MB** | **200.0 MB** | **160.6 MB** | **261.4 MB** | **547.9 MB** |
| **7 Live Tabs (All 7 Test Sites)** | 7 | 13 | **115.9 MB** | **219.9 MB** | **1,117.1 MB** | **1,233.0 MB** | **1,890.2 MB** |
| **After `TrySuspendAsync()` + EcoQoS** | 7 (6 susp) | 12 | **122.3 MB** | **228.8 MB** | **1,162.2 MB** | **1,284.5 MB** | **1,143.7 MB** |
| **After `DiscardAndRelease` on Background Tabs** | 1 (6 disc) | 7 | **114.7 MB** | **54.3 MB** | **542.6 MB** | **657.3 MB** | **826.5 MB** |
| **After 8-Tab Open/Close Churn Cycle** | 2 | 8 | **137.8 MB** | **40.0 MB** | **612.4 MB** | **750.2 MB** | **922.7 MB** |

## Key Engineering Findings

1. **Lazy New Tab & Session Restore Eliminates Idle Engine Overhead**:
   Displaying native WinUI XAML (including Quick Pins) for blank tabs and keeping restored background tabs `Unloaded` keeps WebView2 process count at **0** until navigation occurs (`94.9 MB` Host Private / `182.8 MB` WS).
2. **Suspension + EcoQoS vs `DiscardAndRelease`**:
   - Calling `TrySuspendAsync()` on background tabs plus applying Windows EcoQoS (`SetProcessInformation` / `ProcessPowerThrottling`) to non-shared suspended renderers dropped **Aggregate Working Set by 746.5 MB (-39.5%)** (`1,890.2 MB` -> `1,143.7 MB`) while halting JavaScript timers and throttling background CPU scheduling; Chromium retains committed renderer pages in virtual memory until discarded.
   - Releasing background `WebView2` controls (`DiscardAndRelease`) dropped **Aggregate Working Set by 1,063.7 MB (-56.3%)** and **Aggregate Private Commit by 575.7 MB (-46.7%)**, reducing WebView2 child processes from 13 down to 7.
3. **Host Retention Discipline**:
   Detaching `WebResourceRequested` and `PreviewKeyDown` handlers on tab disposal plus triggering working-set trim on deep reclamation held Host App Working Set at **40.0 MB** (`137.8 MB` Private) after an 8-tab open/navigate/close churn cycle.
