using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Browser.Core.Utilities;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string StatusMessage);

public static class AppUpdateChecker
{
    public const string CurrentAppVersion = "1.3.0";
    public const string FallbackReleaseUrl = "https://github.com/Panav-Payappagoudar/mew/releases";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/Panav-Payappagoudar/mew/releases/latest";

    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    static AppUpdateChecker()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd($"MewBrowser/{CurrentAppVersion}");
    }

    public static bool IsSafeReleaseUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url) &&
               Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
               uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith("/Panav-Payappagoudar/mew/", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await Client.GetStringAsync(LatestReleaseApiUrl, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = (root.GetProperty("tag_name").GetString() ?? CurrentAppVersion).Trim();
            var rawUrl = root.GetProperty("html_url").GetString();
            var url = IsSafeReleaseUrl(rawUrl) ? rawUrl! : FallbackReleaseUrl;

            bool newer = IsNewerVersion(CurrentAppVersion, tag);
            var msg = newer
                ? $"Update available: {tag} (current {CurrentAppVersion})"
                : $"You are up to date ({CurrentAppVersion})";
            return new UpdateCheckResult(newer, CurrentAppVersion, tag, url, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false,
                CurrentAppVersion,
                CurrentAppVersion,
                FallbackReleaseUrl,
                $"Update check failed: {ex.Message}");
        }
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
