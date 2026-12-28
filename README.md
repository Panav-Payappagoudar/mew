# Mew Browser

A lightweight, native Windows web browser built with C#, .NET 10, WinUI 3, Microsoft Edge WebView2, and SQLite.

Inspired by the restrained minimalism and resource discipline of Search Browser on macOS, Mew pairs an uncluttered vertical-tab Windows shell with lazy WebView2 instantiation, automatic background suspension + EcoQoS power throttling, memory-aware tab reclamation, built-in tracker blocking, Split View, Spaces, Command Palette, and distraction-free Reader Mode.

## Features

- **Native WinUI 3 Shell**: Custom borderless Windows 11 title bar (`TitleBarHeightOption.Tall`, `ExtendsContentIntoTitleBar`, DPI-scaled passthrough regions), multi-monitor window placement persistence & off-screen recovery, DPI-scaled minimum dimensions, Deep Charcoal Dark theme (default) and Light / System theme support (`Ctrl+,`), and Chromium/Edge-standard keyboard shortcuts via `ShortcutRegistry`.
- **Command Palette (`Ctrl+Shift+P`, configurable)**: Instant modal launcher to jump across open tabs and Spaces, search bookmarks and history, or run browser actions without conflicting with `Ctrl+K` address bar search.
- **Collapsible Vertical Tabs & Tab Groups**: Compact favicon-only (`54px`) and expanded (`238px`) sidebar modes (`Ctrl+B`), collapsible Tab Group headers (click to collapse/expand, right-click to rename/ungroup/close), drag-and-drop reordering, pinning, duplication, disk-cached PNG favicons for unloaded tabs, inline download progress indicator, and `Ctrl+Shift+T` closed-tab restoration.
- **Resource-Aware Lifecycle**:
  - Blank New Tab renders in native XAML with **Quick Pins** from bookmarks & top history (zero WebView2 processes on idle launch).
  - Restored session tabs remain `Unloaded` until selected.
  - Background tabs transition to `MemoryUsageTargetLevel.Low`, suspend via `CoreWebView2.TrySuspendAsync()`, and enable Windows EcoQoS (`ProcessPowerThrottling`) on non-shared suspended renderer processes.
  - Excess inactive background tabs are saved (URL, title, scroll Y) and disposed (`Discarded`) while protecting active, split-view, audio-playing, and form-dirty tabs.
  - Live **Performance & Memory Inspector** attributing each WebView2 Renderer process back to its open tabs (`AssociatedFrameInfos`).
- **Productivity**:
  - Two-pane **Split View** (horizontal & vertical layouts, clear active-pane focus indicator, pointer-dragged adjustable divider, `Ctrl+\`).
  - **Spaces** (isolated workspaces per task with independent tabs, pinned tabs, and session state).
  - **Reader Mode** (`Ctrl+Alt+R`) with structured article extraction, sanitized HTML rendering, adjustable font size, and light/dark reader backgrounds.
  - **Omnibox Suggestions** combining open tabs, bookmarks, history, and configurable search engines (Google default, DuckDuckGo, Bing, Brave, Startpage, Kagi, Custom) with automatic HTTPS upgrade.
  - **Bookmarks** (`Ctrl+D` / `Ctrl+Shift+O`), **History** (`Ctrl+H`), **Downloads** (`Ctrl+J`), **Find in Page** (`Ctrl+F` via `CoreWebView2.Find`), **Check for Updates** in Settings, and **Crash Recovery**.
- **Privacy & Blocking**:
  - Network-layer **Ad & Tracker Blocking** via targeted `WebResourceRequested` interception supporting `$domain=` include/exclude scopes, `$third-party`, resource modifiers, and per-site safe cosmetic CSS element hiding (`##` / `domain##`).
  - **Inline Site Shield Flyout** in the address bar showing TLS status, blocked request count, saved site permissions, and 1-click allowlist toggle.
  - **Private Windows** (`Ctrl+Shift+N`) using `CoreWebView2ControllerOptions.IsInPrivateModeEnabled = true`, isolated in-memory tab/space state, and profile cleanup on close.
  - Tracking Prevention (`None` / `Basic` / `Balanced` / `Strict`), Cookie inspection/deletion, persisted Website Permissions (`PermissionRequested`), and Clear Browsing Data (`Ctrl+Shift+Delete`).
- **Windows Integration**: Per-user (`HKCU`) Default Browser registration for `http`, `https`, `.html`, and `.htm` plus direct CLI URL/file opening on launch.

## Prerequisites

- Windows 10 (build 19041+) or Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (verified with `10.0.405`)
- Microsoft Edge WebView2 Runtime (verified with `159.0.4402.78`)
- Windows App Runtime 2.x (`2.7.2` or compatible, included/bootstrapped via `Microsoft.WindowsAppSDK.Runtime`)
- Optional for packaging: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`) and Windows 10 SDK (`makeappx.exe`)

## Build, Test, and Run

```powershell
# Restore and build solution (Debug or Release)
dotnet build Browser.sln -c Release -p:Platform=x64

# Run unit tests
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64

# Publish framework-dependent Win64 binary
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained false -p:Platform=x64 -o artifacts\publish\win-x64

# Build Lightweight Windows Installer (8.65 MB -> artifacts\installer\MewBrowserSetup-win-x64.exe; requires .NET 10 + Windows App Runtime 2.7.2)
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser.iss

# Build Zero-Prerequisite Standalone Installer (44.64 MB -> Recommended for most PCs; bundles .NET 10 + Windows App Runtime)
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o artifacts\publish\standalone-win-x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser-Standalone.iss

# Build MSIX package (11.33 MB -> artifacts\installer\MewBrowser-win-x64.msix)
.\installer\Build-Msix.ps1
```

## Development Roadmap

| Stage | Scope | Status |
|---|---|---|
| Stage 1 | Architecture validation, SQLite migrations & crash/leak stability | Completed |
| Stage 2 | OAuth popups, `window.opener`, multi-window auth, cross-window tabs | Completed |
| Stage 3 | Session restore, closed tabs across restarts, bookmarks, history, downloads | Completed |
| Stage 4 | TLS certificate inspection, site permissions, cookies, private isolation | Completed |
| Stage 5 | Password Manager & Credential Vault ([Security Design](docs/PASSWORD_SECURITY_DESIGN.md)) | **Deferred** |
| Stage 6 | Daily-driver polish: Chromium UX/shortcuts, DevTools, multi-window sessions & regression | Completed |

## GitHub Releases

Pushing a version tag (e.g., `git tag v1.3.0 && git push origin v1.3.0`) or triggering the `Release Mew Browser` GitHub Actions workflow builds and attaches `MewBrowserSetup-Standalone-win-x64.exe` (recommended), `MewBrowserSetup-win-x64.exe`, and `MewBrowser-win-x64.msix` directly to GitHub Releases.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` | New Tab / Close Active Tab |
| `Ctrl+Shift+T` / `Ctrl+Shift+D` | Reopen Closed Tab / Duplicate Tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / Previous Tab |
| `Ctrl+1..8` / `Ctrl+9` | Jump to Tab 1–8 / Last Tab |
| `Ctrl+L` / `Alt+D` | Focus Address Bar |
| `Ctrl+K` / `Ctrl+E` | Focus Address Bar Search (`? `) |
| `Ctrl+Shift+P` *(configurable)* | Open Command Palette |
| `Ctrl+N` / `Ctrl+Shift+N` / `Ctrl+Shift+W` | New Window / New Private Window / Close Window |
| `Ctrl+R` / `F5` · `Ctrl+Shift+R` / `Ctrl+F5` | Reload / Hard Reload |
| `Alt+Left` / `Alt+Right` / `Alt+Home` | Back / Forward / Go Home |
| `F12` / `Ctrl+Shift+I` · `Ctrl+U` | Developer Tools / View Page Source |
| `Ctrl+F` (`F3` / `Shift+F3`) | Find in Page / Next / Previous |
| `Ctrl+D` / `Ctrl+Shift+O` / `Ctrl+Shift+B` | Bookmark Page / Open Bookmarks / Toggle Bookmarks Bar |
| `Ctrl+H` / `Ctrl+J` | History / Downloads |
| `Ctrl+P` / `Ctrl+S` / `Ctrl+O` | Print / Save Page As / Open Local File |
| `Ctrl+Shift+Delete` | Privacy & Clear Browsing Data |
| `Ctrl+B` | Toggle Compact / Expanded Sidebar |
| `Ctrl+\` / `Ctrl+Alt+R` | Toggle Split View / Reader Mode |
| `Ctrl+,` | Settings |
| `F11` | Toggle Full Screen |
| `Ctrl++` / `Ctrl+-` / `Ctrl+0` | Zoom In / Out / Reset |

## Documentation

- [UX Overhaul Report (v1.2.0)](docs/UX_OVERHAUL_REPORT.md)
- [UX Audit Findings (v1.2.0)](docs/UX_OVERHAUL_AUDIT.md)
- [Hardening Audit Report (v1.1.2)](docs/HARDENING_AUDIT_REPORT.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Development Log](docs/DEVELOPMENT_LOG.md)
- [Performance Benchmarks](docs/BENCHMARKS.md)
- [Testing Report](docs/TESTING_REPORT.md)
- [Known Limitations](docs/KNOWN_LIMITATIONS.md)
