using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Browser.Core.Utilities;

/// <summary>
/// Discovers candidate website favicon URLs from HTML &lt;link&gt; tags and validates
/// downloaded raster image headers (PNG, ICO, JPEG, GIF, WebP) so HTML/SVG error pages
/// are never cached as broken bitmaps.
/// </summary>
public static partial class FaviconDiscovery
{
    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex LinkTagRegex();

    [GeneratedRegex(@"rel\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RelAttrRegex();

    [GeneratedRegex(@"href\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HrefAttrRegex();

    public static IReadOnlyList<string> ExtractCandidateIconUrls(string pageUrl, string? htmlHeadSnippet)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri) ||
            (pageUri.Scheme != Uri.UriSchemeHttp && pageUri.Scheme != Uri.UriSchemeHttps))
        {
            return results;
        }

        if (!string.IsNullOrWhiteSpace(htmlHeadSnippet))
        {
            // Prioritize explicit rel="icon" / "shortcut icon" before apple-touch-icon
            var primary = new List<string>();
            var secondary = new List<string>();

            foreach (Match m in LinkTagRegex().Matches(htmlHeadSnippet))
            {
                var tag = m.Value;
                var relMatch = RelAttrRegex().Match(tag);
                if (!relMatch.Success) continue;

                var relVal = FirstNonEmptyGroup(relMatch).ToLowerInvariant();
                var tokens = relVal.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                bool isStandardIcon = Array.Exists(tokens, t => t == "icon" || t == "shortcut");
                bool isAppleIcon = Array.Exists(tokens, t => t is "apple-touch-icon" or "apple-touch-icon-precomposed");
                if (!isStandardIcon && !isAppleIcon) continue;

                var hrefMatch = HrefAttrRegex().Match(tag);
                if (!hrefMatch.Success) continue;
                var href = System.Net.WebUtility.HtmlDecode(FirstNonEmptyGroup(hrefMatch).Trim());
                if (string.IsNullOrWhiteSpace(href) || href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Uri.TryCreate(pageUri, href, out var resolved) &&
                    (resolved.Scheme == Uri.UriSchemeHttp || resolved.Scheme == Uri.UriSchemeHttps))
                {
                    if (isStandardIcon) primary.Add(resolved.AbsoluteUri);
                    else secondary.Add(resolved.AbsoluteUri);
                }
            }

            foreach (var u in primary)
            {
                if (seen.Add(u)) results.Add(u);
            }
            foreach (var u in secondary)
            {
                if (seen.Add(u)) results.Add(u);
            }
        }

        var originFavicon = $"{pageUri.Scheme}://{pageUri.Authority}/favicon.ico";
        if (seen.Add(originFavicon))
        {
            results.Add(originFavicon);
        }

        return results;
    }

    public static bool IsSupportedRasterImageBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8) return false;

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return true;
        }

        // ICO / CUR: 00 00 01 00 or 00 00 02 00
        if (bytes[0] == 0x00 && bytes[1] == 0x00 && (bytes[2] == 0x01 || bytes[2] == 0x02) && bytes[3] == 0x00)
        {
            return true;
        }

        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return true;
        }

        // GIF: GIF87a / GIF89a
        if (bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8')
        {
            return true;
        }

        // WebP: RIFF....WEBP
        if (bytes.Length >= 12 &&
            bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            return true;
        }

        // BMP: BM
        if (bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            return true;
        }

        return false;
    }

    private static string FirstNonEmptyGroup(Match m)
    {
        for (int i = 1; i < m.Groups.Count; i++)
        {
            if (m.Groups[i].Success && !string.IsNullOrEmpty(m.Groups[i].Value))
            {
                return m.Groups[i].Value;
            }
        }
        return string.Empty;
    }
}
