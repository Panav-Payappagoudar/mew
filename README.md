<div align="center">

<br />

<img src="Browser/Assets/Mew.png" width="96" alt="Mew Browser Logo" />

<br /><br />

<img src="docs/assets/mew-header-banner.svg" width="900" alt="Mew Browser — Every tab shouldn't cost 300 MB. Native WinUI 3 browsing built to sip RAM." />

<br /><br />

<a href="https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe">
  <img src="https://img.shields.io/badge/Download_Mew_for_Windows-Standalone_x64-5B8AF0?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Mew Browser Standalone Installer" />
</a>
&nbsp;
<a href="#-measured-benchmarks">
  <img src="https://img.shields.io/badge/See_RAM_Benchmarks-5EC29A?style=for-the-badge" alt="See RAM Benchmarks" />
</a>

<br /><br />

[![Latest Release](https://img.shields.io/github/v/release/Panav-Payappagoudar/mew?label=Release&color=2ea043&style=flat-square)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/Panav-Payappagoudar/mew/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Panav-Payappagoudar/mew/actions/workflows/ci.yml)
[![Windows 10 / 11](https://img.shields.io/badge/Windows-10%20%26%2011%20(x64)-181B22?style=flat-square)](#-download)
[![Idle CPU](https://img.shields.io/badge/Idle_CPU-0.47%25-E5A96D?style=flat-square)](#-measured-benchmarks)
[![License: MIT](https://img.shields.io/badge/License-MIT-6e7681?style=flat-square)](LICENSE)

<br />

<img src="docs/assets/mew-hero-preview.svg" width="900" alt="Mew Browser Animated Shell — Hover-Overlay Vertical Sidebar, Split View, Command Palette & Live Low-RAM Lifecycle" />

</div>

<div align="center">
<br />
<img src="docs/assets/mew-divider.svg" width="900" alt="" />
</div>

## ⚡ Why Mew Sips RAM Instead of Devouring It

Every other "minimal" browser wraps Electron or ships a second 300 MB Chromium binary, wakes up every restored tab at launch, and leaves background updaters running.

**Mew is native C# + WinUI 3** powered by lazy **Microsoft Edge WebView2** — full modern web compatibility with none of the redundant runtime overhead.

<div align="center">

<img src="docs/assets/mew-ram-architecture.svg" width="900" alt="Animated Comparison: Why Other Browsers Burn RAM vs Mew's Native WinUI 3 + Lazy WebView2 Architecture" />

</div>

<br />

| What Happens | Other Chromium Browsers | Mew Browser |
|---|---|---|
| **Blank / Restored Tabs** | Spawns renderers up front | **`0 MB` / `0` engine processes** until you open the tab |
| **Switching Away / Minimizing** | Keeps background tabs hot | Immediately drops to `Low` memory mode *(sparing audio & active downloads)* |
| **Idle Background Tabs** | Competes for CPU & RAM | Auto-suspends with **Windows EcoQoS** + reclaims excess live views |
| **Closing Heavy Tabs / Windows** | Holds memory across processes | Disposes WebView hosts + releases COM wrappers + gentle host trim |
| **New Tab / Chrome Bloat** | News feeds, telemetry, shopping | **Zero telemetry**, zero feeds — only Quick Pins you add |

<div align="center">
<br />
<img src="docs/assets/mew-divider.svg" width="900" alt="" />
</div>

## 📊 Measured Benchmarks

Real process-tree measurements (native WinUI 3 shell + all `msedgewebview2.exe` child processes) on **Windows x64**, benchmarked against a clean **Microsoft Edge** install running the exact same Chromium `159.0.4402.78` engine (`--no-first-run`).

<div align="center">

<img src="docs/assets/mew-benchmarks.svg" width="900" alt="Mew Browser Animated Memory & Performance Benchmarks vs Microsoft Edge" />

</div>

| Scenario | Mew | Clean Microsoft Edge | Delta |
|---|---:|---:|---:|
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.4 MB Priv / 183.9 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.3% Priv / -76.3% WS** |
| **After Closing 9 Tabs (`1` left)** | `8` procs · **719.5 MB Priv / 909.2 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-36.6% Priv / -47.2% WS** |
| **10 Active Real Sites** | `17` procs · **1,537.6 MB Priv / 2,380.5 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-10.7% Priv / -11.2% WS** |
| **5 Active Real Sites** | `12` procs · **1,128.5 MB Priv / 1,722.2 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | **+2.4% Priv / +6.9% WS** |

<div align="center">

| Latest `main` Build (`--ux-audit`) | Observed Result |
|---|---|
| **4 Heavy Live Sites** *(WinUI 3 Learn, MDN, GitHub, Wikipedia)* | **896.2 MB** Working Set *(down from 1,090.2 MB — **-17.8%**)* |
| **Post-Churn Recovery** *(back to 1 tab)* | **653.5 MB** Working Set / **399.9 MB** WebView2 Private |
| **Tab Switch / Sidebar Toggle / Command Palette** | **9.48 ms** / **10.67 ms** / **15.99 ms** avg |
| **Idle Process-Tree CPU** | **0.47%** |

</div>

> Full per-process methodology & tables: [docs/BENCHMARKS.md](docs/BENCHMARKS.md)

<div align="center">
<br />
<img src="docs/assets/mew-divider.svg" width="900" alt="" />
</div>

## ✨ Built for Flow — Without Reflow or Noise

<div align="center">

<img src="docs/assets/mew-features-showcase.svg" width="900" alt="Animated Feature Showcase: Hover-Overlay Sidebar, Split View, Zero-Overhead Spaces & Command Palette" />

</div>

<div align="center">
<br />
<img src="docs/assets/mew-divider.svg" width="900" alt="" />
</div>

## 🎨 9 Real-Time Native Themes

Live-synced across WinUI 3 chrome, sidebars, dialogs, and web `prefers-color-scheme` with zero restart.

<div align="center">

<img src="docs/assets/mew-themes-strip.svg" width="900" alt="Animated Gallery of Mew Browser's 9 Real-Time Themes" />

</div>

<div align="center">
<br />
<img src="docs/assets/mew-divider.svg" width="900" alt="" />
</div>

## ⬇️ Download

> Runs on **Windows 10 (Build 19041 / 2004+)** and **Windows 11 (`x64`)** — per-user install, no admin rights required.

<div align="center">

### 👉 [Download `MewBrowserSetup-Standalone-win-x64.exe`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe)
*Recommended for every Windows laptop & PC — bundles `.NET 10` & `Windows App Runtime 2.7.2` out of the box.*

</div>

| Other Options | When to Choose |
|---|---|
| [`MewBrowserSetup-win-x64.exe`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-win-x64.exe) | Smaller download if `.NET 10 Desktop Runtime` & `Windows App Runtime 2.7.2` are already installed |
| [`MewBrowser-win-x64.msix`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowser-win-x64.msix) | Testing MSIX packaging (requires Developer Mode or local trusted cert until Authenticode-signed) |

> **First launch note:** Until an Authenticode EV certificate is configured, Windows SmartScreen may ask you to click **More info → Run anyway**. Every release ships `SHA256SUMS.txt` and [GitHub Artifact Attestations](https://github.com/Panav-Payappagoudar/mew/attestations), and upgrades preserve your data in `%LOCALAPPDATA%\MewBrowser`.

---

<details>
<summary><b>🛠️ Architecture, Honest Scope, Build Instructions & Docs</b></summary>

### Scope & Privacy
- **Local-First & Isolated:** Built-in tracker blocking, strict TLS validation, isolated Private Windows (`Ctrl+Shift+N`), zero telemetry, and sanitized logs.
- **Unpacked Extensions:** Supports local unpacked `manifest.json` extensions via WebView2; direct Chrome Web Store (`.crx`) installs and toolbar extension popups are not exposed by Evergreen WebView2.
- **No Cloud Account / Vault:** Optional WebView2 platform autofill is supported; custom sync and password vaults are intentionally omitted.

### Build from Source (`WinUI 3` · `.NET 10` · `SQLite`)

```powershell
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

[Architecture](docs/ARCHITECTURE.md) · [Benchmarks](docs/BENCHMARKS.md) · [User Guide](docs/USER_GUIDE.md) · [QA Matrix](docs/QA_MATRIX.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md) · [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [MIT License](LICENSE)

</details>
