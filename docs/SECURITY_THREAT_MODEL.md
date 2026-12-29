# Mew Browser — Security Threat Model

## 1. Assets Protected
1. **Local User Data (`%LOCALAPPDATA%\MewBrowser\`)**: Bookmarks, browsing history, session tabs, site permissions, downloads metadata, and WebView2 cookies/storage.
2. **Private Browsing Sessions**: History, cookies, storage, permissions, and diagnostic logs generated inside `Ctrl+Shift+N` Private Windows.
3. **Host OS & File System**: Preventing malicious websites from executing OS commands, accessing local `file://` resources silently, or running tampered binaries/updates.
4. **Update Supply Chain**: Ensuring downloaded application updates match verified release metadata and have not been altered or truncated.

## 2. Trust Boundaries & Attack Surfaces

| Boundary | Threat | Mitigations Implemented in Mew |
|---|---|---|
| **Web Content ↔ Native Host** | Malicious web page attempting local file access (`file://`), unsafe URI launches (`ms-msdt:`, `shell:`, `smb:`), or WinRT/COM access | `AreHostObjectsAllowed = false`; `SecurityNavigationPolicy.ShouldBlockRendererFileNavigation` blocks `http/https -> file://` redirects and renderer transitions; `IsBlockedExternalScheme` filters dangerous protocols and prompts user explicitly for `mailto:`/`tel:` etc. |
| **Web Content ↔ WebMessage Bridge** | Cross-origin/ad `<iframe>` spoofing `chrome.webview.postMessage` to fake unsaved form state or steal shortcuts | Injected script ignores cross-origin iframes (`window.top.location.origin === window.location.origin` check); `WebView2TabHost.OnWebMessageReceived` validates `args.Source` + `sender.Source` share the same `http`/`https` origin and strictly allowlists 4 control strings via `SecurityNavigationPolicy.IsAllowedTopLevelWebMessage`. |
| **Renderer / Subframe Crash** | Exploited or hung webpage crashing browser UI | Subframe crashes (`FrameRenderProcessExited`) are isolated; full renderer/browser crashes recreate a fresh `WebView2` control (`ControlRecreated`) and display native error UI cleanly. |
| **Network / TLS** | Downgrade, MiTM, expired or self-signed TLS certs, mixed content | Automatic HTTPS upgrade toggle for typed domains; `ServerCertificateErrorDetected` cancels untrusted top-level requests by default and blocks subresource cert errors cleanly; CDP `Security.visibleSecurityStateChanged` displays cipher/issuer/expiry/mixed-content state in Site Shield. |
| **Popups & OAuth** | Ad/scam popup floods (`window.open` without user gesture) vs broken SSO logins | Unsolicited (`!IsUserInitiated`) popups blocked with non-blocking banner (`MaxOpenChildPopups = 6` hard cap); user-initiated OAuth popups preserve `window.opener`, `postMessage`, and `WindowCloseRequested`. |
| **Private Browsing ↔ Disk/Normal State** | Private URLs, cookies, downloads, permissions, or logs leaking to persistent storage | Dedicated `IsInPrivateModeEnabled = true` controller per window; `DisposePrivateProfileAsync` clears & deletes WebView2 profile on close; Private windows never read persisted normal `Allow` permissions and clear in-memory scope on close; `LogSanitizer` scrubs private URLs/titles/extensions/paths across `RingFileLogger` and `crash.log`. |
| **Downloads & Executables** | Path traversal, reserved device filenames (`CON`/`NUL`), silent `.exe` launches | `DownloadManagerService.SanitizeFileName` strips invalid chars & Windows reserved names; opening `.exe`/`.msi`/`.ps1`/scripts from Mew UI requires explicit confirmation; WebView2 keeps SmartScreen reputation enabled. |
| **Self-Update Pipeline** | Tampered release binary, wrong-arch installer, partial download, downgrade | HTTPS-only GitHub release check + manifest verification, exact SHA-256 verification before launch, Win32 Authenticode (`WinVerifyTrust`) verification & fail-closed rejection on tampered signatures, pre-update SQLite backup, explicit user consent prompt. |

## 3. Residual Risks & Honest Limitations
- **Unsigned Code Signing Status**: Until a trusted Authenticode certificate (or Artifact Signing / SignPath) is provisioned in CI secrets, newly downloaded binaries remain unsigned at the OS SmartScreen layer (though SHA-256 checksums verify integrity against GitHub Release metadata).
- **Same-Origin Iframes**: `IsAllowedTopLevelWebMessage` permits `mew:dirty`/`mew:edit` hints from same-origin iframes (for embedded rich editors). Compromise of a trusted same-origin iframe can toggle only those two UI hint flags.
- **Forced Process Termination**: Killing `MewBrowser.exe` via power loss or Task Manager bypasses graceful Private profile deletion on close until WebView2 cleans temp state.
