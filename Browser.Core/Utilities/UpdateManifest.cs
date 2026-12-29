using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Browser.Core.Utilities;

public sealed class UpdateManifest
{
    [JsonPropertyName("tag")]
    public string Tag { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("publishedUtc")]
    public DateTimeOffset PublishedUtc { get; set; }

    [JsonPropertyName("assets")]
    public List<UpdateManifestAsset> Assets { get; set; } = [];
}

public sealed class UpdateManifestAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("flavor")]
    public string Flavor { get; set; } = string.Empty;

    [JsonPropertyName("arch")]
    public string Arch { get; set; } = string.Empty;

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("signed")]
    public bool Signed { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = string.Empty;
}

public static class UpdateManifestParser
{
    private const int AppModelErrorNoPackage = 15700;

    public static string? GetEmbeddedManifestPublicKeySpki()
        => GetAssemblyMetadataValue("MewManifestPublicKeySpki");

    public static string? GetEmbeddedPublisherSubject()
        => GetAssemblyMetadataValue("MewPublisherSubject");

    public static string? GetEmbeddedPublisherThumbprint()
        => GetAssemblyMetadataValue("MewPublisherThumbprint");

    private static string? GetAssemblyMetadataValue(string key)
    {
        var attrs = typeof(UpdateManifestParser).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        var match = attrs.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.Ordinal));
        return string.IsNullOrWhiteSpace(match?.Value) ? null : match.Value.Trim();
    }

    public static bool VerifyDetachedManifestSignature(
        byte[] manifestBytes,
        string? signatureBase64,
        string? publicKeySpkiBase64)
    {
        if (manifestBytes is not { Length: > 0 } ||
            string.IsNullOrWhiteSpace(signatureBase64) ||
            string.IsNullOrWhiteSpace(publicKeySpkiBase64))
        {
            return false;
        }

        try
        {
            var sigBytes = Convert.FromBase64String(signatureBase64.Trim());
            var keyBytes = Convert.FromBase64String(publicKeySpkiBase64.Trim());
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
            return ecdsa.VerifyData(manifestBytes, sigBytes, HashAlgorithmName.SHA256);
        }
        catch
        {
            return false;
        }
    }

    public static UpdateManifest? ParseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json);
            if (manifest is null ||
                string.IsNullOrWhiteSpace(manifest.Tag) ||
                string.IsNullOrWhiteSpace(manifest.Version) ||
                manifest.Assets.Count == 0)
            {
                return null;
            }
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return map;

        foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawLine.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && IsValidSha256Hex(parts[0]))
            {
                var fileName = parts[^1].TrimStart('*');
                map[fileName] = parts[0].ToLowerInvariant();
            }
        }
        return map;
    }

    public static bool IsValidSha256Hex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Trim().Length != 64) return false;
        foreach (var ch in hex.Trim())
        {
            bool ok = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
            if (!ok) return false;
        }
        return true;
    }

    public static bool IsPackagedMsix()
    {
        try
        {
            int length = 0;
            int rc = GetCurrentPackageFullName(ref length, null);
            return rc != AppModelErrorNoPackage && length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static string DetectInstalledFlavor(string? baseDirectory = null, bool? isMsixOverride = null)
    {
        if (isMsixOverride ?? IsPackagedMsix())
        {
            return "msix";
        }

        var dir = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return File.Exists(Path.Combine(dir, "coreclr.dll")) ? "standalone" : "lightweight";
    }

    public static string GetCurrentArchitectureTag() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        _ => "x64"
    };

    public static UpdateManifestAsset? SelectBestAsset(
        UpdateManifest manifest,
        string flavor,
        string arch)
    {
        // MSIX packages are never updated by launching an Inno Setup .exe installer
        if (string.Equals(flavor, "msix", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var exact = manifest.Assets.FirstOrDefault(a =>
            string.Equals(a.Flavor, flavor, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Arch, arch, StringComparison.OrdinalIgnoreCase) &&
            IsSafeUpdateAssetUrl(a.DownloadUrl) &&
            IsValidSha256Hex(a.Sha256));

        if (exact is not null) return exact;

        // Safe fallback for unpackaged installs: standalone works on both standalone and lightweight machines of matching arch
        return manifest.Assets.FirstOrDefault(a =>
            string.Equals(a.Flavor, "standalone", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Arch, arch, StringComparison.OrdinalIgnoreCase) &&
            IsSafeUpdateAssetUrl(a.DownloadUrl) &&
            IsValidSha256Hex(a.Sha256));
    }

    public static bool IsSafeUpdateAssetUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsolutePath.StartsWith("/Panav-Payappagoudar/mew/releases/", StringComparison.OrdinalIgnoreCase);
        }

        return uri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<string> ComputeFileSha256HexAsync(string filePath, CancellationToken cancellationToken = default)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);
}
