# Mew Browser Privacy Policy

Effective Date: December 29, 2026

Mew Browser is a local-first Windows desktop web browser. We do not run telemetry servers, advertising networks, analytics SDKs, or cloud sync backends.

## 1. Data Stored Locally on Your Device

Unless cleared by you, Mew stores browser state locally inside `%LOCALAPPDATA%\MewBrowser\`:
- **SQLite database (`mew.db`)**: Settings, bookmarks, browsing history, download metadata, open Spaces/tab sessions, recently closed tabs, site permissions, per-site zoom preferences, and ad-block configuration/allowlists.
- **Favicon cache (`Favicons\`)**: Cached website icons (PNG) for normal browsing tabs.
- **WebView2 profile (`WebView2\`)**: Cookies, site cache, localStorage/IndexedDB, and Chromium runtime state managed by Microsoft Edge WebView2.
- **Local diagnostic logs (`Logs\mew.log`, `mew.previous.log`, `crash.log`)**: Application lifecycle events, crash stack traces, and error diagnostics up to 4 MB total rotation. Logs automatically redact query strings, authentication tokens, private-window URLs, download filenames, and Windows user profile paths.

You can delete browsing data or clear logs at any time from **Settings / Privacy & Clear Browsing Data** (`Ctrl+Shift+Delete`).

## 2. Private Windows (`Ctrl+Shift+N`)

When you browse in a Private Window:
- WebView2 runs with `IsInPrivateModeEnabled = true` and a unique per-window isolated profile cleaned synchronously (`ClearBrowsingDataAsync(AllProfile)` + `Profile.Delete()`) when the window closes.
- Normal-mode persisted site permissions (`Allow`/`Deny`) are **never** automatically inherited into Private Windows. Any permission decision made in a Private Window stays in memory only until that window closes.
- Private history, bookmarks, downloads, closed tabs, and favicons are **never** written to disk.
- Diagnostic logs redact Private-mode targets cleanly.

**Important Limitation**: Private Browsing keeps your activity off your local PC after closing the Private Window; it does **not** make you anonymous to websites you visit, your ISP, or your network administrator, and an abrupt power loss or forced process termination can leave temporary Chromium files behind until Windows cleans `%LOCALAPPDATA%\MewBrowser\WebView2`.

## 3. Network Requests Initiated by Mew

Mew makes zero background tracking or analytics calls. Outbound requests initiated by the browser shell occur only when:
1. **You navigate or search**: Requests go directly to the destination website or your selected search engine (Google by default, or DuckDuckGo / Bing / Brave / Startpage / Kagi / Custom).
2. **You check for updates or use auto-update**: Mew connects over HTTPS to GitHub (`api.github.com` and `github.com` / `objects.githubusercontent.com`) to read release metadata, verify `SHA256SUMS.txt` / `update-manifest.json`, and download signed/verified updates when consented. GitHub receives your standard HTTPS connection metadata (IP address and `MewBrowser/<version>` User-Agent).
3. **You update Ad/Tracker Filter Lists**: Mew downloads filter lists strictly over HTTPS (capped at 10 MB) from your configured filter source URL.

## 4. Microsoft Edge WebView2 Runtime

Mew embeds the Evergreen Microsoft Edge WebView2 Runtime installed on Windows. Microsoft's WebView2 Runtime governs low-level Chromium engine features (such as Safe Browsing / SmartScreen reputation lookups and runtime updates) under Microsoft's own Windows privacy controls.
