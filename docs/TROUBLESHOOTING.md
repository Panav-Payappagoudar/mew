# Troubleshooting Mew Browser

## Windows Protected Your PC (SmartScreen Warning)
Until Authenticode code signing certificates are provisioned in CI (`docs/RELEASE_AND_SIGNING.md`), Windows Defender SmartScreen may display an "Unknown publisher" prompt on first launch. Verify the download SHA-256 checksum against `SHA256SUMS.txt` on the official GitHub Release before proceeding (`More info` → `Run anyway`).

## Lightweight Installer Asks for .NET 10 / Windows App Runtime
If you installed `MewBrowserSetup-win-x64.exe` (~8.7 MB) without `.NET 10 Desktop Runtime` or `Windows App Runtime 2.7.2`, download and run **`MewBrowserSetup-Standalone-win-x64.exe`** (~44.6 MB) instead. The installer automatically cleans up mismatched runtime files cleanly.

## WebView2 Runtime Missing or Fails to Start
Mew requires Microsoft Edge WebView2 Runtime (built into Windows 11). On Windows 10, download the Evergreen Standalone Installer from Microsoft (`https://developer.microsoft.com/en-us/microsoft-edge/webview2/`) and relaunch Mew.

## Repeated Startup Crashes / Stuck Tabs
If Mew closes unexpectedly during startup 3 times in a row, it opens the **Mew Startup Recovery** prompt automatically:
- **Safe Mode (Start Clean)**: Starts cleanly on a blank Start Page and disables the ad-blocker temporarily without modifying bookmarks or history.
- **Reset Session Tabs**: Creates a database backup (`%LOCALAPPDATA%\MewBrowser\mew.db.bak.recovery.<timestamp>`) and clears stuck `session_tabs` while keeping bookmarks, history, permissions, and downloads intact.

## Site Layout Broken or Login Popup Blocked
- **Site Shield**: Click the lock/shield icon in the address bar and toggle **Allow ads/trackers on this site** if strict tracker blocking breaks an embedded script.
- **Pop-up Banner**: Look for the blocked pop-up bar below the address bar and click **Open once** or **Always allow** for legitimate OAuth/SSO pop-ups.

## Diagnostic Logs Location
Logs live in `%LOCALAPPDATA%\MewBrowser\Logs\` (`mew.log`, `mew.previous.log`, `crash.log`). URLs, query tokens, and private browsing details are scrubbed automatically before writing to disk.
