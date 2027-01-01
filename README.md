<div align="center">

<br />

<img src="Browser/Assets/Mew.png" width="104" alt="Mew Browser" />

# Mew

### Every tab shouldn't cost 300 MB.
**A quiet, native WinUI 3 browser for Windows engineered around low RAM, zero bloat, and keyboard flow.**

<br />

<a href="https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe">
  <img src="https://img.shields.io/badge/Download_Mew_for_Windows-Standalone_x64-5B8AF0?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Mew Browser Standalone Installer" />
</a>
&nbsp;
<a href="#-measured-benchmarks">
  <img src="https://img.shields.io/badge/See_RAM_Benchmarks-%E2%86%93-1C3B2F?style=for-the-badge" alt="See RAM Benchmarks" />
</a>

<br /><br />

[![Release](https://img.shields.io/github/v/release/Panav-Payappagoudar/mew?label=Latest&color=2ea043&style=flat-square)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/Panav-Payappagoudar/mew/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Panav-Payappagoudar/mew/actions/workflows/ci.yml)
[![Windows 10 / 11](https://img.shields.io/badge/Windows-10%20%26%2011%20(x64)-181B22?style=flat-square)](#-download)
[![Memory](https://img.shields.io/badge/Blank_Tab_RAM--76%25_vs_Edge-5EC29A?style=flat-square)](#-measured-benchmarks)
[![License: MIT](https://img.shields.io/badge/License-MIT-6e7681?style=flat-square)](LICENSE)

<br />

<img src="docs/assets/mew-hero-preview.svg" width="900" alt="Mew Browser Animated Shell — Hover-Overlay Vertical Sidebar, Split View, Command Palette & Live Low-RAM Lifecycle" />

</div>

<br />

---

## ⚡ Why Mew Uses Way Less RAM

Most "lightweight" browsers bundle Electron or ship a full duplicate copy of Chromium, then eagerly spawn renderer processes for restored tabs and background updaters.

**Mew takes a native-first architecture:** a thin **C# / WinUI 3** shell paired with lazy-initialized **Microsoft Edge WebView2** — only spawning browser processes when a tab is actually viewed.

<div align="center">

<img src="docs/assets/mew-ram-architecture.svg" width="900" alt="Mew Low-RAM Architecture vs Typical Browsers" />

</div>

- **`0 MB` Unloaded & Blank Tabs:** Start Pages and restored background tabs hold **zero** `msedgewebview2.exe` processes until you click them.
- **Immediate Low-Memory Mode on Switch & Minimize:** Hidden background tabs (and minimized windows) automatically drop to `CoreWebView2MemoryUsageTargetLevel.Low` without breaking audio, active downloads, or losing page state.
- **EcoQoS Background Suspension:** Idle tabs suspend and receive Windows EcoQoS execution-speed throttling (`SetProcessInformation`), while heavy excess background WebViews reclaim automatically.
- **Stripped Background Bloat + Gentle Working-Set Trim:** Disables unused Chromium component updaters, sync, and domain-reliability services at launch, releases completed download COM wrappers, and trims freed host pages when tabs or windows close.

---

## 📊 Measured Benchmarks

All numbers below are **real process-tree measurements** (native WinUI 3 shell + every `msedgewebview2.exe` Browser, Renderer, GPU, and Utility child process) measured on `Windows x64`, compared against a clean **Microsoft Edge** install running the identical Chromium `159.0.4402.78` engine (`--no-first-run`).

<div align="center">

<img src="docs/assets/mew-benchmarks.svg" width="900" alt="Mew Browser Animated Memory & Latency Benchmarks vs Microsoft Edge" />

</div>

| Scenario | Mew | Clean Microsoft Edge | Delta |
|---|---:|---:|---:|
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.4 MB Priv / 183.9 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.3% Priv / -76.3% WS** |
| **After Closing 9 Tabs (`1` left)** | `8` procs · **719.5 MB Priv / 909.2 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-36.6% Priv / -47.2% WS** |
| **10 Active Real Sites** | `17` procs · **1,537.6 MB Priv / 2,380.5 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-10.7% Priv / -11.2% WS** |
| **5 Active Real Sites** | `12` procs · **1,128.5 MB Priv / 1,722.2 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | **+2.4% Priv / +6.9% WS** |

<div align="center">

| Latest `main` Build (`--ux-audit`) | Observed Measurement |
|---|---|
| **4 Active Heavy Sites** *(WinUI 3 Learn, MDN, GitHub, Wikipedia)* | **896.2 MB** Working Set *(trimmed down from 1,090.2 MB — **-17.8%**)* |
| **Post-Churn Recovery** *(back to 1 tab)* | **653.5 MB** Working Set / **399.9 MB** WebView2 Private |
| **Tab Switch / Sidebar Toggle / Command Palette** | **9.48 ms** / **10.67 ms** / **15.99 ms** avg |
| **Idle Process-Tree CPU** | **0.47%** |

</div>

> Full methodology & per-process breakdown: [docs/BENCHMARKS.md](docs/BENCHMARKS.md)

---

## ✨ Built for Speed & Focus — Without the Clutter

No shopping widgets, no news feeds, no telemetry, and no bloated dashboard New Tab pages.

<div align="center">

<img src="docs/assets/mew-features-showcase.svg" width="900" alt="Mew Features — Hover-Overlay Sidebar, Split View, Workspaces & Command Palette" />

</div>

---

## 🎨 9 Real-Time Native Themes

Switch palettes inside **Settings (`Ctrl+,`) → Appearance** — chrome, sidebar, flyouts, and web `prefers-color-scheme` update live with zero restart.

<div align="center">

<img src="docs/assets/mew-themes-strip.svg" width="900" alt="Mew Browser 9 Real-Time Themes" />

</div>

---

## ⬇️ Download

> Works on **Windows 10 (Build 19041 / 2004+)** and **Windows 11 (`x64`)** — installs per-user with no admin rights required.

### Recommended for Every Windows Laptop & PC
👉 **[Download `MewBrowserSetup-Standalone-win-x64.exe`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe)**  
Self-contained `.NET 10` + `Windows App Runtime 2.7.2` — zero manual runtime hunting.

| Other Packages | Notes |
|---|---|
| [`MewBrowserSetup-win-x64.exe`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-win-x64.exe) | Smaller installer if `.NET 10 Desktop Runtime` & `Windows App Runtime 2.7.2` are already installed |
| [`MewBrowser-win-x64.msix`](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowser-win-x64.msix) | MSIX package for testing (requires Developer Mode or local trusted cert until Authenticode-signed) |

> **First install note:** Until an Authenticode EV certificate is configured, Windows SmartScreen may ask you to click **More info → Run anyway**. Every release ships `SHA256SUMS.txt` and [GitHub Artifact Attestations](https://github.com/Panav-Payappagoudar/mew/attestations), and upgrades preserve your data in `%LOCALAPPDATA%\MewBrowser`.

---

<details>
<summary><b>🛠️ Architecture, Honest Scope, Build Instructions & Docs</b></summary>

### Scope & Transparency
- **Private & Local-First:** Zero telemetry, isolated Private Windows (`Ctrl+Shift+N`), built-in tracker blocking, and sanitized logs.
- **Unpacked Extensions:** Supports local unpacked extensions (`manifest.json`) via WebView2; Chrome Web Store `.crx` direct installs and toolbar extension popups are not exposed by Evergreen WebView2.
- **No Cloud Account / Password Vault:** Optional WebView2 autofill is supported; custom sync and credential vaults are intentionally omitted.

### Stack & Local Build
- **Shell:** C# · WinUI 3 (`Windows App SDK 2.7.2`) · `.NET 10` (`win-x64`) · SQLite WAL · Evergreen WebView2

```powershell
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

### Documentation
[Architecture](docs/ARCHITECTURE.md) · [Benchmarks](docs/BENCHMARKS.md) · [User Guide](docs/USER_GUIDE.md) · [QA Matrix](docs/QA_MATRIX.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md) · [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [MIT License](LICENSE)

</details>
