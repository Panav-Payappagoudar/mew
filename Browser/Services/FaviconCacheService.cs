using System;
using System.IO;
using System.Threading.Tasks;
using Browser.Core.Utilities;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Browser.Services;

public sealed class FaviconCacheService
{
    private readonly LruCache<string, ImageSource> _cache = new(64);

    public bool TryGetCached(string? faviconUri, out ImageSource? image)
    {
        if (string.IsNullOrWhiteSpace(faviconUri))
        {
            image = null;
            return false;
        }

        return _cache.TryGetValue(faviconUri, out image!);
    }

    public async Task<ImageSource?> DecodeAndCacheAsync(string faviconUri, IRandomAccessStream? stream)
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
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 32,
                DecodePixelHeight = 32
            };
            await bitmap.SetSourceAsync(stream);
            _cache.Set(faviconUri, bitmap);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public void Clear() => _cache.Clear();
}
