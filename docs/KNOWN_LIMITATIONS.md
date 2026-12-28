# Mew Browser — Known Limitations & Trade-offs

1. **WebView2 Engine Baseline vs WebKit**:
   Mew uses the system Microsoft Edge WebView2 Runtime (Chromium multi-process architecture). Once the first web page loads, Chromium spawns a Browser process, GPU process, Network/Audio utility processes, and per-site Renderer processes (~161 MB WebView2 private commit for a single page). Mew minimizes this by deferring WebView2 creation until navigation, sharing one `CoreWebView2Environment`, and suspending/discarding background tabs—but cannot achieve single-process WebKit idle footprint while rendering active Chromium tabs.

2. **`TrySuspendAsync()` Memory Reclamation Limits**:
   As observed in empirical benchmarks, `CoreWebView2.TrySuspendAsync()` lowers Working Set aggressively (-43.1%) and halts script CPU usage, but Chromium retains committed renderer pages in virtual memory until discarded. Mew complements suspension with LRU `WebView2` disposal (`DiscardAndRelease`) for deep reclamation while preserving URL, title, and scroll position.

3. **Ad & Tracker Filter Compatibility (Not Full uBlock Origin Parity)**:
   `EasyListParser` and `FilterEngine` support domain-anchored rules (`||domain^`), `$third-party` modifiers, resource-type filters (`$script`, `$image`, `$xhr`, `$ping`, `$media`), exception rules (`@@||domain^`), and hosts lists via `CoreWebView2.WebResourceRequested`. Cosmetic CSS hiding rules (`##`), procedural filters, and scriptlet injections (`+js(...)`) are intentionally skipped rather than claiming partial uBlock Origin compatibility.

4. **WinUI 3 `WebView2` Wrapper Limitations**:
   WinUI 3's `Microsoft.UI.Xaml.Controls.WebView2` does not publicly expose `CoreWebView2Controller.ZoomFactor`. Mew supports native `Ctrl++`/`Ctrl+-`/pinch zoom via `CoreWebView2Settings.IsZoomControlEnabled = true`, and implements toolbar/menu zoom steps (`50%–250%`) via `document.documentElement.style.zoom` synced on navigation completion.

5. **Private Browsing Process Architecture**:
   Private Windows (`Ctrl+Shift+N`) run in isolated `TabManager`/`WorkspaceManager` contexts with `CoreWebView2ControllerOptions.IsInPrivateModeEnabled = true`, unique per-window `ProfileName`, zero SQLite history/session/download writes, and explicit `ClearBrowsingDataAsync(AllProfile)` + `Profile.Delete()` on close. Because they share the single `CoreWebView2Environment` to avoid duplicating Chromium browser/GPU processes, disk artifacts inside WebView2's InPrivate profile are cleared on clean window close rather than spawning a separate OS user-data directory.

6. **Framework-Dependent Distribution & MSIX Signing**:
   To keep the Windows installer under 10 MB (**8.54 MB** for `MewBrowserSetup-win-x64.exe`), the installer targets machines with `.NET 10 Desktop Runtime`, `Windows App Runtime 2.7.2`, and `WebView2 Runtime` installed. `MewBrowser-win-x64.msix` is generated unsigned by `makeappx.exe` and requires a trusted code-signing certificate (`signtool.exe`) before direct MSIX sideloading on another PC.

7. **Display Scaling Test Coverage**:
   Per-monitor DPI scaling (`PerMonitorV2` in `app.manifest` and dynamic `XamlRoot.RasterizationScale` recalculation for titlebar passthrough regions) is implemented, and live execution was verified on a `96 DPI` (100% scale) display; interactive verification at `125%` / `150%` / `200%` OS scale settings should be performed on multi-DPI test rigs.
