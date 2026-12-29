# Mew Browser (`v1.4.2`)

A lightweight, native Windows web browser built with C#, .NET 10, WinUI 3, Microsoft Edge WebView2, and SQLite.

Inspired by the restrained minimalism and resource discipline of Search Browser on macOS, Mew pairs an uncluttered vertical-tab Windows shell with lazy WebView2 instantiation, automatic background suspension + EcoQoS power throttling, memory-aware tab reclamation, tracker blocking, Split View, Spaces, Command Palette, and distraction-free Reader Mode.

---

## Download & Install (`v1.4.2`)

1. Go to the [Latest GitHub Release](https://github.com/Panav-Payappagoudar/mew/releases/latest).
2. **Recommended for most Windows users**: Download **`MewBrowserSetup-Standalone-win-x64.exe`** (`44.65 MiB`).
   - Zero extra runtime prerequisites (bundles .NET 10 + Windows App Runtime; uses built-in Windows Edge WebView2 Runtime).
3. **Power-user / Minimal alternative**: `MewBrowserSetup-win-x64.exe` (`8.71 MiB`, requires `.NET 10 Desktop Runtime` + `Windows App Runtime 2.7.2` + `WebView2`).
   - *(Technical preview only)* `MewBrowser-win-x64.msix` (`11.42 MiB`) requires Windows Developer Mode or local cert trust until CI Authenticode signing is provisioned ([Release & Signing Guide](docs/RELEASE_AND_SIGNING.md)).
4. **Verify Integrity**: Compare downloads against `SHA256SUMS.txt` on the release page (and verify CI provenance with `gh attestation verify`):
   ```powershell
   Get-FileHash .\MewBrowserSetup-Standalone-win-x64.exe -Algorithm SHA256
   ```
5. **Update**: Inside Mew, open **Settings (`Ctrl+,`) → Check for Updates**. When both manifest ECDSA signing (`update-manifest.json.sig`) and trusted Authenticode publisher signing are provisioned in the release build, Mew downloads into a restricted local staging folder, verifies SHA-256 + Authenticode publisher identity, backs up `mew.db`, and revalidates before launch; on unsigned community builds, in-app auto-install stays disabled and Settings opens GitHub Releases cleanly for manual download and `SHA256SUMS.txt` verification.
6. **Uninstall**: Use **Windows Settings → Apps → Installed apps → Mew Browser → Uninstall**. Interactive uninstall preserves `%LOCALAPPDATA%\MewBrowser` by default and prompts before removing bookmarks/history.

> **SmartScreen & Signing Notice**: Current public builds (`v1.4.2`) include SHA-256 checksums and GitHub Artifact Attestations (proving CI build provenance), which are distinct from Windows Authenticode publisher code signing. Until an Authenticode certificate is provisioned, SmartScreen prompts appear on first run. See [TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) and [RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).

---

## Supported Platform Policy

| Requirement | Policy (`v1.4.x`) |
|---|---|
| **Operating System** | Windows 10 version 2004 (Build `19041+`) or Windows 11 |
| **Architecture** | `x64` (`win-x64`). Native `ARM64` installers are not yet published. |
| **Browser Engine** | Microsoft Edge WebView2 Evergreen Runtime (built into Windows 11; free Microsoft download on Windows 10) |
| **Release Channels** | Stable (`vX.Y.Z`) and Preview prereleases (`vX.Y.Z-preview.N`) on GitHub Releases |

---

## Key Features

- **Native WinUI 3 Shell**: Borderless Windows 11 title bar with DPI-scaled passthrough regions, multi-monitor window placement & off-screen recovery, Dark (default), Light, and System themes (`Ctrl+,`), file/URL drag-and-drop onto the window, and familiar Chromium shortcuts (`ShortcutRegistry`).
- **Command Palette (`Ctrl+Shift+P`, configurable)** & **Omnibox Scopes**: Search open tabs across windows (`@tabs`), bookmarks (`@bookmarks`), history (`@history`), and Spaces without conflicting with `Ctrl+K` web search.
- **Collapsible Vertical Tabs & Groups (`Ctrl+B`)**: Compact (`54px`) and expanded (`238px`) sidebar modes, collapsible Tab Groups, drag-and-drop reordering, pinning, mute badges, disk-cached PNG favicons, and persistent `Ctrl+Shift+T` closed-tab recovery across restarts.
- **Resource-Aware Lifecycle**: Native XAML Blank New Tab + Quick Pins (`0` WebView2 processes on idle start), `Unloaded` restored background tabs, `Low` memory mode + `TrySuspendAsync()` + Windows EcoQoS (`ProcessPowerThrottling`), automatic inactive discard with scroll-Y restoration protecting active/split/audio/form-dirty tabs, and a live Memory Inspector.
- **Productivity**: Horizontal/vertical **Split View (`Ctrl+\`)**, isolated **Spaces**, distraction-free **Reader Mode (`Ctrl+Alt+R`)**, **Bookmarks Bar (`Ctrl+Shift+B`)** + Netscape HTML import/export + **Chrome/Edge read-only Bookmark & History importer**, date-grouped **History (`Ctrl+H`)**, **Downloads (`Ctrl+J`)** with Pause/Resume/Retry & executable confirmation, **Per-Site Zoom (`site_zoom`)**, **Find (`Ctrl+F`)**, **Print (`Ctrl+P`)**, **Save Page As (`Ctrl+S`)**, **DevTools (`F12`)**, and **View Page Source (`Ctrl+U`)**.
- **Privacy & Security**: Targeted EasyList/cosmetic tracker blocking, **Site Shield Flyout** (TLS certificate issuer/protocol/expiry, mixed-content warnings, permissions, 1-click allowlist), Cookie Inspector & single-origin storage wipe, isolated **Private Windows (`Ctrl+Shift+N`)** with session-scoped permissions cleared on close, URL/token/private log redaction (`LogSanitizer`), cross-origin WebMessage rejection, `AreHostObjectsAllowed = false`, and Safe-Mode recovery after consecutive startup crashes.

### Explicitly Unsupported / Deferred Capabilities
- **Custom Password Vault & Cross-Device Account Sync**: Not implemented (Stage 5 password vault design preserved in [PASSWORD_SECURITY_DESIGN.md](docs/PASSWORD_SECURITY_DESIGN.md); optional WebView2 platform password autosave/autofill switches remain configurable in Settings).
- **Chrome Web Store Extensions**: Not supported by stock Evergreen WebView2 architecture.
- **Built-in Web Page Translation UI**: Chromium's Chromium `TranslateUI` popup is disabled (`--disable-features=TranslateUI`).

---

## Build, Test, and Package

```powershell
# Build solution (Release x64)
dotnet build Browser.sln -c Release -p:Platform=x64

# Run the automated unit test suite
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build

# Publish framework-dependent (Lightweight) & Standalone payloads
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained false -p:Platform=x64 -p:WindowsAppSDKSelfContained=false -o artifacts\publish\win-x64
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o artifacts\publish\standalone-win-x64

# Build Windows installers & MSIX
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser.iss
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser-Standalone.iss
.\installer\Build-Msix.ps1
```

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` / `Ctrl+Shift+T` | New Tab / Close Tab / Reopen Closed Tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` / `Ctrl+1..9` | Next / Previous / Jump to Tab |
| `Ctrl+L` (`Alt+D`) / `Ctrl+K` (`Ctrl+E`) | Focus Address Bar / Search Prefix (`? `) |
| `Ctrl+Shift+P` *(configurable)* | Command Palette |
| `Ctrl+N` / `Ctrl+Shift+N` / `Ctrl+Shift+W` | New Window / Private Window / Close Window |
| `Ctrl+R` (`F5`) · `Ctrl+Shift+R` (`Ctrl+F5`) | Reload / Hard Reload |
| `Alt+Left` / `Alt+Right` / `Alt+Home` | Back / Forward / Go Home |
| `F12` / `Ctrl+Shift+I` · `Ctrl+U` | Developer Tools / View Page Source |
| `Ctrl+F` (`F3` / `Shift+F3`) | Find in Page / Next / Previous |
| `Ctrl+D` / `Ctrl+Shift+O` / `Ctrl+Shift+B` | Bookmark Page / Library / Bookmarks Bar |
| `Ctrl+H` / `Ctrl+J` / `Ctrl+Shift+Delete` | History / Downloads / Privacy & Clear Data |
| `Ctrl+P` / `Ctrl+S` / `Ctrl+O` | Print / Save Page As / Open Local File |
| `Ctrl+B` / `Ctrl+\` / `Ctrl+Alt+R` | Toggle Sidebar / Split View / Reader Mode |
| `Ctrl+,` / `F11` / `Ctrl++` `Ctrl+-` `Ctrl+0` | Settings / Fullscreen / Zoom Controls |

---

## Documentation & Governance

- [User Guide](docs/USER_GUIDE.md) & [Troubleshooting](docs/TROUBLESHOOTING.md)
- [Privacy Policy](PRIVACY.md) · [Security Policy](SECURITY.md) · [Security Threat Model](docs/SECURITY_THREAT_MODEL.md)
- [Release & Signing Guide](docs/RELEASE_AND_SIGNING.md) · [QA Compatibility Matrix](docs/QA_MATRIX.md) · [Known Limitations](docs/KNOWN_LIMITATIONS.md)
- [Architecture](docs/ARCHITECTURE.md) · [Development Log](docs/DEVELOPMENT_LOG.md) · [Benchmarks](docs/BENCHMARKS.md) · [Testing Report](docs/TESTING_REPORT.md)
- [License (MIT)](LICENSE) · [Contributing](CONTRIBUTING.md) · [Third-Party Notices](THIRD_PARTY_NOTICES.md)
