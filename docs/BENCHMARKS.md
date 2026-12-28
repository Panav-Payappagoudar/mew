# Mew Browser — Performance Benchmark Report

All measurements for `v1.1.0` were captured directly on the target Windows machine (`Windows 10.0.26300.0`, x64, `96 DPI`, WebView2 Runtime `159.0.4402.78`, `.NET 10.0.16`) against the published Release binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`).

Memory values distinguish between the WinUI 3 host process (`MewBrowser.exe`) and the WebView2 child processes owned specifically by Mew's `CoreWebView2Environment` (`GetProcessExtendedInfosAsync()` / `GetProcessInfos()`), queried via Win32 `GetProcessMemoryInfo` (`PrivateUsage` commit and `WorkingSetSize`).

## Startup & Packaging Summary (`v1.1.0`)

| Metric | Measured Result | Notes |
|---|---|---|
| **Lightweight Installer (`MewBrowserSetup-win-x64.exe`)** | **8.55 MB** (`8,965,862` bytes) | Inno Setup 6 LZMA2/Ultra64, framework-dependent, excludes WebView2 Runtime |
| **Standalone Installer (`MewBrowserSetup-Standalone-win-x64.exe`)** | **44.55 MB** (`46,716,339` bytes) | Bundles self-contained .NET 10 + Windows App Runtime (`SatelliteResourceLanguages=en-US;en`); excludes WebView2 Runtime |
| **MSIX Package Size (`MewBrowser-win-x64.msix`)** | **11.21 MB** (`11,750,518` bytes) | `makeappx.exe` Deflate package (excludes PDBs) |
| **Cold Window Activation Time** | **1,739 ms** | Cold boot after fresh profile/SQLite schema creation to `MainWindow.Activate()` |

*Packaging trade-off note*: Global `PublishReadyToRun=true` was intentionally omitted from `Browser.csproj` because ReadyToRun native image precompilation expands the lightweight package above the 10 MB engineering target without improving steady-state memory consumption; `SatelliteResourceLanguages=en-US;en` is enabled to strip unused satellite resource assemblies.

## Memory Consumption Across Browser States (`v1.1.0`)

| Scenario | Live WebViews | WebView2 Procs (Renderers) | Host App Private | Host App WS | WebView2 Private Total | Aggregate Private | Aggregate Working Set |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Idle (Start Page, 0 WebView2)** | 0 | 0 (0) | **92.5 MB** | **184.6 MB** | **0.0 MB** | **92.5 MB** | **184.6 MB** |
| **1 Loaded Tab (`Wikipedia`)** | 1 | 5 (1) | **98.0 MB** | **200.9 MB** | **161.6 MB** | **259.6 MB** | **549.9 MB** |
| **7 Live Tabs (All 7 Test Sites)** | 7 | 13 (7) | **114.2 MB** | **219.9 MB** | **1,135.3 MB** | **1,249.5 MB** | **1,917.4 MB** |
| **After `TrySuspendAsync()` + EcoQoS** | 7 (6 susp) | 12 (7) | **118.3 MB** | **224.0 MB** | **924.0 MB** | **1,042.4 MB** | **1,210.3 MB** |
| **After `DiscardAndRelease` on Background Tabs** | 1 (6 disc) | 7 (1) | **110.9 MB** | **35.0 MB** | **530.4 MB** | **641.3 MB** | **769.3 MB** |
| **After 8-Tab Open/Close Churn Cycle** | 2 | 8 (3) | **134.2 MB** | **26.0 MB** | **581.0 MB** | **715.2 MB** | **876.6 MB** |

### Single-Tab Role Breakdown (`Wikipedia`)
- Browser Host Process: `98.0 MB` Private (`200.9 MB` Working Set)
- WebView2 Browser Process: `34.0 MB` (`35,622,912` bytes)
- WebView2 GPU Process: `61.4 MB` (`64,430,080` bytes)
- WebView2 Renderer Process (`Wikipedia`): `46.0 MB` (`48,259,072` bytes)
- WebView2 Utility Processes (Network / Storage / Audio): `20.2 MB` (`21,131,264` bytes)

### Per-Tab Renderer Attribution Sample (`7 Live Tabs`)
Captured directly via `CoreWebView2Environment.GetProcessExtendedInfosAsync()`:
- `YouTube` (`PID 7680`): `276.5 MB` Private
- `Google Search` (`PID 13788`): `153.7 MB` Private
- `GitHub` (`PID 7376`): `95.7 MB` Private
- `Google Docs` / Google Accounts (`PID 16712`): `77.4 MB` Private
- `Gmail` (`PID 8496`): `49.8 MB` Private
- `Wikipedia` (`PID 17076`): `48.2 MB` Private
- `Reddit` (`PID 16388`): `39.6 MB` Private

## Key Engineering Findings

1. **Lazy New Tab & Session Restore Eliminates Idle Engine Overhead**:
   Displaying native WinUI XAML (including Quick Pins) for blank tabs and keeping restored background tabs `Unloaded` keeps WebView2 process count at **0** until navigation occurs (`92.5 MB` Host Private / `184.6 MB` WS).
2. **Suspension + EcoQoS vs `DiscardAndRelease`**:
   - Calling `TrySuspendAsync()` on background tabs plus applying Windows EcoQoS (`SetProcessInformation` / `ProcessPowerThrottling`) to non-shared suspended renderers dropped **Aggregate Working Set by 707.1 MB (-36.9%)** and **Aggregate Private Commit by 207.1 MB (-16.6%)**, while halting JavaScript timers and throttling background CPU scheduling.
   - Releasing background `WebView2` controls (`DiscardAndRelease`) dropped **Aggregate Working Set by 1,148.1 MB (-59.9%)** and **Aggregate Private Commit by 608.2 MB (-48.7%)**, reducing WebView2 processes from 13 (7 renderers) to 7 (1 renderer).
3. **Host Retention Discipline**:
   Detaching `WebResourceRequested` and `PreviewKeyDown` handlers on tab disposal plus triggering working-set trim on deep reclamation held Host App Working Set at **26.0 MB** (`134.2 MB` Private) after an 8-tab open/navigate/close churn cycle.
