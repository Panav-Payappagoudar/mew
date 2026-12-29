# Mew Browser — Historical Performance Benchmark Report (`v1.2.0` Baseline)

> **Historical Baseline Notice**: This document captures the `v1.2.0` benchmark comparison against Microsoft Edge. For current `v1.4.x` post-remediation verification and QA status, see [QA_MATRIX.md](QA_MATRIX.md).

All measurements for `v1.2.0` were captured directly on the target Windows machine (`Windows 10.0.26300.0`, `x64`, `96 DPI`, Intel Core Ultra 7 155H, `15.4 GB` RAM, WebView2 Runtime `159.0.4402.78`, `.NET 10.0.16`) after the final code edit using isolated temporary profiles (`%TEMP%\MewBrowserVerify_<pid>`).

Clean Microsoft Edge baseline measurements were captured on the same machine using `C:\Program Files (x86)\Microsoft\EdgeCore\159.0.4402.78\msedge.exe` (identical Chromium `159.0.4402.78` engine) launched with `--no-first-run --remote-debugging-port=9233`.

*(All MB values are binary MiB `bytes / 1,048,576`. For UX/shortcut/window audit details, see [UX Overhaul Report (v1.2.0)](UX_OVERHAUL_REPORT.md).)*

## Startup, Responsiveness & Packaging Summary (`v1.2.0`)

| Metric | Mew Browser (`v1.2.0`) | Clean Microsoft Edge (`159.0.4402.78`) | Notes |
|---|---:|---:|---|
| **Lightweight Installer (`MewBrowserSetup-win-x64.exe`)** | **8.59 MB** (`9,003,312` bytes) | — | Inno Setup 6 LZMA2/Ultra64, framework-dependent |
| **Standalone Installer (`MewBrowserSetup-Standalone-win-x64.exe`)** | **44.57 MB** (`46,737,554` bytes) | — | **Recommended** — bundles `.NET 10` + `Windows App Runtime 2.7.2` |
| **MSIX Package (`MewBrowser-win-x64.msix`)** | **11.25 MB** (`11,797,183` bytes) | — | `makeappx.exe` Deflate package (excludes PDBs) |
| **Cold Startup** | **1,034 ms** (`--ux-audit`) / **1,142 ms** (`--audit-suite`) | **717 ms** (DevTools ready) | Shell activation & initial init |
| **Idle CPU Usage** | **0.14%** (`1` active tab) / **3.60%** (`10` tabs, `8` susp) | **6.06%** *(10 idle tabs)* | Measured on WebView2 process tree |
| **Tab-Switching Latency** | **6.10 ms avg / 24.93 ms max** *(audit)* · **41.58 ms avg** *(4-tab UX reveal)* | N/A | Includes visibility/focus swap |
| **Sidebar Expand/Collapse Latency** | **32.39 ms avg / 64.44 ms max** | — | In-place diffing, zero `.Clear()` rebuilds |
| **Command Palette Open Latency** | **24.43 ms avg / 101.67 ms max** | — | Smooth reduced-motion `MotionSystem` fade+slide |
| **Browser Menu Flyout Latency** | **51.20 ms avg / 75.72 ms max** | — | Native `MenuFlyout` across 10 open/close cycles |
| **Window Resize Latency** | **241.16 ms avg** (`1,945.53 ms` max) | — | `1536x960`, `1280x800`, `960x600`, `640x480`, `1340x860` |

## Mew Browser (`v1.2.0`) Process-Tree Memory Breakdown

| Scenario | Live WebViews | WebView2 Procs | Host App Private | Host App WS | WebView2 Private Total | Aggregate Private | Aggregate Working Set |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Idle Shell (`0` WebView2)** | 0 | 0 | **92.5 MB** | **182.6 MB** | **0.0 MB** | **92.5 MB** | **182.6 MB** |
| **1 Blank Tab (`about:blank`)** | 0 | 0 | **93.4 MB** | **183.9 MB** | **0.0 MB** | **93.4 MB** | **183.9 MB** |
| **5 Active Real Sites** | 5 | 11 | **110.2 MB** | **215.6 MB** | **1,018.3 MB** | **1,128.5 MB** | **1,722.2 MB** |
| **10 Active Real Sites** | 10 | 16 | **114.1 MB** | **219.6 MB** | **1,423.5 MB** | **1,537.6 MB** | **2,380.5 MB** |
| **10 Tabs (`8` Suspended + EcoQoS)** | 10 (8 susp) | 16 | **117.8 MB** | **224.2 MB** | **1,635.2 MB** | **1,752.9 MB** | **1,542.6 MB** |
| **After Closing 9 Tabs (`1` left)** | 1 | 7 | **134.3 MB** | **76.4 MB** | **585.2 MB** | **719.5 MB** | **909.2 MB** |
| **Post 30-Tab Churn Recovery (`--ux-audit`)** | 1 | 5 | **128.6 MB** | **78.5 MB** | **390.4 MB** | **519.0 MB** | **687.3 MB** |

## Aggregate Memory Comparison: Mew (`v1.2.0`) vs Clean Microsoft Edge (`159.0.4402.78`)

| Scenario | Mew (`v1.2.0`) | Microsoft Edge (`159.0.4402.78`) | Mew Delta vs Edge |
|---|---:|---:|---:|
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.4 MB Priv / 183.9 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.3% Priv (-285.0 MB) / -76.3% WS (-590.8 MB)** |
| **5 Active Real Sites** | `12` procs · **1,128.5 MB Priv / 1,722.2 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | **+2.4% Priv / +6.9% WS** |
| **10 Active Real Sites** | `17` procs · **1,537.6 MB Priv / 2,380.5 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-10.7% Priv (-185.0 MB) / -11.2% WS (-299.3 MB)** |
| **After Closing 9 Tabs (`1` tab left)** | `8` procs · **719.5 MB Priv / 909.2 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-36.6% Priv (-415.2 MB) / -47.2% WS (-813.0 MB)** |
