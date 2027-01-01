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

    public static bool TryParseSignedKeyBridgeMessage(
        string? payload,
        string expectedNonce,
        out int virtualKey,
        out ShortcutModifiers modifiers,
        out bool isEditableFocused)
    {
        virtualKey = 0;
        modifiers = ShortcutModifiers.None;
        isEditableFocused = false;

        if (string.IsNullOrWhiteSpace(payload) ||
            string.IsNullOrWhiteSpace(expectedNonce) ||
            !payload.StartsWith("mew:key:", StringComparison.Ordinal))
        {
            return false;
        }

        // Format: mew:key:<nonce>:<vk>:<modsMask>:<0|1>
        var parts = payload.Split(':');
        if (parts.Length != 6 ||
            !string.Equals(parts[2], expectedNonce, StringComparison.Ordinal) ||
            !int.TryParse(parts[3], out int vk) ||
            vk <= 0 || vk > 255 ||
            !int.TryParse(parts[4], out int modMask) ||
            modMask < 0 || modMask > 7)
        {
            return false;
        }

        virtualKey = vk;
        modifiers = (ShortcutModifiers)modMask;
        isEditableFocused = parts[5] == "1";
        return true;
    }

    public static bool ShouldReadPersistedSitePermission(bool isPrivateWindow) => !isPrivateWindow;
}
