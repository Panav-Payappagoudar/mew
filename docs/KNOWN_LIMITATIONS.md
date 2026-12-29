# Mew Browser — Known Limitations & Trade-offs

1. **WebView2 Engine Baseline vs WebKit**:
   Mew uses the system Microsoft Edge WebView2 Runtime (Chromium multi-process architecture). Once active web pages load, Chromium spawns a Browser process, GPU process, Network/Audio utility processes, and per-site Renderer processes. Mew minimizes idle footprint by deferring WebView2 instantiation until navigation, sharing one `CoreWebView2Environment`, and suspending/discarding inactive background tabs (`1,223 ms` cold startup activation and `0.14%` idle tree CPU on `v1.4.0`).

2. **`TrySuspendAsync()` Memory Reclamation Limits**:
   `CoreWebView2.TrySuspendAsync()` paired with Windows EcoQoS (`ProcessPowerThrottling`) reduces working set on idle suspended tabs while Chromium retains committed virtual pages until discarded. Closing or discarding background `WebView2` instances recovers committed renderer memory cleanly.

3. **Ad & Tracker Filter Compatibility (Not Full uBlock Origin Parity)**:
   `EasyListParser` and `FilterEngine` support domain-anchored rules (`||domain^`), `$domain=inc|~ex` scopes, `$third-party` modifiers, resource-type filters, exception rules, hosts lists, and safe static cosmetic CSS selectors. Procedural cosmetic selectors (`:has()`, `:xpath()`), scriptlet injections (`+js(...)`), and CSP rewriting remain excluded. Remote filter-list updates enforce HTTPS and a 10 MB limit.

4. **WinUI 3 `WebView2` Wrapper & Per-Site Zoom**:
   WinUI 3's `Microsoft.UI.Xaml.Controls.WebView2` does not expose `CoreWebView2Controller.ZoomFactor` or `AcceleratorKeyPressed`. Mew routes shortcuts via `ShortcutRegistry`, preserves native web editing shortcuts, and stores per-origin zoom factors in SQLite (`v3` `site_zoom`) applied via `document.documentElement.style.zoom` (`0.5`–`2.5`). Because CSS `zoom` operates at the document layer rather than Chromium's native device-pixel zoom API, occasional fixed-overlay or canvas websites may render slightly differently than Edge's native zoom.

5. **Private Browsing Process & Permission Isolation**:
   Private Windows (`Ctrl+Shift+N`) run with `IsInPrivateModeEnabled = true`, unique per-window profiles deleted on close (`ClearBrowsingDataAsync(AllProfile)` + `Profile.Delete()`), zero disk history/bookmarks/downloads/favicons, session-only in-memory permissions (never inheriting normal-mode `Allow` grants), and log redaction via `LogSanitizer`. An abrupt power loss or forced process kill before `AppWindow.Closing` completes can leave Chromium temporary files in `%LOCALAPPDATA%\MewBrowser\WebView2` until cleaned.

6. **Packaging, Signing & Update Verification (`v1.4.x`)**:
   Mew targets **Windows 10 Build `19041+` / Windows 11 (`x64`)**: `MewBrowserSetup-Standalone-win-x64.exe` (`44.65 MiB` in `v1.4.0` CI, recommended), `MewBrowserSetup-win-x64.exe` (`8.71 MiB` Lightweight setup checking both `.NET 10` and `Windows App Runtime 2.7.2`), and `MewBrowser-win-x64.msix` (`11.42 MiB`), alongside `SHA256SUMS.txt`, `update-manifest.json`, and `sbom-cyclonedx.json`. Current releases are **unsigned** until CI Authenticode secrets and ECDSA manifest signing keys are provisioned ([Release & Signing Guide](RELEASE_AND_SIGNING.md)), so Windows SmartScreen prompts appear on first run and MSIX requires Developer Mode or local trust. Mew's built-in updater enforces ECDSA manifest verification, publisher-pinned `WinVerifyTrust` Authenticode checks, restricted ACL staging under `%LOCALAPPDATA%\MewBrowser\Updates`, pre-launch `FileShare.Read` revalidation, and MSIX exclusion — failing closed to manual GitHub Releases links when signing credentials are not provisioned.

7. **Display Scaling & Hardware Test Coverage**:
   `PerMonitorV2` DPI awareness, `WM_GETMINMAXINFO` DPI track clamping (`520x400` DIPs), Win32 `EnumDisplayMonitors` off-screen clamp recovery, and `XamlRoot.Changed` titlebar passthrough scaling are implemented and verified at `96 DPI` (`100%`) plus simulated responsive sizes. Physical `125%`/`150%`/`200%` OS scaling, physical multi-monitor drag, `ARM64` hardware (not shipped in `v1.4.0`), and long multi-week dogfooding require external/manual hardware testing ([QA Matrix](QA_MATRIX.md)).

8. **Explicitly Deferred / Unsupported Browser Features**:
   - **Custom Password Manager**: Deferred (`docs/PASSWORD_SECURITY_DESIGN.md` preserved as future design).
   - **Chrome Web Store Extensions**: Not supported on stock WebView2.
   - **Cross-Device Account Sync**: Not implemented (local-first SQLite profile).
   - **Built-In Page Translation**: Chromium `TranslateUI` is disabled (`--disable-features=TranslateUI`).
