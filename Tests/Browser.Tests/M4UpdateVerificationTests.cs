using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
    }

    public void Dispose()
    {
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
