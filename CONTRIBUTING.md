# Contributing to Mew Browser

Thank you for helping improve Mew! We prioritize **correctness, low resource usage, security, privacy, and native Windows ergonomics** over adding bloated features.

## Getting Started

- **OS**: Windows 10 (Build `19041+`) or Windows 11 (`x64`)
- **Toolchain**: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Microsoft Edge WebView2 Runtime, and Inno Setup 6 (for installers)

```powershell
dotnet build Browser.sln -c Release -p:Platform=x64
dotnet test Tests\Browser.Tests\Browser.Tests.csproj -c Release -p:Platform=x64 --no-build
```

## Engineering Expectations

1. **Preserve clean architecture**: Domain logic, parsing, storage migrations, and security policies belong in `Browser.Core` so they stay covered by `Browser.Tests`. WinUI 3 views and WebView2 hosts stay in `Browser`.
2. **Never commit credentials or secrets**: Zero signing keys, certificates, passwords, or private tokens in commits, workflows, or logs.
3. **Respect privacy & logging boundaries**: Any new logging path must sanitize URLs, file paths, and Private-window metadata via `LogSanitizer`.
4. **Update documentation alongside changes**: Keep `README.md`, `docs/KNOWN_LIMITATIONS.md`, and `docs/QA_MATRIX.md` accurate — never claim unverified features.
5. **Scope**: Custom password vaults, Chrome Web Store extension runtimes, and cloud sync remain out of scope unless explicitly planned in an approved milestone.
