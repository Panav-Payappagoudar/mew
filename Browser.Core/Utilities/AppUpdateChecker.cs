using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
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
    bool HasVerifiedMetadata = false,
    bool IsAutoInstallSupported = false);

public sealed record UpdateDownloadVerificationResult(
    bool Succeeded,
    string? VerifiedInstallerPath,
    string ActualSha256,
    SignatureVerificationResult Signature,
    string StatusMessage);

public static class AppUpdateChecker
{
    public const string CurrentAppVersion = "1.4.10";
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

    public static bool IsAutomaticUpdateProvisioned(
        string? manifestPublicKeySpkiOverride = null,
        string? expectedPublisherSubjectOverride = null,
        string? expectedPublisherThumbprintOverride = null,
        bool? isMsixOverride = null)
    {
        if (isMsixOverride ?? UpdateManifestParser.IsPackagedMsix())
        {
            return false;
        }

        var pk = manifestPublicKeySpkiOverride ?? UpdateManifestParser.GetEmbeddedManifestPublicKeySpki();
        var subj = expectedPublisherSubjectOverride ?? UpdateManifestParser.GetEmbeddedPublisherSubject();
        var thumb = expectedPublisherThumbprintOverride ?? UpdateManifestParser.GetEmbeddedPublisherThumbprint();
        return !string.IsNullOrWhiteSpace(pk) &&
               (!string.IsNullOrWhiteSpace(subj) || !string.IsNullOrWhiteSpace(thumb));
    }

    public static Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        => CheckForUpdatesWithClientAsync(Client, LatestReleaseApiUrl, null, null, null, null, false, null, null, null, cancellationToken);

    public static async Task<UpdateCheckResult> CheckForUpdatesWithClientAsync(
        HttpClient httpClient,
        string releaseApiUrl,
        string? installedFlavorOverride = null,
        string? archOverride = null,
        string? currentVersionOverride = null,
        string? manifestPublicKeySpkiOverride = null,
        bool allowPrereleaseChannel = false,
        string? expectedPublisherSubjectOverride = null,
        string? expectedPublisherThumbprintOverride = null,
        bool? isMsixOverride = null,
        CancellationToken cancellationToken = default)
    {
        var currentVer = string.IsNullOrWhiteSpace(currentVersionOverride) ? CurrentAppVersion : currentVersionOverride.Trim();
        try
        {
            var json = await httpClient.GetStringAsync(releaseApiUrl, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = (root.GetProperty("tag_name").GetString() ?? currentVer).Trim();
            var rawUrl = root.GetProperty("html_url").GetString();
            var url = IsSafeReleaseUrl(rawUrl) ? rawUrl! : FallbackReleaseUrl;
            bool apiPrerelease = root.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True;

            if (apiPrerelease && !allowPrereleaseChannel)
            {
                return new UpdateCheckResult(
                    false,
                    currentVer,
                    currentVer,
                    FallbackReleaseUrl,
                    $"You are up to date ({currentVer}) on the stable channel.");
            }

            bool newer = IsNewerVersion(currentVer, tag);
            if (!newer)
            {
                return new UpdateCheckResult(
                    false,
                    currentVer,
                    tag,
                    url,
                    $"You are up to date ({currentVer})");
            }

            var flavor = installedFlavorOverride ?? UpdateManifestParser.DetectInstalledFlavor(isMsixOverride: isMsixOverride);
            if (string.Equals(flavor, "msix", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateCheckResult(
                    true,
                    currentVer,
                    tag,
                    url,
                    $"Update available: {tag} (MSIX package — update via Microsoft Store or download the .msix manually).",
                    IsAutoInstallSupported: false);
            }

            string? manifestUrl = null;
            string? manifestSigUrl = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                    var dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() : null;
                    if (!UpdateManifestParser.IsSafeUpdateAssetUrl(dl)) continue;

                    if (string.Equals(name, "update-manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        manifestUrl = dl;
                    }
                    else if (string.Equals(name, "update-manifest.json.sig", StringComparison.OrdinalIgnoreCase))
                    {
                        manifestSigUrl = dl;
                    }
                }
            }

            var pubKey = manifestPublicKeySpkiOverride ?? UpdateManifestParser.GetEmbeddedManifestPublicKeySpki();
            bool autoProvisioned = IsAutomaticUpdateProvisioned(
                pubKey,
                expectedPublisherSubjectOverride,
                expectedPublisherThumbprintOverride,
                isMsixOverride: false);

            if (!autoProvisioned)
            {
                return new UpdateCheckResult(
                    true,
                    currentVer,
                    tag,
                    url,
                    $"Update available: {tag} (current {currentVer}). In-app auto-install is disabled on unsigned community builds; open GitHub Releases and verify SHA256SUMS.txt.",
                    IsAutoInstallSupported: false);
            }

            if (string.IsNullOrWhiteSpace(manifestUrl) || string.IsNullOrWhiteSpace(manifestSigUrl))
            {
                return new UpdateCheckResult(
                    true,
                    currentVer,
                    tag,
                    url,
                    $"Update available: {tag}. Signed update manifest missing; automatic installation blocked.",
                    IsAutoInstallSupported: false);
            }

            UpdateManifest? manifest = null;
            UpdateManifestAsset? selectedAsset = null;
            bool hasVerifiedMeta = false;
            try
            {
                var manifestBytes = await GetBytesFollowingSafeRedirectsAsync(httpClient, manifestUrl, cancellationToken);
                var sigText = Encoding.UTF8.GetString(await GetBytesFollowingSafeRedirectsAsync(httpClient, manifestSigUrl, cancellationToken));

                if (!UpdateManifestParser.VerifyDetachedManifestSignature(manifestBytes, sigText, pubKey))
                {
                    return new UpdateCheckResult(
                        true,
                        currentVer,
                        tag,
                        url,
                        $"Update rejected: manifest signature verification failed for {tag}.",
                        IsAutoInstallSupported: false);
                }

                manifest = UpdateManifestParser.ParseJson(Encoding.UTF8.GetString(manifestBytes));
                if (manifest is null ||
                    (!allowPrereleaseChannel && manifest.Prerelease) ||
                    !string.Equals(manifest.Tag.Trim(), tag, StringComparison.Ordinal) ||
                    !IsNewerVersion(currentVer, manifest.Version))
                {
                    return new UpdateCheckResult(
                        true,
                        currentVer,
                        tag,
                        url,
                        $"Update rejected: signed manifest metadata did not match release channel or version ({tag}).",
                        IsAutoInstallSupported: false);
                }

                var arch = archOverride ?? UpdateManifestParser.GetCurrentArchitectureTag();
                selectedAsset = UpdateManifestParser.SelectBestAsset(manifest, flavor, arch);
                hasVerifiedMeta = selectedAsset is not null;
            }
            catch
            {
                hasVerifiedMeta = false;
            }

            var msg = hasVerifiedMeta && selectedAsset is not null
                ? $"Update available: {tag} (current {currentVer}) · Signed manifest verified: {selectedAsset.Name}"
                : $"Update available: {tag} (current {currentVer}) · No compatible verified installer found.";

            return new UpdateCheckResult(
                true,
                currentVer,
                tag,
                url,
                msg,
                manifest,
                selectedAsset,
                hasVerifiedMeta,
                hasVerifiedMeta);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false,
                currentVer,
                currentVer,
                FallbackReleaseUrl,
                $"Update check failed: {LogSanitizer.SanitizeTextForLog(ex.Message)}");
        }
    }

    public static string SanitizeStagingVersionSegment(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return "update";
        var trimmed = version.Trim().TrimStart('v', 'V');
        if (trimmed.Contains('/', StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal))
        {
            return "update";
        }

        var chars = new char[trimmed.Length];
        int n = 0;
        foreach (var ch in trimmed)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_')
            {
                chars[n++] = ch;
            }
        }
        var clean = new string(chars, 0, n).Trim('.');
        return string.IsNullOrWhiteSpace(clean) ? "update" : clean;
    }

    public static string EnsureRestrictedStagingDirectory(string directoryPath)
    {
        Directory.CreateDirectory(directoryPath);
        try
        {
            var dirInfo = new DirectoryInfo(directoryPath);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            var currentSid = WindowsIdentity.GetCurrent().User;
            if (currentSid is not null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    currentSid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
            }

            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
        }
        catch
        {
        }

        return directoryPath;
    }

    public static async Task<UpdateDownloadVerificationResult> DownloadAndVerifyUpdateAsync(
        UpdateManifestAsset asset,
        string stagingDirectory,
        bool requireAuthenticodeSignature = true,
        string? expectedPublisherSubject = null,
        string? expectedPublisherThumbprint = null,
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

        EnsureRestrictedStagingDirectory(stagingDirectory);
        var finalPath = Path.Combine(stagingDirectory, cleanName);
        var partPath = finalPath + ".part";

        try
        {
            await DownloadResumableFollowingSafeRedirectsAsync(client, asset.DownloadUrl, partPath, asset.SizeBytes, progress, cancellationToken);

            var initialCheck = await ValidateInstallerFileAsync(
                asset,
                partPath,
                requireAuthenticodeSignature,
                expectedPublisherSubject,
                expectedPublisherThumbprint,
                customSignatureVerifier,
                cancellationToken);

            if (!initialCheck.Succeeded)
            {
                TryDelete(partPath);
                return initialCheck;
            }

            File.Move(partPath, finalPath, overwrite: true);
            return initialCheck with { VerifiedInstallerPath = finalPath };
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

    public static Task<UpdateDownloadVerificationResult> RevalidateStagedInstallerForExecutionAsync(
        UpdateManifestAsset asset,
        string stagedPath,
        bool requireAuthenticodeSignature = true,
        string? expectedPublisherSubject = null,
        string? expectedPublisherThumbprint = null,
        Func<string, SignatureVerificationResult>? customSignatureVerifier = null,
        CancellationToken cancellationToken = default)
        => RevalidateAndLaunchStagedInstallerAsync(
            asset,
            stagedPath,
            launchAction: null,
            requireAuthenticodeSignature,
            expectedPublisherSubject,
            expectedPublisherThumbprint,
            customSignatureVerifier,
            cancellationToken);

    public static async Task<UpdateDownloadVerificationResult> RevalidateAndLaunchStagedInstallerAsync(
        UpdateManifestAsset asset,
        string stagedPath,
        Action<string>? launchAction,
        bool requireAuthenticodeSignature = true,
        string? expectedPublisherSubject = null,
        string? expectedPublisherThumbprint = null,
        Func<string, SignatureVerificationResult>? customSignatureVerifier = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stagedPath) || !File.Exists(stagedPath))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Staged file missing."),
                "Update rejected: staged installer file is missing.");
        }

        // Hold FileShare.Read across SHA-256 + Authenticode checks AND launch invocation to prevent TOCTOU swaps
        try
        {
            await using var readLock = new FileStream(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            var check = await ValidateInstallerFileAsync(
                asset,
                stagedPath,
                requireAuthenticodeSignature,
                expectedPublisherSubject,
                expectedPublisherThumbprint,
                customSignatureVerifier,
                cancellationToken);
            if (!check.Succeeded)
            {
                readLock.Close();
                TryDelete(stagedPath);
                return check;
            }

            if (launchAction is not null)
            {
                launchAction(stagedPath);
            }
            return check;
        }
        catch (Exception ex)
        {
            TryDelete(stagedPath);
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Pre-launch verification failed."),
                $"Update rejected prior to launch: {LogSanitizer.SanitizeTextForLog(ex.Message)}");
        }
    }

    private static async Task<UpdateDownloadVerificationResult> ValidateInstallerFileAsync(
        UpdateManifestAsset asset,
        string filePath,
        bool requireAuthenticodeSignature,
        string? expectedPublisherSubject,
        string? expectedPublisherThumbprint,
        Func<string, SignatureVerificationResult>? customSignatureVerifier,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists || fileInfo.Length == 0 || (asset.SizeBytes > 0 && fileInfo.Length != asset.SizeBytes))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                string.Empty,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "Package size mismatch."),
                $"Update rejected: file size ({(fileInfo.Exists ? fileInfo.Length : 0)} bytes) did not match manifest ({asset.SizeBytes} bytes).");
        }

        var actualSha256 = await UpdateManifestParser.ComputeFileSha256HexAsync(filePath, cancellationToken);
        if (!string.Equals(actualSha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                actualSha256,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "SHA-256 mismatch."),
                "Update rejected: SHA-256 verification failed. The file may be corrupted or tampered with.");
        }

        var effSubj = expectedPublisherSubject ?? UpdateManifestParser.GetEmbeddedPublisherSubject();
        var effThumb = expectedPublisherThumbprint ?? UpdateManifestParser.GetEmbeddedPublisherThumbprint();

        // Fail closed on production paths when a real Authenticode signature is required without a configured publisher pin
        if ((requireAuthenticodeSignature || asset.Signed) &&
            customSignatureVerifier is null &&
            string.IsNullOrWhiteSpace(effSubj) &&
            string.IsNullOrWhiteSpace(effThumb))
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                actualSha256,
                new SignatureVerificationResult(SignatureTrustStatus.UntrustedOrTampered, -1, "No pinned publisher identity configured."),
                "Update rejected: trusted publisher subject or certificate thumbprint pin is required.");
        }

        var sigResult = customSignatureVerifier is not null
            ? customSignatureVerifier(filePath)
            : AuthenticodeVerifier.VerifyFile(filePath, effSubj, effThumb);

        if (sigResult.Status == SignatureTrustStatus.UntrustedOrTampered)
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                actualSha256,
                sigResult,
                $"Update rejected: {sigResult.Summary}");
        }

        if ((requireAuthenticodeSignature || asset.Signed) && sigResult.Status != SignatureTrustStatus.Trusted)
        {
            return new UpdateDownloadVerificationResult(
                false,
                null,
                actualSha256,
                sigResult,
                $"Update rejected: trusted digital signature required ({sigResult.Summary}).");
        }

        return new UpdateDownloadVerificationResult(
            true,
            filePath,
            actualSha256,
            sigResult,
            $"Verified SHA-256 & {sigResult.Summary} ({Path.GetFileName(filePath)}).");
    }

    private static async Task<byte[]> GetBytesFollowingSafeRedirectsAsync(
        HttpClient client,
        string url,
        CancellationToken cancellationToken)
    {
        using var resp = await SendWithValidatedRedirectsAsync(client, url, rangeStart: 0, HttpCompletionOption.ResponseContentRead, cancellationToken);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(cancellationToken);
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
