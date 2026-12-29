using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Storage;
using Browser.Core.Utilities;
using Xunit;

namespace Browser.Tests;

public class M4UpdateVerificationTests : IDisposable
{
    private readonly string _tempDir;

    public M4UpdateVerificationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewM4_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void UpdateManifestParser_DetectsFlavorSelectsAssetAndRejectsUnsafeUrls()
    {
        var standaloneDir = Path.Combine(_tempDir, "standalone");
        var lightDir = Path.Combine(_tempDir, "lightweight");
        Directory.CreateDirectory(standaloneDir);
        Directory.CreateDirectory(lightDir);
        File.WriteAllText(Path.Combine(standaloneDir, "coreclr.dll"), "stub");

        Assert.Equal("standalone", UpdateManifestParser.DetectInstalledFlavor(standaloneDir));
        Assert.Equal("lightweight", UpdateManifestParser.DetectInstalledFlavor(lightDir));

        Assert.True(UpdateManifestParser.IsSafeUpdateAssetUrl("https://github.com/Panav-Payappagoudar/mew/releases/download/v1.5.0/MewBrowserSetup-Standalone-win-x64.exe"));
        Assert.True(UpdateManifestParser.IsSafeUpdateAssetUrl("https://objects.githubusercontent.com/github-production-release-asset-123/setup.exe"));
        Assert.False(UpdateManifestParser.IsSafeUpdateAssetUrl("http://github.com/Panav-Payappagoudar/mew/releases/download/v1.5.0/a.exe"));
        Assert.False(UpdateManifestParser.IsSafeUpdateAssetUrl("https://evil.example.com/setup.exe"));

        var sums = UpdateManifestParser.ParseSha256Sums(
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  MewBrowserSetup-Standalone-win-x64.exe\n" +
            "invalidchecksum  bad.exe\n");
        Assert.Single(sums);
        Assert.True(sums.ContainsKey("MewBrowserSetup-Standalone-win-x64.exe"));
    }

    [Fact]
    public async Task AppUpdateChecker_ResumesPartialDownloadAndRejectsTamperedOrUntrustedPackages()
    {
        byte[] payload = Encoding.UTF8.GetBytes("MZ-SIMULATED-MEW-INSTALLER-PAYLOAD-FOR-SHA256-TEST-0123456789");
        string expectedHash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string assetUrl = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/MewBrowserSetup-Standalone-win-x64.exe";

        var asset = new UpdateManifestAsset
        {
            Name = "MewBrowserSetup-Standalone-win-x64.exe",
            Flavor = "standalone",
            Arch = "x64",
            SizeBytes = payload.Length,
            Sha256 = expectedHash,
            Signed = false,
            DownloadUrl = assetUrl
        };

        // 1. Pre-seed partial .part file to verify HTTP 206 Range resume + SHA-256 verification pass
        var dlDir1 = Path.Combine(_tempDir, "dl_resume");
        Directory.CreateDirectory(dlDir1);
        var partPath = Path.Combine(dlDir1, asset.Name + ".part");
        await File.WriteAllBytesAsync(partPath, payload[..16]);

        using var resumeClient = new HttpClient(new StubHandler(req =>
        {
            if (req.Headers.Range?.Ranges is { Count: > 0 } ranges)
            {
                long start = ranges.GetEnumerator().MoveNext() ? req.Headers.Range.Ranges.First().From ?? 0 : 0;
                var slice = payload[(int)start..];
                var r = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(slice)
                };
                r.Content.Headers.ContentLength = slice.Length;
                r.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, payload.Length - 1, payload.Length);
                return r;
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));

        var okResult = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            dlDir1,
            requireAuthenticodeSignature: false,
            customHttpClient: resumeClient,
            customSignatureVerifier: _ => new SignatureVerificationResult(SignatureTrustStatus.Unsigned, 0, "Unsigned test"));

        Assert.True(okResult.Succeeded);
        Assert.Equal(expectedHash, okResult.ActualSha256);
        Assert.True(File.Exists(okResult.VerifiedInstallerPath));

        // 2. Tampered SHA-256 bytes rejected and deleted immediately
        byte[] tamperedBytes = [.. payload];
        tamperedBytes[^1] ^= 0xFF;
        using var tamperClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tamperedBytes) }));

        var dlDir2 = Path.Combine(_tempDir, "dl_tamper");
        var tamperRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            dlDir2,
            customHttpClient: tamperClient,
            customSignatureVerifier: _ => new SignatureVerificationResult(SignatureTrustStatus.Trusted, 0, "Trusted"));

        Assert.False(tamperRes.Succeeded);
        Assert.Contains("SHA-256 verification failed", tamperRes.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(dlDir2));

        // 3. Untrusted/corrupted Authenticode signature rejected unconditionally even when SHA-256 matches
        using var okClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }));
        var dlDir3 = Path.Combine(_tempDir, "dl_badsig");
        var badSigRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            dlDir3,
            customHttpClient: okClient,
            customSignatureVerifier: _ => new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -2146762496, "Bad digest"));

        Assert.False(badSigRes.Succeeded);
        Assert.Empty(Directory.GetFiles(dlDir3));

        // 4. Signed policy rejects unsigned file cleanly
        var dlDir4 = Path.Combine(_tempDir, "dl_reqsig");
        var reqSigRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            dlDir4,
            requireAuthenticodeSignature: true,
            customHttpClient: okClient,
            customSignatureVerifier: _ => new SignatureVerificationResult(SignatureTrustStatus.Unsigned, 0, "No sig"));

        Assert.False(reqSigRes.Succeeded);
        Assert.Contains("trusted digital signature required", reqSigRes.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(dlDir4));

        // 5. Unexpected publisher identity must be rejected by Validate/Revalidate
        var dlDir5 = Path.Combine(_tempDir, "dl_stage_swap");
        var stagedOk = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            dlDir5,
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: "Mew Project",
            expectedPublisherThumbprint: "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789",
            customHttpClient: okClient,
            customSignatureVerifier: _ => new SignatureVerificationResult(
                SignatureTrustStatus.Trusted,
                0,
                "Trusted",
                "CN=Mew Project",
                "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789"));
        Assert.True(stagedOk.Succeeded);

        // Pre-launch revalidation catches TOCTOU file replacement before launch and deletes swapped payload
        await File.WriteAllBytesAsync(stagedOk.VerifiedInstallerPath!, tamperedBytes);
        var toctouRes = await AppUpdateChecker.RevalidateStagedInstallerForExecutionAsync(
            asset,
            stagedOk.VerifiedInstallerPath!,
            requireAuthenticodeSignature: true,
            customSignatureVerifier: _ => new SignatureVerificationResult(SignatureTrustStatus.Trusted, 0, "Trusted"));
        Assert.False(toctouRes.Succeeded);
        Assert.False(File.Exists(stagedOk.VerifiedInstallerPath!));
    }

    [Fact]
    public void AuthenticodeVerifier_RealWinVerifyTrust_ValidatesSignedTamperedUnsignedAndPinnedPublishers()
    {
        // Real embedded-Authenticode-signed Windows PE binary (inbox OS files use external catalogs rather than embedded PE signatures)
        string? signedPePath = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "dotnet", "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe")
        }.FirstOrDefault(File.Exists);
        Assert.False(string.IsNullOrWhiteSpace(signedPePath), "Expected an installed Microsoft-signed PE binary (dotnet.exe or msedge.exe) for WinVerifyTrust check");

        var realSig = AuthenticodeVerifier.VerifyFile(signedPePath!);
        Assert.Equal(SignatureTrustStatus.Trusted, realSig.Status);
        Assert.Contains("Microsoft", realSig.SignerSubject ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(realSig.CertSha256Thumbprint));
        Assert.Equal(64, realSig.CertSha256Thumbprint!.Length);

        // Correct publisher subject & thumbprint pinning succeed
        var pinnedOk = AuthenticodeVerifier.VerifyFile(signedPePath!, "Microsoft", realSig.CertSha256Thumbprint);
        Assert.Equal(SignatureTrustStatus.Trusted, pinnedOk.Status);

        // Wrong publisher subject or wrong thumbprint rejected fail-closed
        var wrongPub = AuthenticodeVerifier.VerifyFile(signedPePath!, "Unrelated Publisher Ltd", realSig.CertSha256Thumbprint);
        Assert.Equal(SignatureTrustStatus.UntrustedOrTampered, wrongPub.Status);

        var wrongThumb = AuthenticodeVerifier.VerifyFile(
            signedPePath!,
            "Microsoft",
            "0000000000000000000000000000000000000000000000000000000000000000");
        Assert.Equal(SignatureTrustStatus.UntrustedOrTampered, wrongThumb.Status);

        // Tampered copy of real signed binary fails WinVerifyTrust digest check
        var tamperedCopy = Path.Combine(_tempDir, "tampered-signed.exe");
        var bytes = File.ReadAllBytes(signedPePath!);
        bytes[^32] ^= 0xFF;
        File.WriteAllBytes(tamperedCopy, bytes);
        var tamperedSig = AuthenticodeVerifier.VerifyFile(tamperedCopy);
        Assert.Equal(SignatureTrustStatus.UntrustedOrTampered, tamperedSig.Status);

        // Staging version segment sanitization protects path joins while preserving semver tags
        Assert.Equal("1.4.1-preview.1", AppUpdateChecker.SanitizeStagingVersionSegment("v1.4.1-preview.1"));
        Assert.Equal("update", AppUpdateChecker.SanitizeStagingVersionSegment("../../outside"));
        Assert.Equal("update", AppUpdateChecker.SanitizeStagingVersionSegment(".."));

        // Unsigned binary returns Unsigned (not Trusted)
        var unsignedCopy = Path.Combine(_tempDir, "unsigned-core.dll");
        File.Copy(typeof(AppUpdateChecker).Assembly.Location, unsignedCopy, overwrite: true);
        var unsignedSig = AuthenticodeVerifier.VerifyFile(unsignedCopy);
        Assert.Equal(SignatureTrustStatus.Unsigned, unsignedSig.Status);
    }

    [Fact]
    public async Task AppUpdateChecker_ProductionPinEnforcementAndLockHeldDuringLaunch()
    {
        string? signedPePath = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "dotnet", "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe")
        }.FirstOrDefault(File.Exists);
        Assert.False(string.IsNullOrWhiteSpace(signedPePath));

        var peBytes = await File.ReadAllBytesAsync(signedPePath!);
        var peHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(peBytes)).ToLowerInvariant();
        var realSig = AuthenticodeVerifier.VerifyFile(signedPePath!);
        Assert.Equal(SignatureTrustStatus.Trusted, realSig.Status);

        var asset = new UpdateManifestAsset
        {
            Name = "MewBrowserSetup-Standalone-win-x64.exe",
            Flavor = "standalone",
            Arch = "x64",
            SizeBytes = peBytes.Length,
            Sha256 = peHash,
            Signed = true,
            DownloadUrl = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/MewBrowserSetup-Standalone-win-x64.exe"
        };

        using var peClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(peBytes) }));

        // 1. Real Authenticode verifier MUST fail closed when NO expected publisher pin is supplied
        var noPinDir = Path.Combine(_tempDir, "dl_nopin");
        var noPinRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            noPinDir,
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: null,
            expectedPublisherThumbprint: null,
            customHttpClient: peClient);
        Assert.False(noPinRes.Succeeded);
        Assert.Contains("trusted publisher subject or certificate thumbprint pin is required", noPinRes.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(noPinDir));

        // 2. Wrong pin rejected
        var wrongPinDir = Path.Combine(_tempDir, "dl_wrongpin");
        var wrongPinRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            wrongPinDir,
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: "Evil Corp",
            expectedPublisherThumbprint: realSig.CertSha256Thumbprint,
            customHttpClient: peClient);
        Assert.False(wrongPinRes.Succeeded);

        // 3. Valid pin succeeds AND RevalidateAndLaunchStagedInstallerAsync holds write-blocking FileShare.Read lock during launchAction
        var validDir = Path.Combine(_tempDir, "dl_validpin");
        var validRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            validDir,
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: "Microsoft",
            expectedPublisherThumbprint: realSig.CertSha256Thumbprint,
            customHttpClient: peClient);
        Assert.True(validRes.Succeeded);
        Assert.True(File.Exists(validRes.VerifiedInstallerPath));

        bool launched = false;
        bool writeBlockedDuringLaunch = false;
        var launchRes = await AppUpdateChecker.RevalidateAndLaunchStagedInstallerAsync(
            asset,
            validRes.VerifiedInstallerPath!,
            stagedPath =>
            {
                launched = true;
                try
                {
                    using var attemptWrite = new FileStream(stagedPath, FileMode.Open, FileAccess.Write, FileShare.None);
                }
                catch (IOException)
                {
                    writeBlockedDuringLaunch = true;
                }
            },
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: "Microsoft",
            expectedPublisherThumbprint: realSig.CertSha256Thumbprint);

        Assert.True(launchRes.Succeeded);
        Assert.True(launched);
        Assert.True(writeBlockedDuringLaunch, "Staged installer must remain write-locked during launchAction");

        // 4. Failed validation never invokes launchAction
        bool badLaunched = false;
        var badLaunchRes = await AppUpdateChecker.RevalidateAndLaunchStagedInstallerAsync(
            asset,
            validRes.VerifiedInstallerPath!,
            _ => badLaunched = true,
            requireAuthenticodeSignature: true,
            expectedPublisherSubject: "Mismatched Subject");
        Assert.False(badLaunchRes.Succeeded);
        Assert.False(badLaunched);
    }

    [Fact]
    public async Task AppUpdateChecker_EnforcesAsymmetricManifestSignatureChannelTagAndMsixIsolation()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string spkiB64 = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());
        const string pubSubj = "CN=Mew Test Signer";
        const string pubThumb = "1111111111111111111111111111111111111111111111111111111111111111";

        var manifestObj = new
        {
            tag = "v9.9.0",
            version = "9.9.0",
            prerelease = false,
            publishedUtc = "2026-12-29T00:00:00Z",
            assets = new[]
            {
                new
                {
                    name = "MewBrowserSetup-Standalone-win-x64.exe",
                    flavor = "standalone",
                    arch = "x64",
                    sizeBytes = 12345L,
                    sha256 = new string('a', 64),
                    signed = true,
                    downloadUrl = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/MewBrowserSetup-Standalone-win-x64.exe"
                }
            }
        };
        string manifestJson = JsonSerializer.Serialize(manifestObj);
        byte[] manifestBytes = Encoding.UTF8.GetBytes(manifestJson);
        string validSigB64 = Convert.ToBase64String(ecdsa.SignData(manifestBytes, HashAlgorithmName.SHA256));

        HttpClient BuildClient(string releaseTag, string mJson, string? mSig)
        {
            var releaseJson = JsonSerializer.Serialize(new
            {
                tag_name = releaseTag,
                html_url = $"https://github.com/Panav-Payappagoudar/mew/releases/tag/{releaseTag}",
                prerelease = false,
                assets = mSig is null
                    ? new object[]
                    {
                        new { name = "update-manifest.json", browser_download_url = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/update-manifest.json" }
                    }
                    : new object[]
                    {
                        new { name = "update-manifest.json", browser_download_url = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/update-manifest.json" },
                        new { name = "update-manifest.json.sig", browser_download_url = "https://github.com/Panav-Payappagoudar/mew/releases/download/v9.9.0/update-manifest.json.sig" }
                    }
            });

            return new HttpClient(new StubHandler(req =>
            {
                var u = req.RequestUri!.AbsoluteUri;
                if (u.EndsWith("update-manifest.json.sig", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(mSig ?? "", Encoding.UTF8) };
                if (u.EndsWith("update-manifest.json", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(mJson)) };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(releaseJson, Encoding.UTF8, "application/json") };
            }));
        }

        // 1. Valid signature + stable tag + provisioned keys succeeds
        using var goodClient = BuildClient("v9.9.0", manifestJson, validSigB64);
        var okRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            goodClient, AppUpdateChecker.LatestReleaseApiUrl, "standalone", "x64", "1.4.0",
            spkiB64, allowPrereleaseChannel: false, pubSubj, pubThumb, isMsixOverride: false);
        Assert.True(okRes.IsUpdateAvailable);
        Assert.True(okRes.IsAutoInstallSupported);
        Assert.True(okRes.HasVerifiedMetadata);

        // 2. Unprovisioned build (no public key / publisher pin) fails closed for auto-install
        var unprovRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            goodClient, AppUpdateChecker.LatestReleaseApiUrl, "standalone", "x64", "1.4.0",
            "", allowPrereleaseChannel: false, "", "", isMsixOverride: false);
        Assert.True(unprovRes.IsUpdateAvailable);
        Assert.False(unprovRes.IsAutoInstallSupported);

        // 3. MSIX runtime detection never offers Inno Setup auto-install
        Assert.Equal("msix", UpdateManifestParser.DetectInstalledFlavor(_tempDir, isMsixOverride: true));
        Assert.Null(UpdateManifestParser.SelectBestAsset(UpdateManifestParser.ParseJson(manifestJson)!, "msix", "x64"));
        var msixRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            goodClient, AppUpdateChecker.LatestReleaseApiUrl, null, "x64", "1.4.0",
            spkiB64, allowPrereleaseChannel: false, pubSubj, pubThumb, isMsixOverride: true);
        Assert.False(msixRes.IsAutoInstallSupported);

        // 4. Missing .sig file rejected
        using var noSigClient = BuildClient("v9.9.0", manifestJson, null);
        var noSigRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            noSigClient, AppUpdateChecker.LatestReleaseApiUrl, "standalone", "x64", "1.4.0",
            spkiB64, allowPrereleaseChannel: false, pubSubj, pubThumb, isMsixOverride: false);
        Assert.False(noSigRes.IsAutoInstallSupported);

        // 5. Modified manifest rejected against original .sig
        string forgedJson = manifestJson.Replace("9.9.0", "9.9.1");
        using var forgedClient = BuildClient("v9.9.1", forgedJson, validSigB64);
        var forgedRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            forgedClient, AppUpdateChecker.LatestReleaseApiUrl, "standalone", "x64", "1.4.0",
            spkiB64, allowPrereleaseChannel: false, pubSubj, pubThumb, isMsixOverride: false);
        Assert.False(forgedRes.IsAutoInstallSupported);

        // 6. Prerelease manifest signed cleanly is still rejected on stable channel
        string preJson = JsonSerializer.Serialize(new
        {
            tag = "v9.9.0",
            version = "9.9.0",
            prerelease = true,
            publishedUtc = "2026-12-29T00:00:00Z",
            assets = manifestObj.assets
        });
        string preSig = Convert.ToBase64String(ecdsa.SignData(Encoding.UTF8.GetBytes(preJson), HashAlgorithmName.SHA256));
        using var preClient = BuildClient("v9.9.0", preJson, preSig);
        var preRes = await AppUpdateChecker.CheckForUpdatesWithClientAsync(
            preClient, AppUpdateChecker.LatestReleaseApiUrl, "standalone", "x64", "1.4.0",
            spkiB64, allowPrereleaseChannel: false, pubSubj, pubThumb, isMsixOverride: false);
        Assert.False(preRes.IsAutoInstallSupported);
    }

    [Fact]
    public void StagingDirectoryAndSqliteBackupVerifyAclAndIntegrity()
    {
        var staging = Path.Combine(_tempDir, "RestrictedStage", "1.4.1");
        AppUpdateChecker.EnsureRestrictedStagingDirectory(staging);
        var security = new DirectoryInfo(staging).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);

        var currentUserSid = WindowsIdentity.GetCurrent().User;
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier))
            .OfType<FileSystemAccessRule>()
            .ToList();
        Assert.Contains(rules, r => r.IdentityReference == currentUserSid &&
            (r.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl);

        // Valid SQLite backup passes VerifyDatabaseIntegrity; corrupt copy fails
        var dbPath = Path.Combine(_tempDir, "live.db");
        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();
        var bakPath = dbPath + ".bak.preupdate";
        Assert.True(db.BackupToFile(bakPath));
        Assert.True(SqliteDatabase.VerifyDatabaseIntegrity(bakPath));

        var badBak = Path.Combine(_tempDir, "bad.bak");
        File.WriteAllText(badBak, "not-a-sqlite-database");
        Assert.False(SqliteDatabase.VerifyDatabaseIntegrity(badBak));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
