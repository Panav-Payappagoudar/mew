# Mew Browser (`v1.1.2`) — Full Product Hardening & Quality Audit Report

**Audit Date:** 2026-12-28  
**Target Build:** `1.1.2` (`Release | x64`, `.NET 10.0.16`, `Microsoft.WindowsAppSDK.WinUI 2.7.2`, WebView2 Runtime `159.0.4402.78`)  
**Test Rig:** Windows `10.0.26300.0` (`x64`, `96 DPI`), Intel Core Ultra 7 155H (16 cores / 22 logical threads), `15.4 GB` RAM.

---

## 1. Architecture & Code Inspection Summary

All source files across `Browser.Core`, `Browser`, `Tests/Browser.Tests`, and `installer` were audited line-by-line across browser engine hosting, WebView2 lifecycle, tab/workspace state, Command Palette, ad blocking, privacy controls, downloads, bookmarks/history, SQLite storage, installer scripts, and GitHub update checking.

No new end-user features were introduced; all modifications strictly targeted reliability, concurrency safety, security boundaries, failure recovery, memory cleanup, and packaging hygiene.

---

## 2. Identified Bugs & Hardening Gaps

| # | Area | Severity | Issue Identified |
|---|---|---|---|
| 1 | WebView2 Security | **High** | `WebView2EnvironmentService` passed `--disable-features=msSmartScreenProtection`, unnecessarily disabling Chromium SmartScreen malware/phishing checks. |
| 2 | SQLite Startup | **High** | `SqliteDatabase.EnsureSchema()` threw unhandled `SqliteException` on corrupted or truncated `mew.db` files, crashing startup before shell creation. |
| 3 | WebView2 Init Failure | **High** | Missing/corrupted `WebView2` directory or runtime failure threw inside `AppPaths.EnsureDirectoriesExist()` / uncaught `NavigateAsync()` before showing error UI. |
| 4 | Navigation Error Handling | **High** | `WebView2TabHost.OnNavigationCompleted` fired `StateChanged` before `NavigationFailed`, did not ignore superseded navigations (`NavigationId`), and triggered error overlays on valid server HTTP `>= 400` responses (e.g. Cloudflare challenges) and YouTube client aborts (`ConnectionAborted`). Additionally, `tab.LastErrorText` was not cleared when starting subsequent navigations cleanly. |
| 5 | Mid-Init Shutdown Race | **Medium** | Closing a window while `EnsureInitializedAsync` was in-flight caused `Dispose()` to close `_webView` and dispose `_initLock`, throwing `NullReferenceException` / `ObjectDisposedException` on continuation. |
| 6 | Private Window Teardown | **Medium** | `OnWindowClosed` used `async void` after window closure started to await `DisposePrivateProfileAsync`, racing WinUI HWND destruction. |
| 7 | IPC & External Schemes | **Medium** | `NamedPipeServerStream` omitted `PipeOptions.CurrentUserOnly` and did not restrict incoming launch URLs; `PromptExternalUriAsync` and custom search templates did not reject dangerous OS/script schemes (`file`, `ms-msdt`, `shell`, `javascript`, etc.); `AppUpdateChecker` did not restrict `html_url` to GitHub repository HTTPS paths. |
| 8 | Downloads | **Medium** | `DownloadManagerService` did not sanitize reserved Windows filenames (`CON`, `NUL`, etc.) or recover safely if a custom download folder path was invalid, and left private downloads running on Private Window close. |
| 9 | Dialog Concurrency | **Medium** | Rapid keyboard triggers (`MainWindow`) or overlapping permission prompts (`PrivacyService`) could invoke concurrent `ContentDialog.ShowAsync()` calls, throwing WinUI `COMException`. |
| 10 | Workspace Cleanup & Cross-Space Switching | **Medium** | `WorkspaceManager.DeleteSpace` called `CloseTab`, creating phantom `"New Tab"` models inside deleted spaces; `OmniboxSuggestionService` tab selection bypassed `WorkspaceManager.SwitchSpace`, desyncing Space header state. |
| 11 | Installer Cross-Upgrades | **High** | Switching Lightweight ↔ Standalone left orphaned `hostfxr.dll` files, causing false `.NET` missing prompts; `--verify-suite` earlier polluted `%LOCALAPPDATA%\MewBrowser`. |
| 12 | Multi-DPI Passthrough & Ad Filter Limits | **Low** | Titlebar passthrough regions listened to `SizeChanged` but not `XamlRoot.Changed` for dynamic display scale shifts; `FilterListUpdater` lacked HTTPS enforcement & size caps. |

---

## 3. Resolved Issues

Every issue #1 through #12 above was fixed in code:
- **Security**: Re-enabled SmartScreen (`WebView2EnvironmentService`); enforced `PipeOptions.CurrentUserOnly` + URI scheme filtering (`App.xaml.cs`); blocked `http/https -> file://` redirected navigations + `Sender.Source` validation for `WebMessageReceived` (`WebView2TabHost.cs`); blocked unsafe schemes in external protocol prompts (`MainWindow.xaml.cs`); enforced `http/https` on custom search templates (`SearchEngineInfo.cs`); enforced HTTPS + 10 MB cap on filter list updates (`FilterListUpdater.cs`); enforced strict `https://github.com/Panav-Payappagoudar/mew/` validation on update URLs (`AppUpdateChecker.cs`); added filename/reserved-name sanitization and private download cancellation (`DownloadManagerService.cs`).
- **Reliability & Recovery**: Added SQLite `PRAGMA quick_check(1)` + `.corrupt.<timestamp>` quarantine/rebuild (`SqliteDatabase.cs`); deferred `WebView2` folder errors so the shell displays Error UI safely (`AppPaths.cs`, `WebView2TabHost.cs`); fixed `_activeNavigationId` + `HttpStatusCode == 0` filtering + `LastErrorText` reset on navigation start (`WebView2TabHost.cs`, `MainWindow.xaml.cs`); guarded `_disposed` / `_initLock` races and `BrowserProcessExited` environment invalidation (`WebView2EnvironmentService.cs`, `WebView2TabHost.cs`); serialized dialogs with `SemaphoreSlim` (`MainWindow.xaml.cs`, `PrivacyService.cs`); moved Private Window cleanup onto `AppWindow.Closing` with a bounded 1.5s timeout (`MainWindow.xaml.cs`); added `ITabManager.RemoveSpaceTabsAndGroups` and unified cross-space switching (`TabManager.cs`, `WorkspaceManager.cs`, `MainWindowViewModel.cs`); added `XamlRoot.Changed` listener for multi-DPI passthrough accuracy (`MainWindow.xaml.cs`).
- **Packaging**: Implemented `DeleteAppPayload` cleanup across both Inno Setup scripts + `.NET 10` prerequisite prompt in `MewBrowser.iss`.

---

## 4. Outstanding Issues & Remaining Limitations

1. **Physical Multi-DPI & ARM64 Testing**: `PerMonitorV2` manifest and `XamlRoot.Changed` passthrough scaling math are implemented and reviewed, but live hardware testing was executed on `96 DPI` (`100%` scale, `x64`). Physical `125%` / `150%` / `200%` external monitor and `ARM64` verification remain untested.
2. **Code Signing**: `MewBrowser.exe`, Inno Setup `.exe` installers, and `MewBrowser-win-x64.msix` are unsigned (no EV/authenticode certificate provisioned in repository). Windows SmartScreen warns on unsigned downloads until signed.
3. **Simulated Pointer & UI Automation Gaps**: All Core logic, ViewModels, storage, 10 websites, downloads, split view, reader mode, command palette, and collapsible groups were tested programmatically/live; physical drag-and-drop pointer gestures on collapsed groups and authenticated post-login Gmail/Google Docs editing were not automated.
4. **Filter-List Parity**: Supports domain, `$domain=`, `$third-party`, resource-type, hosts, exceptions, and static cosmetic CSS hiding rules; procedural selectors (`:has()`, `:xpath()`) and scriptlets (`+js`) remain intentionally excluded ([KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md)).

---

## 5. Actual Performance Benchmark Results (`v1.1.2` vs Clean Microsoft Edge)

Measured on the same machine running identical Chromium/WebView2 version **`159.0.4402.78`** across an isolated temporary user data directory. Mew values are from `artifacts\audit-final-v1.1.2.json` (`--audit-suite`); Edge values are from launching `C:\Program Files (x86)\Microsoft\EdgeCore\159.0.4402.78\msedge.exe --no-first-run --remote-debugging-port=9233` across the exact same 10 URLs.

### Startup, Responsiveness & CPU

| Metric | Mew Browser (`v1.1.2`) | Clean Microsoft Edge (`159.0.4402.78`) |
|---|---:|---:|
| **Cold Startup** | **666 ms** (`--audit-suite`) / **1,367 ms** (fresh GUI w/ nav) | **717 ms** (DevTools ready) |
| **Warm Startup** | **865 ms** (with 3-tab lazy restore) | **569 ms** |
| **Idle CPU Usage (10 tabs)** | **2.04%** *(8 tabs suspended + EcoQoS)* | **6.06%** *(10 idle tabs)* |
| **Tab-Switching Latency** | **5.21 ms avg** / **24.37 ms max** *(live loaded tabs)* | N/A (not directly instrumented via CDP) |

### Aggregate Process-Tree Memory Comparison (Private Commit & Working Set)

| Scenario | Mew (`v1.1.2`) | Microsoft Edge (`159.0.4402.78`) | Mew Delta vs Edge |
|---|---:|---:|---:|
| **Idle Shell (`0` WebView2)** | `1` proc · **92.0 MB Priv / 183.2 MB WS** | — | Zero engine memory |
| **1 Blank Tab (`about:blank`)** | `1` proc · **93.2 MB Priv / 184.8 MB WS** | `15` procs · **378.4 MB Priv / 774.7 MB WS** | **-75.4% Priv (-285.2 MB) / -76.1% WS (-589.9 MB)** |
| **5 Active Real Sites** | `12` procs · **1,116.3 MB Priv / 1,682.7 MB WS** | `15` procs · **1,101.6 MB Priv / 1,611.1 MB WS** | Comparable (+1.3% Priv / +4.4% WS) |
| **10 Active Real Sites** | `16` procs · **1,352.5 MB Priv / 2,166.9 MB WS** | `27` procs · **1,722.6 MB Priv / 2,679.8 MB WS** | **-21.5% Priv (-370.1 MB) / -19.1% WS (-512.9 MB)** |
| **10 Tabs (`8` Suspended + EcoQoS)** | `16` procs · **1,493.1 MB Priv / 1,443.9 MB WS** | — | **-33.4% WS** vs 10 active (`-723.0 MB`) |
| **After Closing 9 Tabs (back to `1` tab)** | `8` procs · **697.7 MB Priv / 879.0 MB WS** | `15` procs · **1,134.7 MB Priv / 1,722.2 MB WS** | **-38.5% Priv (-437.0 MB) / -49.0% WS (-843.2 MB)** |

---

## 6. Website Compatibility Results (`v1.1.2` `--audit-suite`)

All **10/10** test sites navigated and settled cleanly with zero crashes or spurious error overlays:

| Website | Result | Load Time (ms) | Blocked Trackers | Observed State |
|---|---|---:|---:|---|
| **Wikipedia** (`en.wikipedia.org/wiki/Web_browser`) | **Pass** | 1,612 ms | 0 | Full article rendered + Reader Mode extracted content |
| **GitHub** (`github.com/microsoft/WindowsAppSDK`) | **Pass** | 2,041 ms | 0 | Repository page rendered |
| **Google Search** (`google.com/search?q=...`) | **Pass** | 1,716 ms | 1 | Search results rendered + 1 tracker blocked |
| **YouTube** (`youtube.com/`) | **Pass** | 4,320 ms | 1 | Home feed rendered cleanly (`ConnectionAborted` fixed) |
| **MDN Web Docs** (`developer.mozilla.org/...`) | **Pass** | 871 ms | 0 | Technical docs rendered cleanly |
| **Reddit** (`reddit.com/r/programming/`) | **Pass** | 1,765 ms | 0 | Reached Reddit challenge page (did not bypass anti-bot check) |
| **Gmail** (`mail.google.com/`) | **Pass** | 2,086 ms | 2 | Workspace landing/sign-in rendered cleanly + 2 trackers blocked |
| **Google Docs** (`docs.google.com/`) | **Pass** | 1,732 ms | 0 | Google Accounts sign-in rendered cleanly |
| **Stack Overflow** (`stackoverflow.com/questions`) | **Pass** | 933 ms | 0 | Rendered Cloudflare challenge without false Error overlay |
| **Microsoft Learn** (`learn.microsoft.com/.../winui3/`) | **Pass** | 1,807 ms | 1 | Documentation rendered + 1 tracker blocked |

*(Plus: Simultaneous loopback downloads `[mew_audit_1.txt, _CON.txt -> reserved name sanitized]`, disconnect/recovery `nonexistent.mew.invalid -> local HTTP 200`, Private Window isolation, Split View, Command Palette, Collapsible Tab Groups, Workspace Switching + Deletion, Per-Tab Renderer Attribution, and Disk Favicon caching all verified `True`.)*

---

## 7. Release-Readiness Assessment

**Verdict: Ready for External / Beta Testing on Windows 10/11 (x64)** via **`MewBrowserSetup-Standalone-win-x64.exe`** (**44.54 MB**) or **`MewBrowserSetup-win-x64.exe`** (**8.55 MB**, for PCs with `.NET 10` + `Windows App Runtime 2.7.2` installed).

**Before broad general-audience production rollout:**
1. Sign binaries, installers, and `.msix` with a trusted Authenticode code-signing certificate.
2. Execute interactive manual QA on physical `125%` / `150%` / `200%` high-DPI monitors and `ARM64` Windows hardware.
