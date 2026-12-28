# Mew Browser — Known Limitations & Trade-offs

1. **WebView2 Engine Baseline vs WebKit**:
   Mew uses the system Microsoft Edge WebView2 Runtime (Chromium multi-process architecture). Once active web pages load, Chromium spawns a Browser process, GPU process, Network/Audio utility processes, and per-site Renderer processes (`1,128.5 MB` aggregate Private Commit across 5 live sites vs `93.4 MB` on 1 blank tab with `0` WebView2 processes). Mew minimizes this overhead by deferring WebView2 creation until navigation, sharing one `CoreWebView2Environment`, and suspending/discarding background tabs—keeping 1-blank-tab consumption **75.3% lower** than Microsoft Edge (`93.4 MB` vs `378.4 MB`).

2. **`TrySuspendAsync()` Memory Reclamation Limits**:
   `CoreWebView2.TrySuspendAsync()` paired with Windows EcoQoS (`ProcessPowerThrottling`) lowers **Aggregate Working Set by 35.2%** across 8 of 10 suspended tabs (`2,380.5 MB -> 1,542.6 MB`) while Chromium retains committed private virtual pages in memory until discarded. Closing/discarding background `WebView2` instances recovers committed pages down to **719.5 MB Priv / 909.2 MB WS** (`v1.2.0`, compared with Edge's **1,134.7 MB Priv / 1,722.2 MB WS** after closing 9 of 10 tabs).

3. **Ad & Tracker Filter Compatibility (Not Full uBlock Origin Parity)**:
   `EasyListParser` and `FilterEngine` support domain-anchored rules (`||domain^`), `$domain=inc|~ex` scopes, `$third-party` modifiers, resource-type filters, exception rules, hosts lists, and safe static cosmetic CSS selectors. Procedural cosmetic selectors (`:has()`, `:xpath()`), dynamic scriptlet injections (`+js(...)`), and CSP rewriting remain intentionally excluded. Remote filter-list downloads enforce HTTPS and a 10 MB payload limit.

4. **WinUI 3 `WebView2` Wrapper Limitations**:
   WinUI 3's `Microsoft.UI.Xaml.Controls.WebView2` does not publicly expose `CoreWebView2Controller.ZoomFactor` or `AcceleratorKeyPressed`. Mew disables built-in WebView2 browser accelerator interception (`AreBrowserAcceleratorKeysEnabled = false`) and routes shortcuts through `ShortcutRegistry` via `WebView2.PreviewKeyDown` + `RootGrid_PreviewKeyDown`, preserving native text-editing shortcuts while handling `Ctrl++`/`Ctrl+-`/`Ctrl+0` zoom steps uniformly.

5. **Private Browsing Process Architecture**:
   Private Windows (`Ctrl+Shift+N`) run in isolated `TabManager`/`WorkspaceManager` contexts with `CoreWebView2ControllerOptions.IsInPrivateModeEnabled = true`, unique per-window `ProfileName`, zero SQLite/disk favicon writes, in-flight private download cancellation on close, and bounded synchronous `ClearBrowsingDataAsync(AllProfile)` + `Profile.Delete()` cleanup (`1.5 s` timeout) inside `AppWindow.Closing`.

6. **Packaging, Signing & Windows Distribution**:
   Mew targets **Windows x64/ARM64**: `MewBrowserSetup-Standalone-win-x64.exe` (**44.57 MB**, recommended — bundles `.NET 10` + `Windows App Runtime`), `MewBrowserSetup-win-x64.exe` (**8.59 MB**), and `MewBrowser-win-x64.msix` (**11.25 MB**). Binaries, installers, and `.msix` are unsigned and require a trusted Authenticode certificate before removing Windows SmartScreen warnings or sideloading MSIX without Developer Mode.

7. **Display Scaling & Hardware Test Coverage**:
   `PerMonitorV2` DPI awareness, `WM_GETMINMAXINFO` DPI minimum track clamping (`520x400` DIPs), Win32 `EnumDisplayMonitors` multi-monitor recovery, and `XamlRoot.Changed` titlebar passthrough scaling are implemented, and live execution was verified on a single `1920x1200` (`96 DPI` / 100%) `x64` monitor plus logical responsive window sizes matching `125%`, `150%`, and `200%` widths (`1536x960`, `1280x800`, `960x600`). Live interactive testing under physical `125%`/`150%`/`200%` OS display scale configurations and `ARM64` hardware has not been run in this environment.
