using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Browser.Core.Utilities;

/// <summary>
/// Sanitizes URLs, file paths, exception text, and tab labels before writing to local diagnostic logs
/// so private-browsing activity, OAuth query tokens, and local usernames are never persisted.
/// </summary>
public static partial class LogSanitizer
{
    [GeneratedRegex(@"(?:view-source:)?(?:https?|wss?|ftp|file)://[^\s""'<>]*[^\s""'<>,.;:)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex EmbeddedUrlRegex();

    [GeneratedRegex(@"\\\\[^\s\\""'<>|*?]+\\(?:[^\r\n\\""'<>|*?]+\\)*[^\r\n\s""'<>|*?]+", RegexOptions.Compiled)]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\r\n\\""'<>|*?]+\\)*[^\r\n\s""'<>|*?]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex WindowsDrivePathRegex();

    public static string SanitizeUrlForLog(string? url, bool isPrivate = false)
    {
        if (isPrivate)
        {
            return "[redacted-private]";
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return "[empty]";
        }

        var trimmed = url.Trim();
        if (trimmed.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase))
        {
            return "view-source:" + SanitizeUrlForLog(trimmed["view-source:".Length..], isPrivate: false);
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("ws", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase))
            {
                return $"{uri.Scheme.ToLowerInvariant()}://{uri.Authority}";
            }

            if (uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
            {
                return "file://[local-file]";
            }

            if (uri.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("mew", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Split('?', '#')[0];
            }

            return $"{uri.Scheme.ToLowerInvariant()}:[redacted]";
        }

        return "[redacted-non-uri]";
    }

    public static string SanitizeFileExtensionForLog(string? pathOrFileName, bool isPrivate = false)
    {
        if (isPrivate)
        {
            return "[redacted-private]";
        }

        if (string.IsNullOrWhiteSpace(pathOrFileName))
        {
            return "[none]";
        }

        var ext = Path.GetExtension(pathOrFileName.Trim());
        return string.IsNullOrWhiteSpace(ext) ? "[no-ext]" : $"ext:{ext.ToLowerInvariant()}";
    }

    public static string SanitizeTextForLog(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var scrubbedUrls = EmbeddedUrlRegex().Replace(text, m => SanitizeUrlForLog(m.Value, isPrivate: false));
        var scrubbedUnc = UncPathRegex().Replace(scrubbedUrls, "[redacted-unc-path]");
        return WindowsDrivePathRegex().Replace(scrubbedUnc, "[redacted-local-path]");
    }
}
