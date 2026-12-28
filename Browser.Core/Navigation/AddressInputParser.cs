using System;
using System.Net;
using System.Text.RegularExpressions;

namespace Browser.Core.Navigation;

public enum ParsedInputKind
{
    Empty,
    DirectUrl,
    SearchQuery,
    InternalUri
}

public sealed record ParsedAddressResult(
    ParsedInputKind Kind,
    string TargetUri,
    string DisplayText);

public static partial class AddressInputParser
{
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+\-.]*://", RegexOptions.Compiled)]
    private static partial Regex ExplicitSchemeRegex();

    [GeneratedRegex(@"^(localhost|127\.0\.0\.1|\[::1\])(:\d+)?(/.*)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex LocalhostRegex();

    [GeneratedRegex(@"^([a-zA-Z0-9-]+\.)+[a-zA-Z]{2,63}(:\d+)?([/?#].*)?$", RegexOptions.Compiled)]
    private static partial Regex DomainWithTldRegex();

    [GeneratedRegex(@"^(\d{1,3}\.){3}\d{1,3}(:\d+)?([/?#].*)?$", RegexOptions.Compiled)]
    private static partial Regex IPv4WithOptionalPortRegex();

    public static ParsedAddressResult Parse(
        string? rawInput,
        SearchEngineInfo searchEngine,
        bool preferHttps = true)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return new ParsedAddressResult(ParsedInputKind.Empty, string.Empty, string.Empty);
        }

        var trimmed = rawInput.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new ParsedAddressResult(ParsedInputKind.Empty, string.Empty, string.Empty);
        }

        // Explicit search prefix from Ctrl+K / Ctrl+E or manual "? query"
        if (trimmed.StartsWith("?", StringComparison.Ordinal))
        {
            var term = trimmed[1..].TrimStart();
            if (string.IsNullOrWhiteSpace(term))
            {
                return new ParsedAddressResult(ParsedInputKind.Empty, string.Empty, string.Empty);
            }

            var prefixSearchUrl = searchEngine.BuildSearchUrl(term);
            return new ParsedAddressResult(ParsedInputKind.SearchQuery, prefixSearchUrl, term);
        }

        // Explicit internal or browser-safe schemes
        if (trimmed.StartsWith("mew://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return new ParsedAddressResult(ParsedInputKind.InternalUri, trimmed, trimmed);
        }

        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase))
        {
            return new ParsedAddressResult(ParsedInputKind.DirectUrl, trimmed, trimmed);
        }

        // Local Windows file path like C:\...
        if (trimmed.Length >= 3 && char.IsLetter(trimmed[0]) && trimmed[1] == ':' &&
            (trimmed[2] == '\\' || trimmed[2] == '/'))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var fileUri))
            {
                return new ParsedAddressResult(ParsedInputKind.DirectUrl, fileUri.AbsoluteUri, trimmed);
            }
        }

        // Explicit http:// or https:// or other scheme://
        if (ExplicitSchemeRegex().IsMatch(trimmed))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var explicitUri))
            {
                var target = explicitUri.AbsoluteUri;
                // Optionally upgrade plain http:// non-local hosts? Wait: keep explicit http:// intact when user explicitly typed http://
                // so local dev sites or explicit http links still work. Auto-HTTPS applies when scheme is omitted.
                return new ParsedAddressResult(ParsedInputKind.DirectUrl, target, target);
            }
        }

        // Inputs containing spaces are search queries unless quoted URL etc.
        if (trimmed.Contains(' '))
        {
            var searchUrl = searchEngine.BuildSearchUrl(trimmed);
            return new ParsedAddressResult(ParsedInputKind.SearchQuery, searchUrl, trimmed);
        }

        // Localhost or loopback
        if (LocalhostRegex().IsMatch(trimmed))
        {
            var candidate = $"http://{trimmed}";
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var localUri))
            {
                return new ParsedAddressResult(ParsedInputKind.DirectUrl, localUri.AbsoluteUri, localUri.AbsoluteUri);
            }
        }

        // IPv4 address (e.g., 192.168.1.1:8080)
        if (IPv4WithOptionalPortRegex().IsMatch(trimmed))
        {
            var hostPart = trimmed.Split(['/', '?', '#', ':'], 2)[0];
            if (IPAddress.TryParse(hostPart, out _))
            {
                var candidate = $"http://{trimmed}";
                if (Uri.TryCreate(candidate, UriKind.Absolute, out var ipUri))
                {
                    return new ParsedAddressResult(ParsedInputKind.DirectUrl, ipUri.AbsoluteUri, ipUri.AbsoluteUri);
                }
            }
        }

        // Domain like github.com, docs.microsoft.com/en-us, etc.
        if (DomainWithTldRegex().IsMatch(trimmed))
        {
            var scheme = preferHttps ? "https://" : "http://";
            var candidate = $"{scheme}{trimmed}";
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var domainUri))
            {
                return new ParsedAddressResult(ParsedInputKind.DirectUrl, domainUri.AbsoluteUri, domainUri.AbsoluteUri);
            }
        }

        // Default fallback: search engine query
        var fallbackSearch = searchEngine.BuildSearchUrl(trimmed);
        return new ParsedAddressResult(ParsedInputKind.SearchQuery, fallbackSearch, trimmed);
    }

    public static string FormatDisplayUrl(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return string.Empty;
        }

        if (uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("mew://newtab", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return uri;
    }
}
