# Mew Browser — Known Limitations & Trade-offs

1. **WebView2 Engine Baseline vs WebKit**:
   Mew uses the system Microsoft Edge WebView2 Runtime (Chromium multi-process architecture). Once the first web page loads, Chromium spawns a Browser process, GPU process, Network/Audio utility processes, and per-site Renderer processes (~161.6 MB WebView2 private commit for a single page). Mew minimizes this by deferring WebView2 creation until navigation, sharing one `CoreWebView2Environment`, and suspending/discarding background tabs—but cannot achieve single-process WebKit idle footprint while rendering active Chromium tabs.

2. **`TrySuspendAsync()` Memory Reclamation Limits**:
   As observed in empirical benchmarks, `CoreWebView2.TrySuspendAsync()` paired with Windows EcoQoS lowers Working Set (-36.9%) and stops script execution, while Chromium retains committed renderer pages in virtual memory until discarded. Mew complements suspension with LRU `WebView2` disposal (`DiscardAndRelease`) for deeper reclamation (-59.9% Working Set / -48.7% Private Commit) while preserving URL, title, and scroll position.

3. **Ad & Tracker Filter Compatibility (Not Full uBlock Origin Parity)**:
   `EasyListParser` and `FilterEngine` support domain-anchored rules (`||domain^`), `$domain=inc|~ex` scopes, `$third-party` modifiers, resource-type filters (`$script`, `$image`, `$xhr`, `$ping`, `$media`), exception rules (`@@||domain^`), hosts lists, and safe static cosmetic element-hiding selectors (`##selector` / `domain##selector`) injected via stylesheet on navigation completion. Procedural cosmetic selectors (`:has()`, `:xpath()`), dynamic scriptlet injections (`+js(...)`), and CSP rewriting are intentionally unsupported rather than claiming full uBlock Origin parity.

4. **WinUI 3 `WebView2` Wrapper Limitations**:
   WinUI 3's `Microsoft.UI.Xaml.Controls.WebView2` does not publicly expose `CoreWebView2Controller.ZoomFactor`. Mew supports native `Ctrl++`/`Ctrl+-`/pinch zoom via `CoreWebView2Settings.IsZoomControlEnabled = true`, and implements toolbar/menu zoom steps (`50%–250%`) via `document.documentElement.style.zoom` synced on navigation completion.

5. **Private Browsing Process Architecture**:
   Private Windows (`Ctrl+Shift+N`) run in isolated `TabManager`/`WorkspaceManager` contexts with `CoreWebView2ControllerOptions.IsInPrivateModeEnabled = true`, unique per-window `ProfileName`, zero SQLite/disk favicon writes, and explicit `ClearBrowsingDataAsync(AllProfile)` + `Profile.Delete()` on close. Because they share the single `CoreWebView2Environment` to avoid duplicating Chromium browser/GPU processes, ephemeral WebView2 InPrivate profile state is purged on clean window close rather than spawning a separate OS user-data directory.

6. **Packaging, Signing & Windows Distribution**:
   Mew targets **Windows x64/ARM64** (`.exe` Inno Setup installers and `.msix`; Android `.apk` is not supported by WinUI 3 / WebView2). Two Windows installers are provided: `MewBrowserSetup-Standalone-win-x64.exe` (**44.54 MB**, recommended for most users — bundles `.NET 10` and `Windows App Runtime`, requiring only `WebView2 Runtime`) and `MewBrowserSetup-win-x64.exe` (**8.54 MB**, framework-dependent, requires `.NET 10 Desktop Runtime` + `Windows App Runtime 2.7.2` + `WebView2 Runtime`). `MewBrowser-win-x64.msix` (**11.21 MB**) is generated unsigned by `makeappx.exe` and requires a trusted code-signing certificate (`signtool.exe`) before direct sideloading on another PC without Developer Mode. Both `.exe` installers register per-user (`HKCU`) HTTP/HTTPS/HTML capabilities; Windows 10/11 policy still requires the user to confirm changing the system default browser in Windows Settings.

7. **Display Scaling Test Coverage**:
   Per-monitor DPI scaling (`PerMonitorV2` in `app.manifest` and dynamic `XamlRoot.RasterizationScale` recalculation for titlebar passthrough regions) is implemented, and live execution was verified on a `96 DPI` (100% scale) display; interactive verification at `125%` / `150%` / `200%` OS scale settings should be performed on multi-DPI test rigs.
