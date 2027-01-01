<div align="center">

<br />

<img src="Browser/Assets/Mew.png" width="92" alt="Mew Browser" />

# Mew

### The quiet, native Windows browser built to get out of your way.

No news feeds. No shopping sidebars. No second Chromium eating your battery.<br />
Just fast, calm everyday browsing crafted natively for Windows 10 and 11.

<br />

<a href="https://github.com/Panav-Payappagoudar/mew/releases/latest">
  <img src="https://img.shields.io/badge/Download_Mew_v1.4.5-Windows_10%2F11_x64-5B8AF0?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Mew v1.4.5 for Windows" />
</a>

<br /><br />

[![Latest Release](https://img.shields.io/github/v/release/Panav-Payappagoudar/mew?label=Release&color=2ea043&style=flat-square)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![Build Status](https://img.shields.io/github/actions/workflow/status/Panav-Payappagoudar/mew/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Panav-Payappagoudar/mew/actions/workflows/ci.yml)
[![Windows 10 / 11](https://img.shields.io/badge/Platform-Windows%2010%20%26%2011%20(x64)-1f2328?style=flat-square)](#-get-mew-for-windows)
[![License: MIT](https://img.shields.io/badge/License-MIT-6e7681?style=flat-square)](LICENSE)

<br />

[Download](#-get-mew-for-windows) · [What Makes Mew Different](#-why-people-switch-to-mew) · [Themes](#-crafted-themes) · [Shortcuts & Gestures](#-built-for-flow) · [Technical Details](#for-developers)

</div>

---

## ✨ Why People Switch to Mew

Modern browsers try to be a storefront, an ad network, and an operating system before they let you read a single webpage. **Mew** goes the opposite direction.

Inspired by minimalist macOS browsers like Search Browser — and built from scratch in native WinUI 3 — Mew keeps your screen clear, your laptop cool, and your focus unbroken.

<table>
<tr>
<td width="50%" valign="top">

### 🪶 Light on Memory & Battery
Blank tabs start with **zero** browser-engine processes. Background tabs suspend automatically, throttle CPU with Windows EcoQoS, and give RAM back the moment you close a tab.

</td>
<td width="50%" valign="top">

### 🧭 Sidebar That Floats, Never Breaks Layouts
Keep tabs **Always Expanded**, **Always Collapsed**, or set to **Expand on Hover**. Hovering smoothly slides the sidebar over the page edge without squishing or reflowing open websites.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🌓 Spaces & Split View Built In
Separate Work, Study, and Personal tabs into instant **Spaces**, organize tab groups, or view any two websites side-by-side in **Split View** (`Ctrl+\`).

</td>
<td width="50%" valign="top">

### 🛡️ Private & Calm by Default
Built-in tracker & ad blocking, strict certificate checks, truly ephemeral Private Windows (`Ctrl+Shift+N`), and a distraction-free **Reader Mode** (`Ctrl+Alt+R`).

</td>
</tr>
</table>

---

## 🎨 Crafted Themes

Switch palettes in real time across windows, sidebars, and menus inside **Settings (`Ctrl+,`) → Appearance**:

| Theme | Aesthetic | Tone |
|---|---|---|
| **Charcoal Dark** | Deep matte neutral shell with soft blue focus accents | Dark *(Default)* |
| **Obsidian OLED** | True-black ink surfaces for crisp contrast and OLED displays | Dark |
| **Nord Arctic** | Cool polar slate & frost cyan inspired by the Nord palette | Dark |
| **Rosé Pine** | Velvet dusk charcoal paired with muted iris & rose accents | Dark |
| **Espresso Mocha** | Warm dark cocoa tones with soft amber highlights | Dark |
| **Botanical Forest** | Deep muted pine-slate paired with calm sage green | Dark |
| **Daylight Crisp** | Clean, high-clarity daytime neutral canvas | Light |
| **Warm Paper** | Low-glare warm cream designed for long reading sessions | Light |
| **Follow Windows** | Automatically adapts to your Windows Light / Dark theme | System |

---

## ⚡ Built for Flow

- **Laptop Touchpad Gestures:** Swipe left or right with two fingers to go **Back / Forward**, or pull down at the top of a page to **Reload** — complete with subtle edge pills and mouse side-button (`XButton1`/`XButton2`) support.
- **Command Palette (`Ctrl+Shift+P`):** Jump straight to any open tab, bookmark, history entry, Space, or browser action without lifting your hands off the keyboard.
- **Only Your Shortcuts on New Tabs:** Start Pages show only the Quick Pins you explicitly add — never unsolicited news cards or random browsing history.
- **Easy Chrome & Edge Switch:** Bring over your bookmarks and browsing history in seconds from Chrome or Microsoft Edge, or export anytime to standard Netscape HTML.
- **Familiar Keyboard Habits:** Standard `Ctrl+T`, `Ctrl+W`, `Ctrl+Shift+T`, `Ctrl+L`, `Ctrl+Tab`, `F11`, and `Ctrl+Shift+Delete` work reliably across tabs and windows without hijacking web editors (`Ctrl+C`/`V`/`B`).

---

## ⬇️ Get Mew for Windows

> Works on **Windows 10 (2004 / Build 19041+)** and **Windows 11 (`x64`)**.

### Recommended Download
👉 **[Download `MewBrowserSetup-Standalone-win-x64.exe` (`v1.4.5`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-Standalone-win-x64.exe)**  
One installer with everything included — zero extra runtimes to hunt down.

| Other Options | When to Choose |
|---|---|
| [**Lightweight Installer** (`MewBrowserSetup-win-x64.exe`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowserSetup-win-x64.exe) | Smaller download if `.NET 10 Desktop Runtime` & `Windows App Runtime 2.7.2` are already installed |
| [**MSIX Package** (`MewBrowser-win-x64.msix`)](https://github.com/Panav-Payappagoudar/mew/releases/latest/download/MewBrowser-win-x64.msix) | Testing MSIX packaging (requires Developer Mode or trusted local certificate unless Authenticode-signed) |

> **First launch note:** Until an Authenticode EV certificate is configured, Windows SmartScreen may ask you to click **More info → Run anyway** on the first install. All releases include verifiable `SHA256SUMS.txt` hashes and [GitHub Artifact Attestations](https://github.com/Panav-Payappagoudar/mew/attestations). Upgrading or uninstalling preserves your profile in `%LOCALAPPDATA%\MewBrowser`.

---

## 💬 Feedback & Honest Scope

Mew is actively developed and honest about what it does and doesn't ship yet:
- **Unpacked Extensions:** Supports installing local unpacked extension folders (`manifest.json`) via WebView2, with permission inspection and restart persistence. Direct Chrome Web Store (`.crx`) installs and toolbar extension popups are not supported by Evergreen WebView2.
- **No Cloud Account / Password Vault:** Local-first by design — zero telemetry, no mandatory sign-in, and no custom password manager (WebView2 platform autofill remains optional in Settings).

Found a bug or want to suggest an improvement? [**Open an issue**](https://github.com/Panav-Payappagoudar/mew/issues) or inspect the docs below.

---

<a id="for-developers"></a>
<details>
<summary><b>🛠️ For Developers: Architecture, Shortcuts, Build Instructions & Documentation</b></summary>

### Stack
- **Shell & UI:** C#, WinUI 3 (`Windows App SDK 2.7.2`), MVVM (`CommunityToolkit.Mvvm`)
- **Runtime:** `.NET 10` (`win-x64`)
- **Rendering Engine:** Microsoft Edge WebView2 (Evergreen Runtime)
- **Storage:** SQLite (`Microsoft.Data.Sqlite` with transactional migrations & Safe-Mode crash recovery)

### Build & Test Locally

```powershell
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

### Docs & Policies
- [User Guide](docs/USER_GUIDE.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md)
- [Architecture](docs/ARCHITECTURE.md) · [Benchmarks](docs/BENCHMARKS.md) · [QA Compatibility Matrix](docs/QA_MATRIX.md) · [Testing Report](docs/TESTING_REPORT.md)
- [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [Security Threat Model](docs/SECURITY_THREAT_MODEL.md)
- [Contributing](CONTRIBUTING.md) · [Release & Signing Guide](docs/RELEASE_AND_SIGNING.md) · [MIT License](LICENSE)

</details>
