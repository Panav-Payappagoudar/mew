# Security Policy

## Supported Versions

| Version | Security & Dependency Updates | Notes |
|---|---|---|
| Latest Stable (`v1.4.x` / `main`) | Supported | Receives WebView2 SDK, .NET runtime dependency, and security hardening updates |
| Preview (`v*-preview.*` / `-rc.*`) | Best-effort | Early-adopter builds marked Pre-release on GitHub |
| `v1.3.0` and earlier | End of Life | Upgrade to the latest release |

WebView2 security patches are delivered independently by Microsoft's Evergreen WebView2 Runtime update service on Windows 10/11. Mew ships updated `.NET` and NuGet dependencies as patch releases.

## Reporting a Vulnerability

**Please do not report security vulnerabilities in public GitHub Issues.**

Instead:
1. Check the repository's **Security** tab (`https://github.com/Panav-Payappagoudar/mew/security/advisories/new`). If GitHub Private Vulnerability Reporting is enabled, submit a private report ("Report a vulnerability") directly there.
2. Include:
   - Mew version and Windows version/build
   - Clear reproduction steps or proof-of-concept
   - Impact scope (e.g., renderer escape, origin bypass, Private browsing data leak, update verification bypass, local privilege escalation)
3. If Private Vulnerability Reporting is not currently enabled or unavailable on the repository, open an issue **without** exploit details asking the maintainer to enable Private Vulnerability Reporting or provide a private contact channel.

## Vulnerability Handling & Dependency Policy

- **Automated Dependency Scanning**: CI checks `dotnet list Browser.sln package --vulnerable --include-transitive` on pull requests and pushes to `main`. `.github/dependabot.yml` monitors `.NET 10 LTS` packages and GitHub Actions weekly.
- **Response Goals**: Acknowledge reports cleanly, reproduce and patch verified issues in a security milestone, and credit reporters (if desired) in the release notes.
- **Threat Model**: See [docs/SECURITY_THREAT_MODEL.md](docs/SECURITY_THREAT_MODEL.md).
