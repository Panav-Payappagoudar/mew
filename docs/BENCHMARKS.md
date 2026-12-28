# Mew Browser — Performance Benchmark Report

All measurements were captured directly on the target Windows machine (`Windows 10.0.26300.0`, x64, `96 DPI`, WebView2 Runtime `159.0.4402.78`, `.NET 10.0.16`) against the published Release binary (`artifacts\publish\win-x64\MewBrowser.exe --verify-suite`).

Memory values distinguish between the WinUI 3 host process (`MewBrowser.exe`) and the WebView2 child processes owned specifically by Mew's `CoreWebView2Environment` (`CoreWebView2Environment.GetProcessInfos()`), queried via Win32 `GetProcessMemoryInfo` (`PrivateUsage` commit and `WorkingSetSize`).

## Startup & Footprint Summary

| Metric | Measured Result | Notes |
|---|---|---|
| **Installer Size (`MewBrowserSetup-win-x64.exe`)** | **8.54 MB** (`8,952,105` bytes) | Inno Setup 6 LZMA2/Ultra64, framework-dependent, excludes WebView2 Runtime |
| **MSIX Package Size (`MewBrowser-win-x64.msix`)** | **11.18 MB** (`11,718,789` bytes) | `makeappx.exe` Deflate package (excludes PDBs) |
| **Cold Window Activation Time** | **846 ms** | From `App()` constructor to `MainWindow.Activate()` with SQLite restore |

## Memory Consumption Across Browser States

| Scenario | Live WebViews | WebView2 Procs (Renderers) | Host App Private | Host App WS | WebView2 Private Total | Aggregate Private | Aggregate Working Set |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Idle (Start Page, 0 WebView2)** | 0 | 0 (0) | **95.15 MB** | **182.34 MB** | **0.00 MB** | **95.15 MB** | **182.34 MB** |
| **1 Loaded Tab (`Wikipedia`)** | 1 | 5 (1) | **101.00 MB** | **197.71 MB** | **161.02 MB** | **262.02 MB** | **555.43 MB** |
| **7 Live Tabs (All 7 Test Sites)** | 7 | 13 (7) | **115.98 MB** | **217.68 MB** | **1,323.85 MB** | **1,439.83 MB** | **2,051.52 MB** |
| **After `TrySuspendAsync()` on 6 Tabs** | 7 (6 susp) | 12 (7) | **116.52 MB** | **218.32 MB** | **1,028.72 MB** | **1,145.25 MB** | **1,167.02 MB** |
| **After `DiscardAndRelease` on 6 Tabs** | 1 (6 disc) | 7 (2) | **108.68 MB** | **32.56 MB** | **674.99 MB** | **783.66 MB** | **763.32 MB** |
| **After 8-Tab Open/Close Churn Cycle** | 1 | 7 (2) | **115.38 MB** | **21.02 MB** | **587.31 MB** | **702.69 MB** | **704.91 MB** |

*(Note: Individual role breakdown on 1 loaded tab: Browser Process `33.99 MB`, Renderer `45.94 MB`, GPU Process `60.92 MB`, Utility Processes `20.17 MB` private bytes.)*

## Key Engineering Findings

1. **Lazy New Tab & Session Restore Eliminates Idle Engine Overhead**:
   Displaying native WinUI XAML for blank tabs and keeping restored background tabs `Unloaded` keeps WebView2 process count at **0** until navigation occurs.
2. **Real Behavior of `TrySuspendAsync()` vs `DiscardAndRelease`**:
   - Calling `TrySuspendAsync()` on 6 background tabs immediately reduced **Aggregate Working Set by 884.5 MB (-43.1%)** and stopped background scripts/timers, while Private Commit dropped by **294.6 MB (-20.5%)** because Chromium retains committed renderer pages for instant resume.
   - Releasing background `WebView2` controls (`DiscardAndRelease`) dropped **Aggregate Working Set by 1,288.2 MB (-62.8%)** and **Aggregate Private Commit by 656.2 MB (-45.6%)**, collapsing active renderers from 7 down to 2.
3. **Detaching `WebResourceRequested` + RCW Finalization Prevents Host Retention**:
   Unsubscribing `CoreWebView2.WebResourceRequested` on tab disposal and calling `GC.WaitForPendingFinalizers()` during active reclamation kept Host Private Memory steady at **115.38 MB** after an 8-tab open/navigate/close churn cycle.
4. **Why 2 Renderers Remained After Discarding to 1 Active Tab**:
   The remaining active tab (`docs.google.com` redirecting to `accounts.google.com`) spans cross-site frames under Chromium's site-isolation architecture, keeping an auxiliary renderer alive alongside the main active renderer.
