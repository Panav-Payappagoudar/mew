# Mew Browser — Public Release & Authenticode Signing Guide

## 1. Release Channels (GitHub-First)
- **Stable (`vX.Y.Z`)**: Released from `main` after passing `Browser.Tests`, `--m1-security`, Stages 1–6, `--ux-audit`, and the manual QA checklist (`docs/QA_MATRIX.md`). Marked `prerelease: false` and offered by Mew's default stable updater.
- **Preview (`vX.Y.Z-preview.N` / `-rc.N`)**: Any tag containing a hyphen (`-`) is automatically marked `prerelease: true` by `.github/workflows/release.yml` for early adopters and is skipped by stable auto-update checks.

## 2. Package Flavors
| Artifact | Target Audience | Prerequisites | Status |
|---|---|---|---|
| `MewBrowserSetup-Standalone-win-x64.exe` | **Recommended default** for ordinary Windows users | Built-in WebView2 Runtime | Supported |
| `MewBrowserSetup-win-x64.exe` | Power users with `.NET 10` + `Windows App Runtime 2.7.2` | `.NET 10` + `WindowsAppRuntime 2.7.2` + `WebView2` | Supported |
| `MewBrowser-win-x64.msix` | Technical / enterprise / Store testing | Trusted publisher cert or Developer Mode (until signed) | Preview until signed |
| `SHA256SUMS.txt` / `update-manifest.json` / `sbom-dotnet.json` | Integrity verification, automated updates, dependency inventory | — | Generated every release |

## 3. Code Signing Options & External Requirements
`.github/workflows/release.yml` never stores certificates or private keys in git. Signing runs automatically if secrets are provisioned:

1. **GitHub Secrets (`SIGNING_CERT_PFX_BASE64`, `SIGNING_CERT_PASSWORD`, optional `SIGNING_TIMESTAMP_URL`)**:
   - Export a valid Authenticode OV/EV PFX certificate (or use a cloud-HSM / SignTool integration) as base64 into repository **Settings → Secrets and variables → Actions**.
   - **Important for MSIX**: Update `Publisher="..."` inside `installer/Package.appxmanifest` to match the certificate Subject (`CN=...`) **exactly** before tagging, otherwise `makeappx`/`signtool` will reject mismatching publishers.
2. **SignPath Foundation (Free OSS Alternative)**:
   - Open-source MIT projects with public CI provenance can apply to SignPath Foundation (`https://about.signpath.io/product/open-source`) so binaries built in GitHub Actions are signed cleanly via SignPath OIDC without handling raw PFX files.
3. **Microsoft Artifact Signing / Microsoft Store**:
   - *Microsoft Artifact Signing*: Paid Azure service (~US$9.95/month) integrating via `azure/trusted-signing-action`.
   - *Microsoft Store*: Partner Center one-time developer registration; Microsoft re-signs submitted MSIX packages for Store distribution without needing a separate EV certificate. (Note: Store builds are updated by Store, not out-of-band GitHub EXEs.)

## 4. Verifying Signed Artifacts Locally
```powershell
signtool verify /pa /all MewBrowserSetup-Standalone-win-x64.exe
gh attestation verify MewBrowserSetup-Standalone-win-x64.exe --owner Panav-Payappagoudar
```
