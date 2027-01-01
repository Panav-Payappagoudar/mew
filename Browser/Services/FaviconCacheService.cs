using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Utilities;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Browser.Services;

public sealed class FaviconCacheService
{
    private static readonly TimeSpan DiskCacheMaxAge = TimeSpan.FromDays(7);
    private static readonly HttpClient FaviconHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private readonly AppPaths _paths;
    private readonly LruCache<string, ImageSource> _cache = new(48);

    static FaviconCacheService()
    {
        FaviconHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"MewBrowser/{AppUpdateChecker.CurrentAppVersion}");
    }

    public FaviconCacheService(AppPaths paths)
    {
        _paths = paths;
    }

    public bool TryGetCached(string? faviconUri, out ImageSource? image)
    {
        if (string.IsNullOrWhiteSpace(faviconUri))
        {
            image = null;
            return false;
        }

        return _cache.TryGetValue(faviconUri, out image!);
    }

    public async Task<ImageSource?> TryLoadFromDiskAsync(string? faviconUri, bool ignoreExpiration = false)
    {
        if (string.IsNullOrWhiteSpace(faviconUri))
        {
            return null;
        }

        if (_cache.TryGetValue(faviconUri, out var cached))
        {
            return cached;
        }

        var path = GetCacheFilePath(faviconUri);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (!ignoreExpiration && (DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(path)) > DiskCacheMaxAge)
            {
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(path);
            if (!FaviconDiscovery.IsSupportedRasterImageBytes(bytes))
            {
                try { File.Delete(path); } catch { }
                return null;
            }

            return await DecodeAndCacheBytesInternalAsync(faviconUri, bytes, persistToDisk: false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<(ImageSource? Image, string? ResolvedFaviconUrl)> FetchSiteFaviconAsync(
        string pageUrl,
        string? knownFaviconUrl = null,
        CancellationToken cancellationToken = default)
    {
        // Try fast memory / fresh disk cache first
        var keyToCheck = !string.IsNullOrWhiteSpace(knownFaviconUrl) ? knownFaviconUrl : pageUrl;
        if (TryGetCached(keyToCheck, out var memCached))
        {
            return (memCached, knownFaviconUrl);
        }
        if (await TryLoadFromDiskAsync(keyToCheck) is { } diskCached)
        {
            return (diskCached, knownFaviconUrl);
        }

        string? headHtml = null;
        try
        {
            using var resp = await FaviconHttpClient.GetAsync(pageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (resp.IsSuccessStatusCode &&
                resp.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true)
            {
                await using var net = await resp.Content.ReadAsStreamAsync(cancellationToken);
                var buf = new byte[64 * 1024];
                int total = 0;
                int read;
                while (total < buf.Length && (read = await net.ReadAsync(buf.AsMemory(total, buf.Length - total), cancellationToken)) > 0)
                {
                    total += read;
                }
                headHtml = Encoding.UTF8.GetString(buf, 0, total);
            }
        }
        catch
        {
        }

        var candidates = FaviconDiscovery.ExtractCandidateIconUrls(pageUrl, headHtml);
        if (!string.IsNullOrWhiteSpace(knownFaviconUrl) &&
            Uri.TryCreate(knownFaviconUrl, UriKind.Absolute, out var knownUri) &&
            (knownUri.Scheme == Uri.UriSchemeHttp || knownUri.Scheme == Uri.UriSchemeHttps))
        {
            var merged = new System.Collections.Generic.List<string> { knownUri.AbsoluteUri };
            foreach (var c in candidates)
            {
                if (!string.Equals(c, knownUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                {
                    merged.Add(c);
                }
            }
            candidates = merged;
        }

        foreach (var candidateUrl in candidates)
        {
            try
            {
                using var iconResp = await FaviconHttpClient.GetAsync(candidateUrl, cancellationToken);
                if (!iconResp.IsSuccessStatusCode) continue;
                var bytes = await iconResp.Content.ReadAsByteArrayAsync(cancellationToken);
                if (bytes.Length == 0 || bytes.Length > 256 * 1024 || !FaviconDiscovery.IsSupportedRasterImageBytes(bytes))
                {
                    continue;
                }

                var img = await DecodeAndCacheBytesInternalAsync(candidateUrl, bytes, persistToDisk: true);
                if (img is not null)
                {
                    _cache.Set(pageUrl, img);
                    PersistBytesToDiskBackground(pageUrl, bytes);
                    return (img, candidateUrl);
                }
            }
            catch
            {
            }
        }

        return (null, null);
    }

    public async Task<ImageSource?> DecodeAndCacheAsync(string faviconUri, IRandomAccessStream? stream, bool persistToDisk = true)
    {
        if (string.IsNullOrWhiteSpace(faviconUri) || stream is null || stream.Size == 0)
        {
            return null;
        }

        if (_cache.TryGetValue(faviconUri, out var existing))
        {
            return existing;
        }

        try
        {
            stream.Seek(0);
            byte[] rawBytes;
            using (var ms = new MemoryStream())
            {
                var netStream = stream.AsStreamForRead();
                await netStream.CopyToAsync(ms);
                rawBytes = ms.ToArray();
            }

            if (rawBytes.Length == 0 || !FaviconDiscovery.IsSupportedRasterImageBytes(rawBytes))
            {
                return null;
            }

            return await DecodeAndCacheBytesInternalAsync(faviconUri, rawBytes, persistToDisk);
        }
        catch
        {
            return null;
        }
    }

    private async Task<ImageSource?> DecodeAndCacheBytesInternalAsync(string cacheKey, byte[] rawBytes, bool persistToDisk)
    {
        using var imageStream = new MemoryStream(rawBytes);
        var bitmap = new BitmapImage
        {
            DecodePixelWidth = 32,
            DecodePixelHeight = 32
        };
        await bitmap.SetSourceAsync(imageStream.AsRandomAccessStream());
        _cache.Set(cacheKey, bitmap);

        if (persistToDisk && rawBytes.Length <= 256 * 1024)
        {
            PersistBytesToDiskBackground(cacheKey, rawBytes);
        }

        return bitmap;
    }

    private void PersistBytesToDiskBackground(string cacheKey, byte[] rawBytes)
    {
        var filePath = GetCacheFilePath(cacheKey);
        _ = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(_paths.FaviconsDirectory);
                await File.WriteAllBytesAsync(filePath, rawBytes);
            }
            catch
            {
            }
        });
    }

    public void Clear()
    {
        _cache.Clear();
        try
        {
            if (Directory.Exists(_paths.FaviconsDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(_paths.FaviconsDirectory, "*.png"))
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
        }
    }

    private string GetCacheFilePath(string faviconUri)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(faviconUri));
        var hex = Convert.ToHexString(hash.AsSpan(0, 16));
        return Path.Combine(_paths.FaviconsDirectory, $"{hex}.png");
    }
}
