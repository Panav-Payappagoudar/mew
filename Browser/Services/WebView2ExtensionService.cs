using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Browser.Services;

public sealed record WebView2ExtensionManifestSummary(
    string Name,
    string Version,
    int ManifestVersion,
    IReadOnlyList<string> Permissions);

public sealed record InstalledWebView2ExtensionInfo(
    string Id,
    string Name,
    bool IsEnabled,
    CoreWebView2BrowserExtension Handle);

/// <summary>
/// Manages local unpacked Chromium/WebExtensions through WebView2's supported
/// CoreWebView2Profile APIs. Chrome Web Store CRX installation and toolbar
/// action popups are not supported by Evergreen WebView2.
/// </summary>
public static class WebView2ExtensionService
{
    public static bool TryInspectUnpackedManifest(
        string folderPath,
        out WebView2ExtensionManifestSummary? summary,
        out string? error)
    {
        summary = null;
        error = null;

        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            error = "Selected folder does not exist.";
            return false;
        }

        var folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (folderName.StartsWith('_'))
        {
            error = "WebView2 rejects extension folders whose name starts with '_'. Rename the folder and try again.";
            return false;
        }

        var manifestPath = Path.Combine(folderPath, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            error = "No manifest.json found in the selected folder. WebView2 requires an unpacked extension folder.";
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;
            string name = root.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? folderName) : folderName;
            string ver = root.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? "1.0") : "1.0";
            int mv = root.TryGetProperty("manifest_version", out var mvEl) && mvEl.TryGetInt32(out int mvVal) ? mvVal : 3;

            var perms = new List<string>();
            if (root.TryGetProperty("permissions", out var pEl) && pEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in pEl.EnumerateArray())
                {
                    if (p.GetString() is { Length: > 0 } ps) perms.Add(ps);
                }
            }
            if (root.TryGetProperty("host_permissions", out var hpEl) && hpEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var hp in hpEl.EnumerateArray())
                {
                    if (hp.GetString() is { Length: > 0 } hps) perms.Add(hps);
                }
            }

            summary = new WebView2ExtensionManifestSummary(name, ver, mv, perms);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Invalid manifest.json: {ex.Message}";
            return false;
        }
    }

    public static async Task<IReadOnlyList<InstalledWebView2ExtensionInfo>> GetInstalledAsync(CoreWebView2Profile? profile)
    {
        if (profile is null) return [];
        try
        {
            var list = await profile.GetBrowserExtensionsAsync();
            return list
                .Select(ext => new InstalledWebView2ExtensionInfo(ext.Id, ext.Name, ext.IsEnabled, ext))
                .ToList();
        }
        catch
        {
            return [];
        }
    }
}
