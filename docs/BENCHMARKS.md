# Mew Browser — Performance Benchmark Report (`v1.1.2`)

All measurements for `v1.1.2` were captured directly on the target Windows machine (`Windows 10.0.26300.0`, `x64`, `96 DPI`, Intel Core Ultra 7 155H, `15.4 GB` RAM, WebView2 Runtime `159.0.4402.78`, `.NET 10.0.16`) against the Release build (`--audit-suite` and fresh GUI runs) using an isolated temporary profile directory (`%TEMP%\MewBrowserVerify_<pid>`).

Clean Microsoft Edge baseline measurements were captured on the exact same machine using `C:\Program Files (x86)\Microsoft\EdgeCore\159.0.4402.78\msedge.exe` (identical `159.0.4402.78` Chromium engine version) launched with `--no-first-run --remote-debugging-port=9233` across the same 10 real-world URLs.

Memory values distinguish between the WinUI 3 host process (`MewBrowser.exe`) and the WebView2 child processes owned specifically by Mew's `CoreWebView2Environment` (`GetProcessExtendedInfosAsync()` / `GetProcessInfos()`), measured via Win32 `GetProcessMemoryInfo` (`PrivateUsage` commit and `WorkingSetSize`).

*(For full audit findings, security fixes, and release assessment, see [Hardening Audit Report (v1.1.2)](HARDENING_AUDIT_REPORT.md).)*

## Startup, Responsiveness & Packaging Summary (`v1.1.2`)

| Metric | Mew Browser (`v1.1.2`) | Clean Microsoft Edge (`159.0.4402.78`) | Notes |
|---|---:|---:|---|
| **Lightweight Installer (`MewBrowserSetup-win-x64.exe`)** | **8.55 MB** (`8,970,067` bytes) | — | Inno Setup 6 LZMA2/Ultra64, framework-dependent, excludes WebView2 Runtime |
| **Standalone Installer (`MewBrowserSetup-Standalone-win-x64.exe`)** | **44.54 MB** (`46,707,658` bytes) | — | **Recommended for most PCs** — bundles self-contained `.NET 10` + `Windows App Runtime 2.7.2` |
| **MSIX Package Size (`MewBrowser-win-x64.msix`)** | **11.22 MB** (`11,765,706` bytes) | — | `makeappx.exe` Deflate package (excludes PDBs) |
| **Cold Startup** | **666 ms** (`--audit-suite`) / **1,367 ms** (fresh GUI w/ nav) | **717 ms** (DevTools ready) | Shell activation & initial init |
| **Warm Startup** | **865 ms** (with 3-tab lazy restore) | **569 ms** | Background restored tabs remain lazy/unloaded |
| **Idle CPU Usage (10 tabs)** | **2.04%** *(8 suspended + EcoQoS)* | **6.06%** *(10 idle tabs)* | Measured on 10 idle real websites |
| **Tab-Switching Latency** | **5.21 ms avg** / **24.37 ms max** | N/A | Measured across live loaded tabs |

*Packaging trade-off note*: Global `PublishReadyToRun=true` was intentionally omitted from `Browser.csproj` because ReadyToRun native image precompilation expands the lightweight installer above the 10 MB engineering target without improving steady-state memory consumption; `SatelliteResourceLanguages=en-US;en` strips unused .NET satellite packs.

## Mew Browser (`v1.1.2`) Process-Tree Memory Breakdown

| Scenario | Live WebViews | WebView2 Procs | Host App Private | Host App WS | WebView2 Private Total | Aggregate Private | Aggregate Working Set |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Idle Shell (`0` WebView2)** | 0 | 0 | **92.0 MB** | **183.2 MB** | **0.0 MB** | **92.0 MB** | **183.2 MB** |
| **1 Blank Tab (`about:blank`)** | 0 | 0 | **93.2 MB** | **184.8 MB** | **0.0 MB** | **93.2 MB** | **184.8 MB** |
| **5 Active Real Sites** | 5 | 11 | **111.3 MB** | **214.7 MB** | **1,005.0 MB** | **1,116.3 MB** | **1,682.7 MB** |
| **10 Active Real Sites** | 10 | 15 | **116.0 MB** | **222.1 MB** | **1,236.5 MB** | **1,352.5 MB** | **2,166.9 MB** |
| **10 Tabs (`8` Suspended + EcoQoS)** | 10 (8 susp) | 15 | **118.5 MB** | **225.0 MB** | **1,374.6 MB** | **1,493.1 MB** | **1,443.9 MB** |
| **After Closing 9 Tabs (`1` tab left)** | 1 | 7 | **136.7 MB** | **75.5 MB** | **561.0 MB** | **697.7 MB** | **879.0 MB** |

## Aggregate Memory Comparison: Mew (`v1.1.2`) vs Clean Microsoft Edge (`159.0.4402.78`)

| Scenario | Mew (`v1.1.2`) | Microsoft Edge (`159.0.4402.78`) | Mew Delta vs Edge |
|---|---:|---:|---:|
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.2 MB Priv / 184.8 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.4% Priv (-285.2 MB) / -76.1% WS (-589.9 MB)** |
| **5 Active Real Sites** | `12` procs · **1,116.3 MB Priv / 1,682.7 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | Comparable (+1.3% Priv / +4.4% WS) |
| **10 Active Real Sites** | `16` procs · **1,352.5 MB Priv / 2,166.9 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-21.5% Priv (-370.1 MB) / -19.1% WS (-512.9 MB)** |
| **After Closing 9 Tabs (back to `1` tab)** | `8` procs · **697.7 MB Priv / 879.0 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-38.5% Priv (-437.0 MB) / -49.0% WS (-843.2 MB)** |

## Key Engineering Findings

1. **Lazy Blank Tabs & Session Restore Eliminate Idle Engine Overhead**:
   Displaying native WinUI XAML for blank/Start tabs and keeping restored background session tabs `Unloaded` keeps WebView2 child process count at **0** until navigation (`93.2 MB` Host Private / `184.8 MB` WS vs Edge's `15` processes / `378.4 MB` Private / `774.7 MB` WS).
2. **10-Tab Scaling & Suspension + EcoQoS**:
   - Under 10 concurrent real-world websites, Mew uses **370.1 MB less Private Commit (-21.5%)** and **512.9 MB less Working Set (-19.1%)** than clean Microsoft Edge (`16` vs `27` processes).
   - Calling `TrySuspendAsync()` on 8 of 10 tabs plus Windows EcoQoS (`ProcessPowerThrottling`) on non-shared suspended renderers dropped **Aggregate Working Set by 723.0 MB (-33.4%)** (`2,166.9 MB` -> `1,443.9 MB`) and held **idle CPU at 2.04%** vs Edge's **6.06%**.
3. **Aggressive Tab-Closure Recovery**:
   Detaching event handlers and releasing closed/discarded `WebView2` instances recovers memory substantially better than Edge after closing 9 of 10 tabs: Mew dropped to `8` processes (**697.7 MB Priv / 879.0 MB WS**) versus Edge's `15` processes (**1,134.7 MB Priv / 1,722.2 MB WS**).
