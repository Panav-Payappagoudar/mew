using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record BookmarkEntry(
    Guid Id,
    string Title,
    string Url,
    string Folder,
    string? FaviconUrl,
    DateTimeOffset CreatedUtc);

public sealed class BookmarkStore
{
    private readonly SqliteDatabase _db;

    public BookmarkStore(SqliteDatabase db)
    {
        _db = db;
    }

    public IReadOnlyList<BookmarkEntry> GetAll(string? query = null)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();

        if (string.IsNullOrWhiteSpace(query))
        {
            cmd.CommandText =
                "SELECT id, title, url, folder, favicon_url, created_utc FROM bookmarks ORDER BY created_utc DESC";
        }
        else
        {
            cmd.CommandText =
                """
                SELECT id, title, url, folder, favicon_url, created_utc
                FROM bookmarks
                WHERE title LIKE $q OR url LIKE $q OR folder LIKE $q
                ORDER BY created_utc DESC
                LIMIT 100
                """;
            cmd.Parameters.AddWithValue("$q", $"%{query.Trim()}%");
        }

        var list = new List<BookmarkEntry>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new BookmarkEntry(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                DateTimeOffset.Parse(reader.GetString(5))));
        }

        return list;
    }

    public bool IsBookmarked(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM bookmarks WHERE url = $u LIMIT 1";
        cmd.Parameters.AddWithValue("$u", url);
        return cmd.ExecuteScalar() is not null;
    }

    public BookmarkEntry Upsert(string title, string url, string folder = "Bookmarks", string? faviconUrl = null)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO bookmarks (id, title, url, folder, favicon_url, created_utc)
            VALUES ($id, $t, $u, $f, $fav, $c)
            ON CONFLICT(url) DO UPDATE SET
                title = excluded.title,
                folder = excluded.folder,
                favicon_url = COALESCE(excluded.favicon_url, bookmarks.favicon_url);
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title.Trim());
        cmd.Parameters.AddWithValue("$u", url.Trim());
        cmd.Parameters.AddWithValue("$f", string.IsNullOrWhiteSpace(folder) ? "Bookmarks" : folder.Trim());
        cmd.Parameters.AddWithValue("$fav", (object?)faviconUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$c", now.ToString("O"));
        cmd.ExecuteNonQuery();

        return new BookmarkEntry(id, title, url, folder, faviconUrl, now);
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
    }
}
