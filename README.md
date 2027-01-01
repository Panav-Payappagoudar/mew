<div align="center">

<br />

<img src="Browser/Assets/Mew.png" width="96" alt="Mew Browser" />

# Mew

### Quiet, native Windows browsing engineered for low memory and zero clutter.

No telemetry. No shopping overlays. No second Chromium bundled behind your back.<br />
Native **WinUI 3** + lazy **Microsoft Edge WebView2** — built for speed, calm focus, and real daily driving.

<br />

<a href="https://github.com/Panav-Payappagoudar/mew/releases/latest">
  <img src="https://img.shields.io/badge/Download_Mew_v1.4.9-Windows_10%2F11_x64-5B8AF0?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Mew v1.4.9 for Windows" />
</a>

<br /><br />

[![Latest Release](https://img.shields.io/github/v/release/Panav-Payappagoudar/mew?label=Release&color=2ea043&style=flat-square)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![Build Status](https://img.shields.io/github/actions/workflow/status/Panav-Payappagoudar/mew/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Panav-Payappagoudar/mew/actions/workflows/ci.yml)
[![Windows 10 / 11](https://img.shields.io/badge/Windows-10%20%26%2011%20(x64)-1f2328?style=flat-square)](#-install-on-windows)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)](#for-developers)
[![License: MIT](https://img.shields.io/badge/License-MIT-6e7681?style=flat-square)](LICENSE)

<br />

<a href="#-install-on-windows">Install</a> ·
<a href="#-what-makes-mew-different">Features</a> ·
<a href="#-measured-benchmarks">Benchmarks</a> ·
<a href="#-themes">Themes</a> ·
<a href="#-honest-scope">Scope</a> ·
<a href="#for-developers">Developers</a>

<br /><br />

<img src="docs/assets/mew-hero-preview.svg" width="880" alt="Mew Browser Animated Shell Preview — Hover-Overlay Vertical Sidebar, Split View & Command Palette" />

</div>

---

## 🎯 What Makes Mew Different

<table>
<tr>
<td width="50%" valign="top">

### 🪶 Lazy WebView2 + EcoQoS Lifecycle
Unloaded and blank tabs spin up **0 browser-engine processes**. Background tabs switch to `Low` memory mode immediately on tab change or window minimize, auto-suspend with **Windows EcoQoS** power throttling, and release memory cleanly when closed or discarded.

</td>
<td width="50%" valign="top">

### 🧭 Hover-Overlay Vertical Sidebar
Choose **Always Expanded**, **Always Collapsed**, or **Expand on Hover**. In hover mode, the sidebar glides smoothly over the viewport without reflowing or squishing open pages — and stays pinned while you use context menus or keyboard navigation.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🌓 Native Spaces & Split View (`Ctrl+\`)
Keep Work, Study, and Personal sessions separate in instant **Spaces** with persistent per-space active tabs and groups. Compare docs or debug side-by-side in horizontal or vertical **Split View** with independent navigation and focus.

</td>
<td width="50%" valign="top">

### ⌨️ Command Palette (`Ctrl+Shift+P`) & Focus Tools
Jump across tabs in any window, switch Spaces, toggle **Reader Mode** (`Ctrl+Alt+R` in a script-disabled view), or run custom keyboard shortcuts without touching the mouse — while keeping site shortcuts (`Ctrl+C/V/B`) untouched inside web editors.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🛡️ Built-In Isolation & Site Shield
Native EasyList-compatible tracker/ad blocking with per-site toggles, strict TLS error blocking, **per-window isolated Private browsing** (`Ctrl+Shift+N`) with session-scoped permissions, and sanitized local logs that never record private activity or tokens.

</td>
<td width="50%" valign="top">

### 💾 Zero-Bloat Start Page & Crash Safety
New tabs contain **only the Quick Pins you explicitly add** (with cached site favicons) — zero news feeds, ads, or unrequested history tiles. SQLite WAL storage + Safe-Mode startup recovery protect sessions and bookmarks across unclean exits.

</td>
</tr>
</table>

---

## 📊 Measured Benchmarks

All figures below were measured directly on `Windows 10/11 x64` using process-tree attribution (native WinUI 3 shell + all `msedgewebview2.exe` child processes), comparing Mew against a clean **Microsoft Edge** installation running the identical Chromium `159.0.4402.78` engine (`--no-first-run`).

<div align="center">

<img src="docs/assets/mew-benchmarks.svg" width="880" alt="Mew Browser Animated Memory & Performance Benchmarks vs Microsoft Edge" />

</div>

### Side-by-Side Comparison ([Full Benchmark Report](docs/BENCHMARKS.md))

| Scenario | Mew (`v1.2.0` Baseline) | Microsoft Edge (`159.0.4402.78`) | Difference |
|---|---:|---:|---:|
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.4 MB Priv / 183.9 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.3% Priv / -76.3% WS** |
| **After Closing 9 Tabs (`1` left)** | `8` procs · **719.5 MB Priv / 909.2 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-36.6% Priv / -47.2% WS** |
| **10 Active Real Sites** | `17` procs · **1,537.6 MB Priv / 2,380.5 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-10.7% Priv / -11.2% WS** |
| **5 Active Real Sites** | `12` procs · **1,128.5 MB Priv / 1,722.2 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | **+2.4% Priv / +6.9% WS** |

### Latest Build Responsiveness & Memory Trim (`--ux-audit`, 4 Heavy Live Tabs)

| Metric | Latest `main` Build |
|---|---|
| **4 Active Heavy Tabs** *(WinUI 3 Learn, MDN, GitHub, Wikipedia)* | **896.2 MB** Working Set *(down from 1,090.2 MB pre-trim — **-17.8%**)* |
| **Post-Churn Recovery** *(down to 1 tab)* | **653.5 MB** Working Set / **399.9 MB** WebView2 Private |
| **Tab Switch Latency** | **9.48 ms** avg (`18.95 ms` max) |
| **Sidebar Toggle Latency** | **10.67 ms** avg (`22.19 ms` max) |
| **Command Palette Open Latency** | **15.99 ms** avg (`59.13 ms` max) |
| **Idle Process-Tree CPU** | **0.47%** |

---

## 🎨 Themes

<div align="center">

<img src="docs/assets/mew-themes-strip.svg" width="880" alt="Mew Browser 9 Real-Time Native Themes" />

</div>

Switch themes instantly in **Settings (`Ctrl+,`) → Appearance** — every surface, sidebar, menu flyout, modal, and web `prefers-color-scheme` updates live without restarting.

---

## ⬇️ Install on Windows

> Requires **Windows 10 (Build 19041 / 2004+)** or **Windows 11 (`x64`)** with the system Microsoft Edge WebView2 Runtime.

### Recommended Download
👉 **[Download `MewBrowserSetup-Standalone-win-x64.exe` (`v1.4.9`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe)**  
Includes `.NET 10` and `Windows App Runtime 2.7.2` self-contained — ready to run out of the box.

| Package | Best For |
|---|---|
| [**Standalone Installer** (`MewBrowserSetup-Standalone-win-x64.exe`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe) | Clean Windows installs with zero prerequisite setup *(Recommended)* |
| [**Lightweight Installer** (`MewBrowserSetup-win-x64.exe`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-win-x64.exe) | Smaller download if `.NET 10 Desktop Runtime` & `Windows App Runtime 2.7.2` are already installed |
| [**MSIX Package** (`MewBrowser-win-x64.msix`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowser-win-x64.msix) | Testing MSIX app-package deployment (requires Developer Mode or trusted local cert until Authenticode-signed) |

> **Trust & Upgrades:** Until an Authenticode EV certificate is configured, Windows SmartScreen may show **More info → Run anyway** on first install. Releases ship with `SHA256SUMS.txt`, [CycloneDX SBOM](scripts/generate-cyclonedx-sbom.ps1), and [GitHub Artifact Attestations](https://github.com/Panav-Payappagoudar/mew/attestations). Upgrading or uninstalling preserves your user profile in `%LOCALAPPDATA%\MewBrowser`.

---

## 🔍 Honest Scope

- **Extensions:** Supports installing local unpacked extensions (`manifest.json`) via WebView2 with permission review and persistence across restarts. Direct Chrome Web Store (`.crx`) installs and browser-action toolbar popups are not exposed by Evergreen WebView2.
- **No Telemetry or Cloud Account:** Everything stays local on your machine. Custom password vault & cross-device sync are intentionally excluded (optional WebView2 platform autofill remains toggleable in Settings).

Found an issue? [**Open a bug report**](https://github.com/Panav-Payappagoudar/mew/issues).

---

<a id="for-developers"></a>
<details>
<summary><b>🛠️ For Developers: Build from Source, Verify & Documentation</b></summary>

### Architecture
- **UI & Shell:** C#, WinUI 3 (`Windows App SDK 2.7.2`), MVVM (`CommunityToolkit.Mvvm`)
- **Runtime:** `.NET 10` (`win-x64`)
- **Engine:** Microsoft Edge WebView2 (Evergreen Runtime)
- **Persistence:** SQLite (`Microsoft.Data.Sqlite` with WAL mode, integrity checks & backup-first migrations)

### Build & Run Tests

```powershell
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

### Verification Harnesses & Docs
- [Architecture](docs/ARCHITECTURE.md) · [Benchmarks](docs/BENCHMARKS.md) · [QA Matrix](docs/QA_MATRIX.md) · [Testing Report](docs/TESTING_REPORT.md)
- [User Guide](docs/USER_GUIDE.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md)
- [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [Threat Model](docs/SECURITY_THREAT_MODEL.md) · [MIT License](LICENSE)

</details>
