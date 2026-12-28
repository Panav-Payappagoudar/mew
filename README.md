# Mew Browser

A lightweight, native Windows web browser built with C#, .NET 10, WinUI 3, Microsoft Edge WebView2, and SQLite.

Inspired by the restrained minimalism and resource discipline of Search Browser on macOS, Mew pairs an uncluttered vertical-tab Windows shell with lazy WebView2 instantiation, automatic background suspension, memory-aware tab reclamation, built-in tracker blocking, Split View, Spaces, and distraction-free Reader Mode.

## Features

- **Native WinUI 3 Shell**: Custom borderless title bar (`ExtendsContentIntoTitleBar` + DPI-scaled `InputNonClientPointerSource` passthrough regions), Deep Charcoal Dark theme (default) and Light / System theme support (`Ctrl+,`).
- **Collapsible Vertical Tabs**: Compact favicon-only (`54px`) and expanded (`238px`) sidebar modes (`Ctrl+B`), drag-and-drop tab reordering, pinning, duplication, tab groups, audio/mute indicators, middle-click close, context menus, and `Ctrl+Shift+T` closed-tab restoration.
- **Resource-Aware Lifecycle**:
  - Blank New Tab renders in native XAML (zero WebView2 processes on idle launch).
  - Restored session tabs remain `Unloaded` until selected.
  - Background tabs transition to `MemoryUsageTargetLevel.Low` and suspend via `CoreWebView2.TrySuspendAsync()`.
  - Excess inactive background tabs are saved (URL, title, scroll Y) and disposed (`Discarded`) to release renderer processes while protecting active, split-view, audio-playing, and form-dirty tabs.
  - Live **Performance & Memory Inspector** distinguishing Host App memory vs WebView2 Browser, Renderer, GPU, and Utility processes.
- **Productivity**:
  - Two-pane **Split View** (horizontal & vertical layouts, pointer-dragged adjustable divider, independent navigation, `Ctrl+\`).
  - **Spaces** (isolated workspaces per task with independent tabs, pinned tabs, and session state).
  - **Reader Mode** (`Ctrl+Alt+R`) with structured article extraction, sanitized HTML rendering, adjustable font size, and light/dark reader backgrounds.
  - **Omnibox Suggestions** combining open tabs, bookmarks, history, and configurable search engines (Google default, DuckDuckGo, Bing, Brave, Startpage, Kagi, Custom) with automatic HTTPS upgrade.
  - **Bookmarks** (`Ctrl+D` / `Ctrl+Shift+O`), **History** (`Ctrl+H`), **Downloads** (`Ctrl+J`), **Find in Page** (`Ctrl+F` via `CoreWebView2.Find`), and **Crash Recovery**.
- **Privacy & Blocking**:
  - Network-layer **Ad & Tracker Blocking** via targeted `WebResourceRequested` interception, EasyList/hosts filter parsing, per-site allowlist, and HTTPS list updates.
  - **Private Windows** (`Ctrl+Shift+N`) using `CoreWebView2ControllerOptions.IsInPrivateModeEnabled = true`, isolated in-memory tab/space state, and profile cleanup on close.
  - Tracking Prevention (`None` / `Basic` / `Balanced` / `Strict`), Cookie inspection/deletion, persisted Website Permissions (`PermissionRequested`), and Clear Browsing Data (`Ctrl+Shift+Delete`).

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

# Build Windows Installer (Lightweight 8.54 MB -> artifacts\installer\MewBrowserSetup-win-x64.exe)
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser.iss

# Build Zero-Prerequisite Standalone Installer (bundles .NET 10 + Windows App Runtime)
dotnet publish Browser\Browser.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o artifacts\publish\standalone-win-x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\MewBrowser-Standalone.iss

# Build MSIX package (artifacts\installer\MewBrowser-win-x64.msix)
.\installer\Build-Msix.ps1
```

## GitHub Releases

Pushing a version tag (e.g., `git tag v1.0.0 && git push origin v1.0.0`) or triggering the `Release Mew Browser` GitHub Actions workflow builds and attaches `MewBrowserSetup-win-x64.exe`, `MewBrowserSetup-Standalone-win-x64.exe`, and `MewBrowser-win-x64.msix` directly to GitHub Releases.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+T` | New Tab |
| `Ctrl+W` | Close Active Tab |
| `Ctrl+Shift+T` | Reopen Closed Tab |
| `Ctrl+Shift+D` | Duplicate Tab |
| `Ctrl+Shift+N` | New Private Window |
| `Ctrl+B` | Toggle Compact / Expanded Sidebar |
| `Ctrl+L` / `Alt+D` | Focus Address Bar |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / Previous Tab |
| `Ctrl+1..9` | Jump to Tab 1–8 / Last Tab |
| `Ctrl+\` | Toggle Split View |
| `Ctrl+Alt+R` | Toggle Reader Mode |
| `Ctrl+F` | Find in Page |
| `Ctrl+D` | Bookmark / Unbookmark Page |
| `Ctrl+Shift+O` / `Ctrl+H` / `Ctrl+J` | Bookmarks / History / Downloads |
| `Ctrl+Shift+Delete` | Privacy & Clear Browsing Data |
| `Ctrl+,` | Settings |
| `Alt+Left` / `Alt+Right` | Back / Forward |
| `F5` / `Ctrl+R` | Reload |
| `F11` | Toggle Full Screen |
| `Ctrl++` / `Ctrl+-` / `Ctrl+0` | Zoom In / Out / Reset |

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Development Log](docs/DEVELOPMENT_LOG.md)
- [Performance Benchmarks](docs/BENCHMARKS.md)
- [Testing Report](docs/TESTING_REPORT.md)
- [Known Limitations](docs/KNOWN_LIMITATIONS.md)
