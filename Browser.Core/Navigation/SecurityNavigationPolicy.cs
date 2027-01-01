using System;
using System.Collections.Generic;

namespace Browser.Core.Navigation;

public static class SecurityNavigationPolicy
{
    private static readonly HashSet<string> BlockedExternalSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "ms-msdt", "search-ms", "shell", "smb", "jnlp", "hta", "javascript", "vbscript", "data", "ms-appinstaller"
    };

    public static bool IsBlockedExternalScheme(string? scheme)
        => !string.IsNullOrWhiteSpace(scheme) && BlockedExternalSchemes.Contains(scheme.Trim());

    public static bool ShouldBlockRendererFileNavigation(
        string? currentDocumentUrl,
        string? targetUrl,
        string? lastExplicitHostRequestedUrl,
        bool isRedirected)
    {
        if (string.IsNullOrWhiteSpace(targetUrl) ||
            !Uri.TryCreate(targetUrl, UriKind.Absolute, out var targetUri) ||
            !targetUri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Explicitly entered by user via Address Bar / Open File Picker / OS launch
        if (!isRedirected &&
            !string.IsNullOrWhiteSpace(lastExplicitHostRequestedUrl) &&
            Uri.TryCreate(lastExplicitHostRequestedUrl, UriKind.Absolute, out var hostUri) &&
            string.Equals(hostUri.AbsoluteUri, targetUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Block any http/https document navigating or redirecting into file://
        if (!string.IsNullOrWhiteSpace(currentDocumentUrl) &&
            Uri.TryCreate(currentDocumentUrl, UriKind.Absolute, out var currentUri) &&
            currentUri.Scheme is "http" or "https")
        {
            return true;
        }

        return isRedirected;
    }

    public static string? NormalizeOrigin(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        return $"{uri.Scheme}://{uri.Authority}";
    }

    public static bool IsAllowedTopLevelWebMessage(
        string? topLevelUrl,
        string? messageSourceUrl,
        string? payload)
    {
        if (payload is not ("mew:dirty:1" or "mew:dirty:0" or "mew:edit:1" or "mew:edit:0" or
                            "mew:gesture:back" or "mew:gesture:forward" or "mew:gesture:reload"))
        {
            return false;
        }

        var topOrigin = NormalizeOrigin(topLevelUrl);
        var msgOrigin = NormalizeOrigin(messageSourceUrl);
        return topOrigin is not null &&
               msgOrigin is not null &&
               string.Equals(topOrigin, msgOrigin, StringComparison.OrdinalIgnoreCase);
    }

    public static bool ShouldReadPersistedSitePermission(bool isPrivateWindow) => !isPrivateWindow;
}
