# Mew Browser (`v1.4.2`) — Public QA & Compatibility Matrix

This matrix explicitly separates verified automated results from manual, physical-hardware, and external-account checks. No unexecuted check is marked passed.

## 1. Automated Verification (Executed on `v1.4.x` Post-Remediation Build)

| Suite / Check | Scope | Result (`2026-12-29`) |
|---|---|---|
| `dotnet build Browser.sln -c Release -p:Platform=x64` | Full solution (`net10.0-windows10.0.19041.0`) | **PASSED** (`0 Warning(s), 0 Error(s)`) |
| `dotnet test Tests\Browser.Tests\Browser.Tests.csproj` | 84 xUnit tests (core, SQLite `v4` & `v3->v4` migration rollback & backup-failure abort without quarantine, QuickPins/FaviconDiscovery/WindowClosePolicy/custom Shortcuts, M1 `LogSanitizer`, M4 real `WinVerifyTrust` Authenticode + mandatory pin fail-closed + ECDSA manifest sig + TOCTOU write-lock-during-launch + ACL staging + channel/tag/MSIX isolation, M5 `SiteZoomStore` propagation + batched WebKit-timestamp Chrome importer) | **PASSED** (`84/84`, `0` skipped) |
| `dotnet list package --vulnerable --include-transitive` | Direct & transitive NuGet packages | **PASSED** (`0` vulnerable packages) |
| `MewBrowser.exe --m1-security=...` | Live multi-window Settings propagation, zero leak over 5 setting cycles, redacted normal+private logs, private permission isolation & close cleanup, `AreHostObjectsAllowed=false`, cross-origin `<iframe>` web-message rejection | **PASSED** (`M1_EXIT=0`, `8/8` checks `true`) |
| `MewBrowser.exe --stage1-stability=...` | Schema `v3`, 6-window EventHandler churn (`1->1`), renderer crash + reload recovery, Reader toggle cleanup, mid-nav tab close | **PASSED** (`STAGE1_EXIT=0`) |
| `MewBrowser.exe --stage2-oauth-window=...` | Unsolicited popup banner, trusted OAuth popup + `window.opener` `postMessage` + `window.close()`, shared normal SSO cookie, private isolation, cross-window tab transfer, `WebAuthn`, GitHub/Google/Microsoft login page loads | **PASSED** (`STAGE2_EXIT=0`, `14/14` `true`) |
| `MewBrowser.exe --stage3-library-session=...` | Schema `v3`, Bookmarks Bar + HTML round-trip, bookmark dedup, normal vs private history + range clear, closed-tab restore across restart, real HTTP download Pause/Resume/Complete/Cancel/Duplicate/Private isolation | **PASSED** (`STAGE3_EXIT=0`, `13/13` `true`) |
| `MewBrowser.exe --stage4-security-privacy=...` | Live HTTPS TLS inspection (`"YE2 (TLS 1.3)"`), untrusted self-signed & expired cert default fail-closed block (`CertificateIsInvalid`), HTTP warning glyph, `http->file://` block vs explicit `file://` allow, single-cookie delete, origin storage clear, notification deny/revoke, private zero persistence | **PASSED** (`STAGE4_EXIT=0`) |
| `MewBrowser.exe --verify-master-ui=...` & `--verify-master-ui-restart=...` | Manual Quick Pins CRUD/favicons/fallback + SQLite restart persistence, Sidebar modes (`AlwaysExpanded`/`AlwaysCollapsed`/`ExpandOnHover`) + focus guard, Toolbar controls/Homepage, `Ctrl+W`/`Ctrl+Shift+T`/`Ctrl+Tab`/`Ctrl+L`/editable shortcuts, narrow/DPI dialog bounds, WebView2 unpacked MV3 extension install/enable/disable/restart-persistence/remove | **PASSED** (`EXIT=0`) |
| `MewBrowser.exe --stage6-polish=...` | Default zoom, `view-source:` (`Ctrl+U`), DevTools (`F12`), `GoHome` (`Alt+Home`), Mute badge sync, `Esc` stop load, multi-window close W1->W2 retention & closed-tab restore | **PASSED** (`STAGE6_EXIT=0`, `7/7` `true`) |
| `MewBrowser.exe --ux-audit=...` | Multi-window, sizing/fullscreen/shortcuts/theme/tab churn/Spaces/SplitView/menus, 4-tab live web memory + churn recovery | **PASSED** (`UX_EXIT=0`) |
| Packaging (`ISCC` + `generate-cyclonedx-sbom.ps1`) | Compiled `MewBrowserSetup-win-x64.exe` (with `.NET 10` + `WindowsAppRuntime 2.7.2` Appx `Packages` checks) & `MewBrowserSetup-Standalone-win-x64.exe`; generated CycloneDX 1.5 shipping SBOM (`27` components including resolved `e_sqlite3` + `WebView2Loader.dll`, `0` test deps) | **PASSED** |

---

## 2. Manual Desktop & Physical Hardware Matrix

| Check | Category | Environment Needed | Status |
|---|---|---|---|
| Clean install + upgrade (`v1.4.1` -> `v1.4.2`) + profile retention | Manual Desktop | Clean Windows 10 (19041+) & Windows 11 VMs | **NOT RUN HERE** |
| Uninstaller interactive prompt (`Keep profile? Yes/No`) | Manual Desktop | Clean Windows VM | **NOT RUN HERE** |
| End-to-end in-app updater download + launch against live GitHub `v1.4.x` release | Manual Desktop | Installed `v1.4.2` + newer tag on GitHub | **NOT RUN HERE** |
| Signed Authenticode + SmartScreen + non-Dev-Mode MSIX install | Manual + External Cert | Provisioned Authenticode cert (`docs/RELEASE_AND_SIGNING.md`) | **BLOCKED ON EXTERNAL CERT** |
| Interactive Print (`Ctrl+P`), Save As (`Ctrl+S`), File upload picker, Explorer file Drag-Drop | Manual Desktop | Interactive desktop session | **NOT RUN HERE** |
| Interactive 3-crash Startup Recovery modal (`Safe Mode` / `Reset Session Tabs`) | Manual Desktop | Local crash simulation | **NOT RUN HERE** |
| Physical Display Scaling (`125%`, `150%`, `200%`) & Multi-Monitor window drag | Physical Hardware | Multi-monitor / high-DPI laptop | **NOT RUN HERE** (`Automation ran at 96 DPI / 100%`) |
| Long-running `20–30` tab session + Windows Sleep/Resume + low-RAM test | Manual Stress | Extended desktop dogfooding (2–4 weeks) | **NOT RUN HERE** |
| Full signed-in workflows (Gmail, Docs, Drive uploads, Figma, Discord WebRTC calls, M365) | External Account Required | Personal authenticated user accounts | **NOT RUN HERE** |
| Windows on ARM64 build & runtime test | Physical ARM64 Hardware | Snapdragon / ARM64 Windows 11 PC | **NOT SUPPORTED IN v1.4.2** |
