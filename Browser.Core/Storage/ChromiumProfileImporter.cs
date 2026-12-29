using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Browser.Core.Storage;

public sealed record DetectedChromiumProfile(
    string BrowserName,
    string ProfileDirectoryName,
    string ProfilePath,
    bool HasBookmarks,
    bool HasHistory);

public sealed record ChromiumImportSummary(
    string BrowserName,
    string ProfileDirectoryName,
    int BookmarksImported,
    int HistoryImported);

/// <summary>
/// Non-destructive, read-only importer for local Google Chrome and Microsoft Edge profiles.
/// Copies History SQLite databases to temporary files before opening so running browsers do not cause lock errors.
/// </summary>
public static class ChromiumProfileImporter
{
    public static IReadOnlyList<DetectedChromiumProfile> DetectAvailableProfiles(string? localAppDataOverride = null)
    {
        var localAppData = string.IsNullOrWhiteSpace(localAppDataOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppDataOverride;

        var sources = new (string Name, string UserDataPath)[]
        {
            ("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data")),
            ("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data"))
        };

        var results = new List<DetectedChromiumProfile>();
        string[] candidateProfiles = ["Default", "Profile 1", "Profile 2", "Profile 3"];

        foreach (var (browserName, root) in sources)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var profName in candidateProfiles)
            {
                var profPath = Path.Combine(root, profName);
                if (!Directory.Exists(profPath)) continue;

                bool hasBm = File.Exists(Path.Combine(profPath, "Bookmarks"));
                bool hasHist = File.Exists(Path.Combine(profPath, "History"));
                if (hasBm || hasHist)
                {
                    results.Add(new DetectedChromiumProfile(browserName, profName, profPath, hasBm, hasHist));
                }
            }
        }

        return results;
    }

    public static ChromiumImportSummary ImportFromProfileDirectory(
        string browserName,
        string profileDirectoryName,
        string profilePath,
        BookmarkStore bookmarkStore,
        HistoryStore historyStore,
        bool importBookmarks = true,
        bool importHistory = true,
        int maxHistoryEntries = 500)
    {
        int bmCount = 0;
        int histCount = 0;

        var bookmarksFile = Path.Combine(profilePath, "Bookmarks");
        if (importBookmarks && File.Exists(bookmarksFile))
        {
            bmCount = ImportBookmarksJson(File.ReadAllText(bookmarksFile), bookmarkStore);
        }

        var historyFile = Path.Combine(profilePath, "History");
        if (importHistory && File.Exists(historyFile))
        {
            histCount = ImportHistoryDatabaseCopy(historyFile, historyStore, maxHistoryEntries);
        }

        return new ChromiumImportSummary(browserName, profileDirectoryName, bmCount, histCount);
    }

    public static int ImportBookmarksJson(string json, BookmarkStore bookmarkStore)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;

        int imported = 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("roots", out var roots))
            {
                return 0;
            }

            if (roots.TryGetProperty("bookmark_bar", out var bar))
            {
                imported += TraverseBookmarkNode(bar, "Bookmarks Bar", isBarRoot: true, bookmarkStore);
            }
            if (roots.TryGetProperty("other", out var other))
            {
                imported += TraverseBookmarkNode(other, "Bookmarks", isBarRoot: false, bookmarkStore);
            }
            if (roots.TryGetProperty("synced", out var synced))
            {
                imported += TraverseBookmarkNode(synced, "Imported", isBarRoot: false, bookmarkStore);
            }
        }
        catch
        {
        }

        return imported;
    }

    private static int TraverseBookmarkNode(
        JsonElement node,
        string currentFolder,
        bool isBarRoot,
        BookmarkStore store)
    {
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        int count = 0;
        foreach (var child in children.EnumerateArray())
        {
            var type = child.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
            var name = child.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;

            if (string.Equals(type, "url", StringComparison.OrdinalIgnoreCase))
            {
                var url = child.TryGetProperty("url", out var urlEl) ? urlEl.GetString() : null;
                if (IsSafeImportUrl(url))
                {
                    store.Upsert(
                        string.IsNullOrWhiteSpace(name) ? url! : name!,
                        url!,
                        folder: currentFolder,
                        showOnBar: isBarRoot);
                    count++;
                }
            }
            else if (string.Equals(type, "folder", StringComparison.OrdinalIgnoreCase))
            {
                var subName = string.IsNullOrWhiteSpace(name) ? "Folder" : name.Trim().Replace('/', '-');
                var nextFolder = currentFolder == "Bookmarks"
                    ? subName
                    : $"{currentFolder}/{subName}";
                store.CreateFolder(nextFolder);
                count += TraverseBookmarkNode(child, nextFolder, isBarRoot: false, store);
            }
        }

        return count;
    }

    private static int ImportHistoryDatabaseCopy(string historyFilePath, HistoryStore historyStore, int maxEntries)
    {
        var tempCopy = Path.Combine(Path.GetTempPath(), $"mew_hist_import_{Guid.NewGuid():N}.db");
        try
        {
            using (var src = new FileStream(historyFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(tempCopy, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = tempCopy,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using var conn = new SqliteConnection(cs);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT url, title, last_visit_time FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", Math.Clamp(maxEntries, 1, 2000));

            var batch = new List<(string Url, string Title, DateTimeOffset LastVisitedUtc)>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var url = r.GetString(0);
                var title = r.IsDBNull(1) ? url : r.GetString(1);
                long webkitMicros = r.IsDBNull(2) ? 0 : r.GetInt64(2);
                if (IsSafeImportUrl(url))
                {
                    DateTimeOffset visitedUtc = ConvertWebKitTimestamp(webkitMicros);
                    batch.Add((url, string.IsNullOrWhiteSpace(title) ? url : title, visitedUtc));
                }
            }
            return batch.Count == 0 ? 0 : historyStore.BatchImportVisits(batch);
        }
        catch
        {
            return 0;
        }
        finally
        {
            try { if (File.Exists(tempCopy)) File.Delete(tempCopy); } catch { }
        }
    }

    private static DateTimeOffset ConvertWebKitTimestamp(long webkitMicros)
    {
        if (webkitMicros <= 0)
        {
            return DateTimeOffset.UtcNow;
        }

        try
        {
            // Chromium stores microseconds since 1601-01-01 UTC; 1 microsecond = 10 FileTime ticks
            long ticks = webkitMicros * 10L;
            var epoch = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var maxSafeTicks = (DateTimeOffset.UtcNow.AddDays(1) - epoch).Ticks;
            if (ticks <= 0 || ticks > maxSafeTicks)
            {
                return DateTimeOffset.UtcNow;
            }
            return epoch.AddTicks(ticks);
        }
        catch
        {
            return DateTimeOffset.UtcNow;
        }
    }

    private static bool IsSafeImportUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url) &&
               Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               uri.Scheme is "http" or "https";
    }
}
