using System;

namespace Browser.Core.Navigation;

public enum PopupDisposition
{
    BlockUnsolicited,
    OpenTab,
    OpenPopupWindow
}

public static class PopupPolicy
{
    public const string PermissionKind = "Popups";

    public static string? TryExtractOrigin(string? url)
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

    public static PopupDisposition Evaluate(
        bool isUserInitiated,
        bool hasExplicitPopupFeatures,
        string? savedPermissionDecision)
    {
        if (string.Equals(savedPermissionDecision, "Deny", StringComparison.OrdinalIgnoreCase))
        {
            return PopupDisposition.BlockUnsolicited;
        }

        if (!isUserInitiated &&
            !string.Equals(savedPermissionDecision, "Allow", StringComparison.OrdinalIgnoreCase))
        {
            return PopupDisposition.BlockUnsolicited;
        }

        return hasExplicitPopupFeatures
            ? PopupDisposition.OpenPopupWindow
            : PopupDisposition.OpenTab;
    }
}
