# MEW Browser — Stage 5 Security Design Review: Password Manager, Autofill & Credential Protection

**Status:** Pending Security Design Review Approval (No Stage 5 implementation code written yet)  
**Target Architecture:** .NET 10, WinUI 3 (`WindowsAppSDK.WinUI 2.7.2`), Microsoft Edge WebView2 (`1.0.3719.77`), SQLite WAL, Windows 10/11  

---

## 1. Security Goals & Non-Negotiables

This design governs Password Storage, Credential Generation, Autofill, Address/Payment Autofill, Passkey/MFA Compatibility, and Vault Import/Export in Mew:

1. **Zero plaintext credentials on disk**: Passwords and sensitive card details are never written in plaintext to SQLite, settings JSON, temporary files, or logs.
2. **OS-backed key sealing**: Encryption keys are sealed under the active Windows user account via Win32 DPAPI (`CryptProtectData` with `CRYPTPROTECT_UI_FORBIDDEN`) combined with per-record `AES-256-GCM`.
3. **Zero webpage-callable credential APIs**: WebView2 scripts (`window.chrome.webview.postMessage`, Host Objects) cannot query, enumerate, autofill, save, or delete credentials.
4. **Strict origin & top-frame enforcement**: Cross-origin `<iframe>` documents cannot participate in credential capture or autofill; remote non-loopback `http://` pages cannot auto-populate passwords.
5. **Windows Hello user presence gate**: Plaintext reveal, password copy, export, and sensitive payment fills require Windows Hello OS verification (`UserConsentVerifier` / `IUserConsentVerifierInterop`) when enrolled.
6. **Transparent Private Browsing & WebView2 boundaries**: Private windows cannot save credentials and disable platform autosave; WebView2's built-in Edge credential store is isolated and cannot be decrypted by host code, so Mew implements its own verifiable DPAPI + AES-256-GCM vault while turning off conflicting built-in WebView2 `IsPasswordAutosaveEnabled` popups when Mew Vault is active.

---

## 2. Cryptographic & Storage Architecture

### 2.1 Master Key Protection (Windows DPAPI)
- On first vault use per profile (`AppPaths.BaseDataDirectory`), Mew generates a 256-bit cryptographically random key (`RandomNumberGenerator.GetBytes(32)`) and seals it using Win32 **`CryptProtectData`** (`crypt32.dll`, `CRYPTPROTECT_UI_FORBIDDEN = 0x1`, CurrentUser scope) with optional application entropy (`"MewVault-v1"` + 16-byte random salt).
- The DPAPI-sealed blob (`dpapi_vault_key_v1`) is stored in SQLite `settings` (or dedicated key blob file inside `AppPaths.BaseDataDirectory`).
- Plaintext key bytes exist in process memory only when unsealed inside `CredentialCryptoService`, zeroed on disposal with `CryptographicOperations.ZeroMemory`, and never logged or serialized.
- **Why DPAPI + SQLite AES-256-GCM instead of `Windows.Security.Credentials.PasswordVault` alone**:
  - `PasswordVault` stores items globally per Windows OS account (risking profile collision between user installs and automated `--verify` temp profiles) and enforces strict OS item limits.
  - Per-profile DPAPI-sealed AES-256-GCM keeps data cryptographically tied to the Windows CurrentUser SID while preserving full profile isolation, atomic WAL backups, migrations, and cross-device encrypted export.

### 2.2 Per-Record Authenticated Encryption (`AES-256-GCM`)
- Each sensitive secret (`password_cipher`, payment `card_number_cipher`) is encrypted independently using .NET `System.Security.Cryptography.AesGcm(masterKey, tagSizeInBytes: 16)`:
  - **Nonce**: Fresh 96-bit CSPRNG nonce (`12 bytes`) per write/update.
  - **Tag**: 128-bit authentication tag (`16 bytes`).
  - **AAD (Additional Authenticated Data)**: `UTF8($"{normalizedOrigin}\0{username}\0{recordKind}")` (and card `id\0cardholder\0kind` for payment items).
- **Tamper Resistance**: Because Origin + Username are bound in GCM AAD, swapping an encrypted password blob from `bank.example` into an attacker row for `evil.example` immediately fails GCM tag authentication (`CryptographicException`) cleanly.

### 2.3 SQLite Schema Migration (`v3`, `AppDatabaseMigrations`)
Automatically creates `.bak.v2` backup via `SqliteDatabase` before upgrading:

- `credentials`:
  - `id TEXT PRIMARY KEY`
  - `origin TEXT NOT NULL` (exact `{scheme}://{authority}`, lowercase host + non-default port)
  - `username TEXT NOT NULL`
  - `password_nonce BLOB NOT NULL`
  - `password_cipher BLOB NOT NULL`
  - `password_tag BLOB NOT NULL`
  - `notes TEXT NOT NULL DEFAULT ''`
  - `use_count INTEGER NOT NULL DEFAULT 0`
  - `created_utc TEXT NOT NULL`
  - `updated_utc TEXT NOT NULL`
  - `last_used_utc TEXT NULL`
  - `UNIQUE(origin, username)` + `INDEX idx_credentials_origin ON credentials(origin)`
- `credential_never_save`:
  - `origin TEXT PRIMARY KEY`
  - `created_utc TEXT NOT NULL`
- `autofill_profiles`:
  - `id TEXT PRIMARY KEY`
  - `kind TEXT NOT NULL` (`address` or `payment`)
  - `label TEXT NOT NULL`
  - `payload_nonce BLOB NOT NULL`
  - `payload_cipher BLOB NOT NULL` (JSON address fields OR cardholder/last4/exp + card number; **CVV/CVC is explicitly stripped & never stored**)
  - `payload_tag BLOB NOT NULL`
  - `created_utc TEXT NOT NULL`
  - `updated_utc TEXT NOT NULL`

---

## 3. WebView2-to-Native Trust Boundary & IPC Isolation

This is the highest-risk surface in any WebView2 browser. The boundary is structured as follows:

| Attack Vector | Defense Mechanism |
| :--- | :--- |
| **Compromised page JS calls `postMessage` to steal stored credentials** | **Zero Read/Autofill IPC Handlers**: `WebMessageReceived` accepts ONLY `"mew:dirty:0/1"`, `"mew:edit:0/1"`, and `"mew:pw_field:0/1"` (top frame boolean hint only). No JS message can return passwords, list accounts, or trigger fill. |
| **Third-party `<iframe>` attempts credential capture or stealth autofill** | Top-document script checks `if (window !== window.top) return;`. Host ignores hints when `WebView2` `CoreWebView2.Source` differs from expected origin and refuses cross-origin subframe autofill. |
| **Spoofed origin via JS payload** | Origin is ALWAYS computed natively from `CoreWebView2.Source` (`SecurityNavigationPolicy.NormalizeOrigin`), never from script strings. |
| **Plaintext `http://` MITM credential leakage** | Automatic autofill badge and Save prompt allow only `https://` or local loopback (`http://localhost`, `http://127.0.0.1`, `http://[::1]`). Plain remote `http://` sites display an unencrypted warning and disable automatic fill. |
| **Invisible/hidden DOM password fields or MFA OTP overwrite** | Injection script verifies top frame, skips inputs with `autocomplete="one-time-code"` or `name/id` MFA token patterns, and requires user-initiated WinUI button click on the Address Bar Key flyout before executing `ExecuteScriptAsync`. |
| **WebView2 `AddHostObjectToScript` prototype abuse** | Mew does **not** inject any host objects into page scripts (`AreHostObjectsAllowed` not used for vault/system access). |

### 3.1 Save / Update Password Flow (Explicit Consent)
1. When user navigates on an `https://` or loopback origin with a password field (`<input type="password">`) and submits login / changes credentials cleanly (no password transmitted over untrusted IPC queries — native form capture triggers ONLY during verified top-frame form submission gesture or explicit user `"Save Login..."` flyout action? Wait — examine capture carefully!):
   - **Important Trade-off Analysis on Capture Mechanism**:
     - If page JS never sends passwords via `postMessage`, how does Mew capture submitted passwords when a user logs into a website?
     - Look at the two strict options:
       - **Option A (Ephemeral Submission Bridge restricted strictly to Top Frame Submit + Immediate Native Non-Query Store Prompt)**: On top-frame `submit` event (`window === window.top`, HTTPS/loopback only), script posts a structured JSON message `"mew:pw_submit:{...}"` OR host reads focused password field just before navigation! Host validates `sender.Source` origin matches `https://`/loopback, verifies `username` & `password` lengths, ignores Private windows & `credential_never_save` origins, stores **in temporary RAM-only pending prompt state (`PendingCredentialOffer`, zero disk write)**, and surfaces a non-blocking WinUI `InfoBar` (`"Save password for alice on github.com?"`: `Save` / `Update` / `Never for this site` / `Dismiss`). Pending memory is wiped immediately on Dismiss or navigation! Note that webpage JS can already read `<input type="password">.value` in its own origin; this does **not** grant JS any ability to read *other* stored passwords (`Zero read bridge`), ONLY offers to save what the user just typed on that page after explicit WinUI confirmation!
       - **Option B (User-Triggered Snapshot on Key Flyout)**: Instead of automatic submit capture, user enters password -> clicks the Address Bar Key icon -> `"Save current form login"`. Zero `postMessage` credential payload needed at all, at the cost of manual click instead of automatic "Save password?" bar after login.
     - **Recommended Hybrid (Safe + Chrome/Edge Familiar UX)**: Use **Option A** strictly gated (`window === window.top`, verified `sender.Source` HTTPS/loopback, RAM-only pending `InfoBar` offer cleared on navigation/dismiss, NEVER persisted without clicking `Save`), **PLUS Option B** manual Add/Save from the Address Bar Key flyout & `PasswordManagerDialog`, **WITH ZERO READ/AUTOFILL `postMessage` COMMANDS**!

### 3.2 Native-Initiated Autofill Flow
1. On `NavigationCompleted` / `SourceChanged` (non-private `https://` or loopback), Mew queries `CredentialStore.GetMetadataForOrigin(origin)` (**metadata only: `Id`, `Origin`, `Username`** — ciphertext stays untouched in SQLite until fill!).
2. If matching credentials exist OR a password field hint is active, the Address Bar shows a subtle **Key icon** (`\uE8D7`).
3. When user clicks the **Key icon** and picks an account (requiring Windows Hello verification if configured, or click-to-fill confirmation):
   - Mew unseals the single chosen credential inside `CredentialCryptoService` (`AesGcm` decrypt with `(origin, username)` AAD).
   - Host passes escaped JSON string literals into top-frame `ExecuteScriptAsync(...)` (which runs directly from host -> WebView2 main world isolated IIFE, assigning native `HTMLInputElement.prototype.value` setter + `input`/`change` events to the visible non-OTP password input and nearest username/email field).
   - Temporary decrypted strings go out of scope immediately (`finally` cleanup).

---

## 4. Windows Hello, Passkeys & MFA Compatibility

- **Windows Hello (`UserConsentVerifier` / `IUserConsentVerifierInterop`)**:
  - Checked via `UserConsentVerifier.CheckAvailabilityAsync()`.
  - When `UserConsentVerifierAvailability.Available`, Mew calls `IUserConsentVerifierInterop.RequestVerificationForWindowAsync(ownerHwnd, "Mew needs to verify your identity")` (`IID: 39E050C3-4E74-441A-8DDC-B86D93FBB124`) before:
    1. Revealing any saved password in plaintext (`PasswordManagerDialog`).
    2. Copying a saved password to Windows Clipboard.
    3. Exporting passwords/profiles.
    4. Filling saved payment card numbers.
  - When Windows Hello is unavailable (e.g., VM / desktop without PIN/Biometrics), Password Reveal/Copy warns the user explicitly rather than silently failing or bypassing checks without notice (and tests run against a clean `IUserVerificationProvider` abstraction).
- **Passkeys (`PublicKeyCredential`) & Platform MFA**:
  - WebView2 Evergreen (`159.0`) inherits Windows WebAuthn OS platform authenticator pass-through (`navigator.credentials.create/get`, security keys, Windows Hello Passkeys). Mew preserves default WebAuthn support and avoids breaking 2FA/TOTP codes by explicitly skipping `autocomplete="one-time-code"` and numeric-only OTP inputs during password autofill.

---

## 5. Password Generation, Import/Export & Payment Safeguards

- **CSPRNG Password Generator**:
  - Uses `System.Security.Cryptography.RandomNumberGenerator.GetInt32` exclusively (`PasswordGenerator` in `Browser.Core`).
  - Defaults to 20 characters, guarantees >= 1 uppercase, lowercase, digit, and symbol (using unbiased rejection-free `GetInt32` + Fisher-Yates shuffle), and never touches clipboard automatically without user click.
- **Encrypted Vault Backup (`.mewvault`) & CSV Import**:
  - Export produces an **encrypted `.mewvault` file** derived from a user passphrase using `Rfc2898DeriveBytes.Pbkdf2(..., 310_000, HashAlgorithmName.SHA256, 32)` + fresh 16-byte salt + 12-byte nonce + `AesGcm` authentication tag (`tag = 16`). Plaintext password export is **disabled by default** to prevent accidental cleartext leakage on disk.
  - Import supports both encrypted `.mewvault` (verified passphrase decryption) and Chromium/Edge CSV import (origin-normalized via `SecurityNavigationPolicy.NormalizeOrigin`, rejecting malformed rows and reminding the user to remove plaintext CSVs).
- **Address & Payment Autofill**:
  - Address profiles store encrypted JSON in `autofill_profiles` (`Name`, `Email`, `Phone`, `Street`, `City`, `PostalCode`, `Country`), populated only on explicit user click inside the Autofill flyout.
  - Payment methods store Cardholder + Last4 + Expiry + encrypted PAN **only** (CVV/CVC is strictly rejected and never stored on disk), and always require Windows Hello verification before DOM fill.

---

## 6. Known Limitations

1. **Top-Frame Autofill Scope**: Cross-origin embedded login `<iframe>`s (e.g., third-party payment or login widgets hosted inside a different origin `<iframe>`) will not be auto-populated by Mew's top-frame script unless opened as a top-level popup window (covered by Stage 2 `PopupBrowserWindow`). This is an intentional anti-exfiltration boundary.
2. **SPA Dynamic Form Capture**: Sites using non-standard `div`/shadow-DOM fake forms without `<form>` `submit` events may not trigger automatic save bars; the manual **Key -> Save Current Login** action handles these cleanly.
3. **Host OS Dependency**: DPAPI protects credentials against other local OS users and remote theft of `mew.db`, not against malicious code already running inside the same logged-in Windows user session (standard OS desktop threat model matching Chrome/Edge on Windows without hardware HSM/TPM-only enclave keys). Enabling Windows Hello verification protects Reveal/Copy/Export/Card-Fill against casual shoulder-surfing or unattended desk access.
