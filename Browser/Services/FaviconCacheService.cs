using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Utilities;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Browser.Services;

public sealed class FaviconCacheService
{
    private readonly AppPaths _paths;
    private readonly LruCache<string, ImageSource> _cache = new(64);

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

    public async Task<ImageSource?> TryLoadFromDiskAsync(string? faviconUri)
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
            var bytes = await File.ReadAllBytesAsync(path);
            if (bytes.Length == 0) return null;

            using var ms = new MemoryStream(bytes);
            var ras = ms.AsRandomAccessStream();
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 32,
                DecodePixelHeight = 32
            };
            await bitmap.SetSourceAsync(ras);
            _cache.Set(faviconUri, bitmap);
            return bitmap;
        }
        catch
        {
            return null;
        }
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

            if (rawBytes.Length == 0)
            {
                return null;
            }

            using var imageStream = new MemoryStream(rawBytes);
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 32,
                DecodePixelHeight = 32
            };
            await bitmap.SetSourceAsync(imageStream.AsRandomAccessStream());
            _cache.Set(faviconUri, bitmap);

            if (persistToDisk && rawBytes.Length <= 256 * 1024)
            {
                var filePath = GetCacheFilePath(faviconUri);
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

            return bitmap;
        }
        catch
        {
            return null;
        }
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
