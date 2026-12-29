<div align="center">

<img src="Browser/Assets/Mew.png" width="76" alt="Mew Browser Logo" />

# Mew Browser

**A quiet, lightweight, native Windows browser — built to get out of your way.**

[![Latest Release](https://img.shields.io/github/v/release/Panav-Payappagoudar/mew?label=Download&color=4f8cff&style=for-the-badge)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-1f2328?style=for-the-badge&logo=windows)](https://github.com/Panav-Payappagoudar/mew/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/Panav-Payappagoudar/mew/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/Panav-Payappagoudar/mew/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-2ea043?style=for-the-badge)](LICENSE)

[Download Latest (`v1.4.2`)](https://github.com/Panav-Payappagoudar/mew/releases/latest) · [Why Mew?](#why-mew) · [Features](#everything-you-need-every-day) · [Shortcuts](#keyboard-first-navigation) · [Build from Source](#build-from-source)

</div>

---

## Why Mew?

Most modern browsers feel loud, cluttered, and heavy before you even open your first tab.

**Mew** is an original native Windows web browser built with **C#**, **WinUI 3**, **.NET 10**, and **Microsoft Edge WebView2** — taking inspiration from minimalist desktop tools like Search Browser on macOS while feeling right at home on Windows 10 and 11.

- **Zero clutter, native Windows craft:** No Electron shell, no bundled second copy of Chromium, and no bloated sidebars or promotional feeds. Mew uses the WebView2 runtime already built into Windows.
- **Resource discipline from the ground up:** Blank Start Pages instantiate **zero** browser processes. Inactive tabs are automatically suspended, throttled via Windows EcoQoS, and reclaimed when idle.
- **Built for daily-driver flow:** Vertical tabs that expand on hover or stay tucked away, Spaces, Split View, Command Palette (`Ctrl+Shift+P`), Reader Mode (`Ctrl+Alt+R`), built-in tracker blocking, and Chrome/Edge bookmark & history import.

---

## Download & Install (`v1.4.2`)

Grab the latest release straight from GitHub — no developer setup required:

| Installer | Size | Best For | Direct Download |
|---|---|---|---|
| **Standalone Setup** *(Recommended)* | ~44.7 MB | Most Windows 10/11 users — bundles .NET 10 & Windows App Runtime; zero extra prerequisites | [**MewBrowserSetup-Standalone-win-x64.exe**](https://github.com/Panav-Payappagoudar/mew/releases/download/v1.4.2/MewBrowserSetup-Standalone-win-x64.exe) |
| **Lightweight Setup** | ~8.8 MB | Systems with .NET 10 Desktop Runtime & Windows App Runtime 2.7.2 already installed | [MewBrowserSetup-win-x64.exe](https://github.com/Panav-Payappagoudar/mew/releases/download/v1.4.2/MewBrowserSetup-win-x64.exe) |
| **MSIX Package** *(Preview)* | ~11.5 MB | Technical testing (requires Windows Developer Mode or local certificate trust) | [MewBrowser-win-x64.msix](https://github.com/Panav-Payappagoudar/mew/releases/download/v1.4.2/MewBrowser-win-x64.msix) |

> **First-run SmartScreen note:** Current public builds are signed with SHA-256 checksums and [GitHub Artifact Attestations](https://github.com/Panav-Payappagoudar/mew/attestations) rather than a paid Authenticode EV certificate, so Windows SmartScreen may ask you to confirm **More info → Run anyway** on first launch. Your data stays safely inside `%LOCALAPPDATA%\MewBrowser` across upgrades and uninstalls.

<details>
<summary>Verify download checksums & update instructions</summary>

Compare your downloaded installer against `SHA256SUMS.txt` on the [v1.4.2 release page](https://github.com/Panav-Payappagoudar/mew/releases/tag/v1.4.2):

```powershell
Get-FileHash .\MewBrowserSetup-Standalone-win-x64.exe -Algorithm SHA256
```

Mew targets **Windows 10 (version 2004 / Build 19041+)** and **Windows 11 (`x64`)** using the Evergreen Microsoft Edge WebView2 Runtime (pre-installed on Windows 11). Open **Settings (`Ctrl+,`) → Updates & Reset → Check for Updates** anytime inside Mew to check for newer releases.

</details>

---

## Everything You Need Every Day

### Workspace & Tab Flow
- **Customisable Vertical Sidebar:** Switch between **Always Expanded**, **Always Collapsed**, or **Expand on Hover** (with configurable leave delay, compact density, and focus/menu guards so it never flickers).
- **Tab Groups, Pinning & Spaces:** Keep work, research, and personal sessions separated with instant Space switching, collapsible tab groups, drag-and-drop reordering, mute indicators, and persistent `Ctrl+Shift+T` closed-tab recovery.
- **Side-by-Side Split View (`Ctrl+\`):** Browse two pages in horizontal or vertical split panes with an adjustable divider and independent navigation.
- **Manual Start Page Shortcuts (Quick Pins):** Pin only the websites you choose (`+ Add shortcut`) with real cached favicons — never polluted by random browsing history.

### Speed, Comfort & Everyday Tools
- **Customisable Toolbar & Searchable Settings (`Ctrl+,`):** Right-click the toolbar to show/hide Home, Sidebar, Bookmarks, History, Downloads, Split View, and the Bookmarks Bar, or configure everything across 9 searchable Settings categories.
- **Distraction-Free Reader Mode (`Ctrl+Alt+R`):** Clean article extraction with dark/light reading surfaces and adjustable font sizes.
- **Chrome / Edge Importer & Library (`Ctrl+Shift+O` / `Ctrl+H` / `Ctrl+J`):** Read-only bookmark and history import from Chrome or Edge, Netscape HTML export, nested folders, date-grouped history, and a download manager with pause, resume, retry, and folder reveal.
- **Per-Site Zoom & Multi-Window Support:** Remembers zoom levels per origin, supports OAuth/MFA popups (`window.opener`) without losing cookies, and runs dark, light, or system-matched themes.

### Privacy & Security by Default
- **Built-In Tracker & Ad Blocking:** Domain and cosmetic filtering with one-click per-site pause in the **Site Shield** flyout.
- **Fail-Closed TLS & Certificate Inspection:** Inspect live TLS issuers and expiry in the address bar; self-signed, invalid, and expired certificates are rejected immediately by default.
- **Truly Isolated Private Windows (`Ctrl+Shift+N`):** Ephemeral per-window profiles deleted on exit, session-only site permissions (never inheriting normal grants), zero disk history/download persistence, and automatic URL/token redaction in logs (`LogSanitizer`).
- **Crash-Safe Storage:** SQLite (`v4`) migrations run inside transactions with pre-migration integrity-checked backups and Safe-Mode recovery after repeated startup crashes.

---

## Keyboard-First Navigation

Mew uses familiar Chromium shortcuts across tabs, address bar, and web pages while keeping web-page text editing (`Ctrl+C`, `Ctrl+V`, `Ctrl+X`, `Ctrl+A`, `Ctrl+B`) untouched inside inputs. Nearly every command can also be rebound in **Settings → Keyboard Shortcuts**.

| Shortcut | Action |
|---|---|
| `Ctrl+T` · `Ctrl+W` · `Ctrl+Shift+T` | New Tab · Close Tab / Window · Reopen Closed Tab |
| `Ctrl+Tab` · `Ctrl+Shift+Tab` · `Ctrl+1..9` | Next Tab · Previous Tab · Jump to Tab |
| `Ctrl+L` (`Alt+D`) · `Ctrl+K` | Focus Address Bar · Search in Address Bar |
| `Ctrl+Shift+P` *(customisable)* | Open **Command Palette** (`@tabs`, `@bookmarks`, `@history`, actions) |
| `Ctrl+B` · `Ctrl+\` · `Ctrl+Alt+R` | Toggle Sidebar · Split View · Reader Mode |

<details>
<summary>View full keyboard shortcut reference</summary>

| Shortcut | Action |
|---|---|
| `Ctrl+N` · `Ctrl+Shift+N` · `Ctrl+Shift+W` | New Window · New Private Window · Close Window |
| `Ctrl+R` (`F5`) · `Ctrl+Shift+R` (`Ctrl+F5`) | Reload · Hard Reload (Bypass Cache) |
| `Alt+Left` · `Alt+Right` · `Alt+Home` | Back · Forward · Go Home |
| `Esc` | Stop Loading / Dismiss Palette, Find Bar, or Reader Mode |
| `Ctrl+F` (`F3` / `Shift+F3`) | Find in Page / Next / Previous |
| `Ctrl+D` · `Ctrl+Shift+O` · `Ctrl+Shift+B` | Bookmark Page · Bookmarks Manager · Toggle Bookmarks Bar |
| `Ctrl+H` · `Ctrl+J` · `Ctrl+Shift+Delete` | History · Downloads · Privacy & Clear Browsing Data |
| `F12` (`Ctrl+Shift+I`) · `Ctrl+U` | Developer Tools · View Page Source |
| `Ctrl+P` · `Ctrl+S` · `Ctrl+O` | Print · Save Page As · Open Local File |
| `Ctrl++` · `Ctrl+-` · `Ctrl+0` | Zoom In · Zoom Out · Reset Zoom |
| `Ctrl+,` · `F11` | Settings · Toggle Fullscreen |

</details>

---

## Architecture & Honest Scope

| Layer | Technology |
|---|---|
| **Desktop Shell & UI** | C#, **WinUI 3** (`Windows App SDK 2.7.2`), MVVM (`CommunityToolkit.Mvvm`) |
| **Runtime** | **.NET 10** (`net10.0-windows10.0.19041.0`, `win-x64`) |
| **Web Engine** | **Microsoft Edge WebView2** Evergreen Runtime |
| **Local Storage** | **SQLite** (`Microsoft.Data.Sqlite` + `SQLitePCLRaw`) |

**Current platform & feature boundaries:**
- **Extensions:** Supports loading local **unpacked** extension folders (`manifest.json`) with permission review, enable/disable, and restart persistence via WebView2 (`AreBrowserExtensionsEnabled`); direct Chrome Web Store (`.crx`) installation and toolbar extension action popups are not supported by Evergreen WebView2.
- **Deferred intentionally:** Built-in custom password vault (designed in [PASSWORD_SECURITY_DESIGN.md](docs/PASSWORD_SECURITY_DESIGN.md); WebView2 platform autofill remains optional) and cloud account sync (local-first profile).
- **Platform:** Targets Windows 10/11 `x64` (`ARM64` installers are not yet published).

---

## Build from Source

Requires **Windows 10/11**, **.NET 10 SDK**, and **Visual Studio / Windows App SDK build tools** (plus **Inno Setup 6** if building installers).

```powershell
# Build solution & run all 84 unit tests
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

<details>
<summary>Publish standalone executables & build Windows installers / MSIX</summary>

```powershell
# Publish framework-dependent (Lightweight) & self-contained (Standalone) outputs
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained false -p:Platform=x64 -p:WindowsAppSDKSelfContained=false -o artifacts\publish\win-x64
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o artifacts\publish\standalone-win-x64

# Build Lightweight EXE, Standalone EXE, and MSIX packages
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser.iss
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser-Standalone.iss
.\installer\Build-Msix.ps1
```

</details>

---

## Documentation

- **Getting Started:** [User Guide](docs/USER_GUIDE.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md)
- **Security & Privacy:** [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [Security Threat Model](docs/SECURITY_THREAT_MODEL.md)
- **Engineering & QA:** [Architecture](docs/ARCHITECTURE.md) · [Benchmarks](docs/BENCHMARKS.md) · [QA Compatibility Matrix](docs/QA_MATRIX.md) · [Testing Report](docs/TESTING_REPORT.md) · [Release & Signing Guide](docs/RELEASE_AND_SIGNING.md)
- **Project:** [Contributing](CONTRIBUTING.md) · [Third-Party Notices](THIRD_PARTY_NOTICES.md) · [License (MIT)](LICENSE)
