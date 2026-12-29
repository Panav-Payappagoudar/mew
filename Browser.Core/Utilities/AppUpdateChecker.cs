using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Browser.Core.Utilities;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string StatusMessage,
    UpdateManifest? Manifest = null,
    UpdateManifestAsset? SelectedAsset = null,
    bool HasVerifiedMetadata = false);

public sealed record UpdateDownloadVerificationResult(
    bool Succeeded,
    string? VerifiedInstallerPath,
    string ActualSha256,
    SignatureVerificationResult Signature,
    string StatusMessage);

public static class AppUpdateChecker
{
    public const string CurrentAppVersion = "1.4.0";
    public const string FallbackReleaseUrl = "https://github.com/Panav-Payappagoudar/mew/releases";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/Panav-Payappagoudar/mew/releases/latest";

    private static readonly HttpClient Client = CreateDefaultHttpClient();

    private static HttpClient CreateDefaultHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MewBrowser/{CurrentAppVersion}");
        return client;
    }

    public static bool IsSafeReleaseUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url) &&
               Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
               uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith("/Panav-Payappagoudar/mew/", StringComparison.OrdinalIgnoreCase);
    }

    public static Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        => CheckForUpdatesWithClientAsync(Client, LatestReleaseApiUrl, null, null, cancellationToken);

    public static async Task<UpdateCheckResult> CheckForUpdatesWithClientAsync(
        HttpClient httpClient,
        string releaseApiUrl,
        string? installedFlavorOverride = null,
        string? archOverride = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await httpClient.GetStringAsync(releaseApiUrl, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = (root.GetProperty("tag_name").GetString() ?? CurrentAppVersion).Trim();
            var rawUrl = root.GetProperty("html_url").GetString();
            var url = IsSafeReleaseUrl(rawUrl) ? rawUrl! : FallbackReleaseUrl;

            bool newer = IsNewerVersion(CurrentAppVersion, tag);
            if (!newer)
            {
                return new UpdateCheckResult(
                    false,
                    CurrentAppVersion,
                    tag,
                    url,
                    $"You are up to date ({CurrentAppVersion})");
            }

            string? manifestUrl = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                    var dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() : null;
                    if (string.Equals(name, "update-manifest.json", StringComparison.OrdinalIgnoreCase) &&
                        UpdateManifestParser.IsSafeUpdateAssetUrl(dl))
                    {
                        manifestUrl = dl;
                        break;
                    }
                }
            }

            UpdateManifest? manifest = null;
            UpdateManifestAsset? selectedAsset = null;
            bool hasVerifiedMeta = false;
            if (!string.IsNullOrWhiteSpace(manifestUrl))
            {
                try
                {
                    var manifestJson = await GetStringFollowingSafeRedirectsAsync(httpClient, manifestUrl, cancellationToken);
                    manifest = UpdateManifestParser.ParseJson(manifestJson);
                    if (manifest is not null)
                    {
                        var flavor = installedFlavorOverride ?? UpdateManifestParser.DetectInstalledFlavor();
                        var arch = archOverride ?? UpdateManifestParser.GetCurrentArchitectureTag();
                        selectedAsset = UpdateManifestParser.SelectBestAsset(manifest, flavor, arch);
                        hasVerifiedMeta = selectedAsset is not null;
                    }
                }
                catch
                {
                }
            }

            var msg = hasVerifiedMeta && selectedAsset is not null
                ? $"Update available: {tag} (current {CurrentAppVersion}) · Ready: {selectedAsset.Name}"
                : $"Update available: {tag} (current {CurrentAppVersion}) · Verified manifest missing; inspect GitHub Releases.";

            return new UpdateCheckResult(
                true,
                CurrentAppVersion,
                tag,
                url,
                msg,
                manifest,
                selectedAsset,
                hasVerifiedMeta);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false,
                CurrentAppVersion,
                CurrentAppVersion,
                FallbackReleaseUrl,
                $"Update check failed: {LogSanitizer.SanitizeTextForLog(ex.Message)}");
        }
    }

    public static async Task<UpdateDownloadVerificationResult> DownloadAndVerifyUpdateAsync(
        UpdateManifestAsset asset,
        string destinationDirectory,
        bool requireAuthenticodeSignature = false,
        IProgress<(long ReceivedBytes, long TotalBytes)>? progress = null,
        HttpClient? customHttpClient = null,
        Func<string, SignatureVerificationResult>? customSignatureVerifier = null,
        CancellationToken cancellationToken = default)
    {
        if (!UpdateManifestParser.IsSafeUpdateAssetUrl(asset.DownloadUrl) ||
            !UpdateManifestParser.IsValidSha256Hex(asset.Sha256))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Invalid manifest metadata."),
                "Update rejected: invalid asset URL or SHA-256 checksum.");
        }

        var client = customHttpClient ?? Client;
        var cleanName = Path.GetFileName(asset.Name);
        if (string.IsNullOrWhiteSpace(cleanName) || !cleanName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Unexpected installer type."),
                "Update rejected: expected a Windows .exe installer package.");
        }

        Directory.CreateDirectory(destinationDirectory);
        var finalPath = Path.Combine(destinationDirectory, cleanName);
        var partPath = finalPath + ".part";

        try
        {
            await DownloadResumableFollowingSafeRedirectsAsync(client, asset.DownloadUrl, partPath, asset.SizeBytes, progress, cancellationToken);

            var fileInfo = new FileInfo(partPath);
            if (!fileInfo.Exists || fileInfo.Length == 0 || (asset.SizeBytes > 0 && fileInfo.Length != asset.SizeBytes))
            {
                TryDelete(partPath);
                return new UpdateDownloadVerificationResult(
                    false,
                    null,
                    string.Empty,
                    new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Package size mismatch."),
                    $"Update rejected: downloaded size ({(fileInfo.Exists ? fileInfo.Length : 0)} bytes) did not match manifest ({asset.SizeBytes} bytes).");
            }

            var actualSha256 = await UpdateManifestParser.ComputeFileSha256HexAsync(partPath, cancellationToken);
            if (!string.Equals(actualSha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(partPath);
                return new UpdateDownloadVerificationResult(
                    false,
                    null,
                    actualSha256,
                    new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "SHA-256 mismatch."),
                    "Update rejected: SHA-256 verification failed. The file may be corrupted or tampered with.");
            }

            var sigResult = customSignatureVerifier is not null
                ? customSignatureVerifier(partPath)
                : AuthenticodeVerifier.VerifyFile(partPath);

            if (sigResult.Status == SignatureTrustStatus.UntrustedOrTampered)
            {
                TryDelete(partPath);
                return new UpdateDownloadVerificationResult(
                    false,
                    null,
                    actualSha256,
                    sigResult,
                    $"Update rejected: {sigResult.Summary}");
            }

            if ((requireAuthenticodeSignature || asset.Signed) && sigResult.Status != SignatureTrustStatus.Trusted)
            {
                TryDelete(partPath);
                return new UpdateDownloadVerificationResult(
                    false,
                    null,
                    actualSha256,
                    sigResult,
                    $"Update rejected: trusted digital signature required ({sigResult.Summary}).");
            }

            File.Move(partPath, finalPath, overwrite: true);
            return new UpdateDownloadVerificationResult(
                true,
                finalPath,
                actualSha256,
                sigResult,
                sigResult.Status == SignatureTrustStatus.Trusted
                    ? $"Verified SHA-256 & Trusted Publisher signature ({cleanName})."
                    : $"Verified SHA-256 ({cleanName}). Note: unsigned community release build.");
        }
        catch (OperationCanceledException)
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.Unsigned, 0, "Cancelled"),
                "Update download paused/cancelled. Re-checking will resume cleanly.");
        }
        catch (Exception ex)
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Download failed."),
                $"Update download failed: {LogSanitizer.SanitizeTextForLog(ex.Message)}");
        }
    }

    private static async Task<string> GetStringFollowingSafeRedirectsAsync(
        HttpClient client,
        string url,
        CancellationToken cancellationToken)
    {
        using var resp = await SendWithValidatedRedirectsAsync(client, url, rangeStart: 0, HttpCompletionOption.ResponseContentRead, cancellationToken);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(cancellationToken);
    }

    private static async Task DownloadResumableFollowingSafeRedirectsAsync(
        HttpClient client,
        string url,
        string partPath,
        long expectedTotalBytes,
        IProgress<(long ReceivedBytes, long TotalBytes)>? progress,
        CancellationToken cancellationToken)
    {
        long existingBytes = 0;
        if (File.Exists(partPath))
        {
            existingBytes = new FileInfo(partPath).Length;
            if (expectedTotalBytes > 0 && existingBytes > expectedTotalBytes)
            {
                TryDelete(partPath);
                existingBytes = 0;
            }
            else if (expectedTotalBytes > 0 && existingBytes == expectedTotalBytes)
            {
                progress?.Report((existingBytes, expectedTotalBytes));
                return;
            }
        }

        using var resp = await SendWithValidatedRedirectsAsync(client, url, existingBytes, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            TryDelete(partPath);
            using var retryResp = await SendWithValidatedRedirectsAsync(client, url, 0, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            retryResp.EnsureSuccessStatusCode();
            await CopyResponseStreamToFileAsync(retryResp, partPath, append: false, 0, expectedTotalBytes, progress, cancellationToken);
            return;
        }

        resp.EnsureSuccessStatusCode();
        bool append = existingBytes > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
        long total = resp.Content.Headers.ContentLength is { } cl
            ? (append ? existingBytes + cl : cl)
            : expectedTotalBytes;

        await CopyResponseStreamToFileAsync(resp, partPath, append, append ? existingBytes : 0, total, progress, cancellationToken);
    }

    private static async Task<HttpResponseMessage> SendWithValidatedRedirectsAsync(
        HttpClient client,
        string initialUrl,
        long rangeStart,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var currentUrl = initialUrl;
        for (int hops = 0; hops < 6; hops++)
        {
            if (!UpdateManifestParser.IsSafeUpdateAssetUrl(currentUrl) && !IsSafeReleaseUrl(currentUrl))
            {
                throw new InvalidOperationException("Blocked update redirect to untrusted host.");
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            if (rangeStart > 0)
            {
                req.Headers.Range = new RangeHeaderValue(rangeStart, null);
            }

            var resp = await client.SendAsync(req, completionOption, cancellationToken);
            if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location is { } loc)
            {
                var nextUri = loc.IsAbsoluteUri ? loc : new Uri(new Uri(currentUrl), loc);
                currentUrl = nextUri.AbsoluteUri;
                resp.Dispose();
                continue;
            }

            return resp;
        }

        throw new InvalidOperationException("Too many redirects while fetching update asset.");
    }

    private static async Task CopyResponseStreamToFileAsync(
        HttpResponseMessage resp,
        string partPath,
        bool append,
        long initialReceived,
        long totalBytes,
        IProgress<(long ReceivedBytes, long TotalBytes)>? progress,
        CancellationToken cancellationToken)
    {
        await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken);
        await using var fs = new FileStream(
            partPath,
            append ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            useAsync: true);

        var buffer = new byte[81920];
        long received = initialReceived;
        int read;
        while ((read = await netStream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            received += read;
            progress?.Report((received, totalBytes));
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static bool IsNewerVersion(string currentRaw, string candidateRaw)
    {
        if (!TryParseSemVer(currentRaw, out var cur) || !TryParseSemVer(candidateRaw, out var cand))
        {
            return false;
        }

        return cand > cur;
    }

    private static bool TryParseSemVer(string raw, out Version version)
    {
        var clean = raw.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        return Version.TryParse(clean, out version!);
    }
}
