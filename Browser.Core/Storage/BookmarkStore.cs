using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Browser.Core.Storage;

public sealed record BookmarkEntry(
    Guid Id,
    string Title,
    string Url,
    string Folder,
    string? FaviconUrl,
    DateTimeOffset CreatedUtc,
    int OrderIndex = 0,
    bool ShowOnBar = false);

public sealed class BookmarkStore
{
    private readonly SqliteDatabase _db;
    private bool? _hasV2Columns;

    public BookmarkStore(SqliteDatabase db)
    {
        _db = db;
    }

    private bool HasV2Schema(SqliteConnection conn)
    {
        if (_hasV2Columns is true)
        {
            return true;
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info(bookmarks);";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (string.Equals(r.GetString(1), "show_on_bar", StringComparison.OrdinalIgnoreCase))
            {
                _hasV2Columns = true;
                return true;
            }
        }
        return false;
    }

    public IReadOnlyList<BookmarkEntry> GetAll(string? query = null, string? folderFilter = null)
    {
        using var conn = _db.CreateConnection();
        bool v2 = HasV2Schema(conn);
        using var cmd = conn.CreateCommand();

        var cols = v2
            ? "id, title, url, folder, favicon_url, created_utc, order_index, show_on_bar"
            : "id, title, url, folder, favicon_url, created_utc, 0, 0";
        var orderBy = v2
            ? "ORDER BY order_index ASC, created_utc DESC"
            : "ORDER BY created_utc DESC";

        var clauses = new List<string>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            clauses.Add("(title LIKE $q OR url LIKE $q OR folder LIKE $q)");
            cmd.Parameters.AddWithValue("$q", $"%{query.Trim()}%");
        }
        if (!string.IsNullOrWhiteSpace(folderFilter) &&
            !string.Equals(folderFilter, "All Folders", StringComparison.OrdinalIgnoreCase))
        {
            clauses.Add("(folder = $f OR folder LIKE $fPrefix)");
            var trimmedFolder = folderFilter.Trim().Trim('/');
            cmd.Parameters.AddWithValue("$f", trimmedFolder);
            cmd.Parameters.AddWithValue("$fPrefix", trimmedFolder + "/%");
        }

        string where = clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : string.Empty;
        string limit = string.IsNullOrWhiteSpace(query) ? string.Empty : "LIMIT 200";
        cmd.CommandText = $"SELECT {cols} FROM bookmarks {where} {orderBy} {limit}";

        var list = new List<BookmarkEntry>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadEntry(reader));
        }

        return list;
    }

    public IReadOnlyList<BookmarkEntry> GetToolbarBookmarks()
    {
        using var conn = _db.CreateConnection();
        bool v2 = HasV2Schema(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = v2
            ? """
              SELECT id, title, url, folder, favicon_url, created_utc, order_index, show_on_bar
              FROM bookmarks
              WHERE show_on_bar = 1 OR LOWER(folder) = 'bookmarks bar'
              ORDER BY order_index ASC, created_utc ASC
              """
            : """
              SELECT id, title, url, folder, favicon_url, created_utc, 0, 0
              FROM bookmarks
              WHERE LOWER(folder) = 'bookmarks bar'
              ORDER BY created_utc ASC
              """;

        var list = new List<BookmarkEntry>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadEntry(reader));
        }
        return list;
    }

    public IReadOnlyList<string> GetFolders()
    {
        using var conn = _db.CreateConnection();
        bool v2 = HasV2Schema(conn);
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bookmarks",
            "Bookmarks Bar"
        };

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT DISTINCT folder FROM bookmarks WHERE length(trim(folder)) > 0";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                AddHierarchyPaths(set, r.GetString(0));
            }
        }

        if (v2)
        {
            using var cmd2 = conn.CreateCommand();
            cmd2.CommandText = "SELECT path FROM bookmark_folders";
            using var r2 = cmd2.ExecuteReader();
            while (r2.Read())
            {
                AddHierarchyPaths(set, r2.GetString(0));
            }
        }

        return set.ToList();
    }

    public void CreateFolder(string folderPath)
    {
        var normalized = NormalizeFolderPath(folderPath);
        if (string.IsNullOrWhiteSpace(normalized)) return;

        using var conn = _db.CreateConnection();
        if (!HasV2Schema(conn)) return;

        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO bookmark_folders (path, created_utc)
            VALUES ($p, $ts)
            ON CONFLICT(path) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$p", normalized);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public bool IsBookmarked(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM bookmarks WHERE url = $u LIMIT 1";
        cmd.Parameters.AddWithValue("$u", url.Trim());
        return cmd.ExecuteScalar() is not null;
    }

    public BookmarkEntry Upsert(
        string title,
        string url,
        string folder = "Bookmarks",
        string? faviconUrl = null,
        bool showOnBar = false)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var cleanUrl = url.Trim();
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? cleanUrl : title.Trim();
        var cleanFolder = NormalizeFolderPath(folder);
        bool effectiveBar = showOnBar || cleanFolder.Equals("Bookmarks Bar", StringComparison.OrdinalIgnoreCase);

        using var conn = _db.CreateConnection();
        bool v2 = HasV2Schema(conn);
        if (v2)
        {
            CreateFolder(cleanFolder);
        }

        int orderIndex = 0;
        if (v2)
        {
            using var maxCmd = conn.CreateCommand();
            maxCmd.CommandText = "SELECT COALESCE(MAX(order_index), -1) + 1 FROM bookmarks WHERE folder = $f";
            maxCmd.Parameters.AddWithValue("$f", cleanFolder);
            orderIndex = Convert.ToInt32(maxCmd.ExecuteScalar());
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = v2
            ? """
              INSERT INTO bookmarks (id, title, url, folder, favicon_url, created_utc, order_index, show_on_bar)
              VALUES ($id, $t, $u, $f, $fav, $c, $ord, $bar)
              ON CONFLICT(url) DO UPDATE SET
                  title = excluded.title,
                  folder = excluded.folder,
                  favicon_url = COALESCE(excluded.favicon_url, bookmarks.favicon_url),
                  show_on_bar = CASE WHEN excluded.show_on_bar = 1 THEN 1 ELSE bookmarks.show_on_bar END;
              """
            : """
              INSERT INTO bookmarks (id, title, url, folder, favicon_url, created_utc)
              VALUES ($id, $t, $u, $f, $fav, $c)
              ON CONFLICT(url) DO UPDATE SET
                  title = excluded.title,
                  folder = excluded.folder,
                  favicon_url = COALESCE(excluded.favicon_url, bookmarks.favicon_url);
              """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", cleanTitle);
        cmd.Parameters.AddWithValue("$u", cleanUrl);
        cmd.Parameters.AddWithValue("$f", cleanFolder);
        cmd.Parameters.AddWithValue("$fav", (object?)faviconUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$c", now.ToString("O"));
        if (v2)
        {
            cmd.Parameters.AddWithValue("$ord", orderIndex);
            cmd.Parameters.AddWithValue("$bar", effectiveBar ? 1 : 0);
        }
        cmd.ExecuteNonQuery();

        return new BookmarkEntry(id, cleanTitle, cleanUrl, cleanFolder, faviconUrl, now, orderIndex, effectiveBar);
    }

    public bool UpdateBookmark(Guid id, string title, string url, string folder, bool showOnBar)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var cleanUrl = url.Trim();
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? cleanUrl : title.Trim();
        var cleanFolder = NormalizeFolderPath(folder);

        using var conn = _db.CreateConnection();
        bool v2 = HasV2Schema(conn);
        if (v2)
        {
            CreateFolder(cleanFolder);
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = v2
            ? """
              UPDATE bookmarks
              SET title = $t, url = $u, folder = $f, show_on_bar = $bar
              WHERE id = $id
              """
            : "UPDATE bookmarks SET title = $t, url = $u, folder = $f WHERE id = $id";
        cmd.Parameters.AddWithValue("$t", cleanTitle);
        cmd.Parameters.AddWithValue("$u", cleanUrl);
        cmd.Parameters.AddWithValue("$f", cleanFolder);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        if (v2)
        {
            cmd.Parameters.AddWithValue("$bar", showOnBar ? 1 : 0);
        }

        try
        {
            return cmd.ExecuteNonQuery() > 0;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public void MoveToFolder(Guid id, string targetFolder)
    {
        var cleanFolder = NormalizeFolderPath(targetFolder);
        using var conn = _db.CreateConnection();
        if (HasV2Schema(conn))
        {
            CreateFolder(cleanFolder);
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE bookmarks SET folder = $f WHERE id = $id";
        cmd.Parameters.AddWithValue("$f", cleanFolder);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    public void Reorder(Guid id, int targetOrderIndex)
    {
        using var conn = _db.CreateConnection();
        if (!HasV2Schema(conn)) return;

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE bookmarks SET order_index = $ord WHERE id = $id";
        cmd.Parameters.AddWithValue("$ord", Math.Max(0, targetOrderIndex));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    public int ImportFromHtml(string htmlContent)
    {
        var parsed = BookmarkHtmlCodec.ImportHtml(htmlContent);
        int imported = 0;
        foreach (var item in parsed)
        {
            Upsert(item.Title, item.Url, item.Folder, showOnBar: item.ShowOnBar);
            imported++;
        }
        return imported;
    }

    public string ExportToHtml() => BookmarkHtmlCodec.ExportHtml(GetAll());

    public IReadOnlyList<IReadOnlyList<BookmarkEntry>> FindDuplicateGroups()
    {
        var all = GetAll();
        return all
            .GroupBy(b => NormalizeUrlForDuplicate(b.Url), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => (IReadOnlyList<BookmarkEntry>)g.OrderByDescending(x => x.CreatedUtc).ToList())
            .ToList();
    }

    public int RemoveDuplicates()
    {
        var groups = FindDuplicateGroups();
        int removed = 0;
        foreach (var group in groups)
        {
            var ordered = group
                .OrderByDescending(x => x.ShowOnBar)
                .ThenByDescending(x => x.CreatedUtc)
                .ToList();
            foreach (var dup in ordered.Skip(1))
            {
                RemoveById(dup.Id);
                removed++;
            }
        }
        return removed;
    }

    public void RemoveByUrl(string url)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM bookmarks WHERE url = $u";
        cmd.Parameters.AddWithValue("$u", url);
        cmd.ExecuteNonQuery();
    }

    public void RemoveById(Guid id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM bookmarks WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM bookmarks";
        cmd.ExecuteNonQuery();

        if (HasV2Schema(conn))
        {
            using var fcmd = conn.CreateCommand();
            fcmd.CommandText = "DELETE FROM bookmark_folders";
            fcmd.ExecuteNonQuery();
        }
    }

    private static BookmarkEntry ReadEntry(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        DateTimeOffset.Parse(reader.GetString(5)),
        reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
        !reader.IsDBNull(7) && reader.GetInt32(7) != 0);

    private static string NormalizeFolderPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Bookmarks";
        var segments = raw
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return segments.Length == 0 ? "Bookmarks" : string.Join('/', segments);
    }

    private static void AddHierarchyPaths(SortedSet<string> set, string rawPath)
    {
        var parts = NormalizeFolderPath(rawPath).Split('/', StringSplitOptions.RemoveEmptyEntries);
        string current = string.Empty;
        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : $"{current}/{part}";
            set.Add(current);
        }
    }

    public static string NormalizeUrlForDuplicate(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return url.Trim();
        }

        var builder = new UriBuilder(uri)
        {
            Fragment = string.Empty
        };
        var normalized = builder.Uri.AbsoluteUri;
        return normalized.EndsWith('/') && uri.AbsolutePath != "/"
            ? normalized.TrimEnd('/')
            : normalized;
    }
}
