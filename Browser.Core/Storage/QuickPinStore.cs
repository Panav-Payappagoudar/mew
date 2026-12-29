using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record QuickPinEntry(
    Guid Id,
    string Title,
    string Url,
    string? FaviconUrl,
    int OrderIndex,
    DateTimeOffset CreatedUtc);

/// <summary>
/// Persisted, strictly user-managed Start Page website shortcuts ("Quick Pins").
/// Never auto-populates from browsing history or bookmarks.
/// </summary>
public sealed class QuickPinStore
{
    private readonly SqliteDatabase _db;

    public QuickPinStore(SqliteDatabase db)
    {
        _db = db;
    }

    public static bool TryNormalizeUrl(string? rawUrl, out string normalizedUrl, out string? error)
    {
        normalizedUrl = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            error = "Enter a website URL.";
            return false;
        }

        var candidate = rawUrl.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            error = "Enter a valid http:// or https:// website URL.";
            return false;
        }

        normalizedUrl = uri.AbsoluteUri;
        return true;
    }

    public IReadOnlyList<QuickPinEntry> GetAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, title, url, favicon_url, order_index, created_utc
            FROM quick_pins
            ORDER BY order_index ASC, created_utc ASC;
            """;
        var list = new List<QuickPinEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new QuickPinEntry(
                Guid.Parse(r.GetString(0)),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetInt32(4),
                DateTimeOffset.Parse(r.GetString(5))));
        }
        return list;
    }

    public bool TryAdd(
        string? title,
        string? rawUrl,
        out QuickPinEntry? created,
        out string? error,
        string? faviconUrl = null)
    {
        created = null;
        if (!TryNormalizeUrl(rawUrl, out var url, out error))
        {
            return false;
        }

        var existing = GetAll();
        if (existing.Any(p => UriEquals(p.Url, url)))
        {
            error = "A Quick Pin for this website already exists.";
            return false;
        }

        var uri = new Uri(url);
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? uri.Host[4..]
            : uri.Host;
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? host : title.Trim();
        var entry = new QuickPinEntry(
            Guid.NewGuid(),
            cleanTitle,
            url,
            string.IsNullOrWhiteSpace(faviconUrl) ? null : faviconUrl.Trim(),
            existing.Count == 0 ? 0 : existing.Max(p => p.OrderIndex) + 1,
            DateTimeOffset.UtcNow);

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO quick_pins (id, title, url, favicon_url, order_index, created_utc)
            VALUES ($id, $t, $u, $f, $ord, $c);
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id.ToString());
        cmd.Parameters.AddWithValue("$t", entry.Title);
        cmd.Parameters.AddWithValue("$u", entry.Url);
        cmd.Parameters.AddWithValue("$f", (object?)entry.FaviconUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ord", entry.OrderIndex);
        cmd.Parameters.AddWithValue("$c", entry.CreatedUtc.ToString("O"));
        cmd.ExecuteNonQuery();

        created = entry;
        return true;
    }

    public bool TryUpdate(Guid id, string? title, string? rawUrl, out string? error)
    {
        if (!TryNormalizeUrl(rawUrl, out var url, out error))
        {
            return false;
        }

        var existing = GetAll();
        if (existing.All(p => p.Id != id))
        {
            error = "Shortcut not found.";
            return false;
        }

        if (existing.Any(p => p.Id != id && UriEquals(p.Url, url)))
        {
            error = "Another Quick Pin already uses this URL.";
            return false;
        }

        var uri = new Uri(url);
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? uri.Host[4..]
            : uri.Host;
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? host : title.Trim();

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE quick_pins
            SET title = $t, url = $u
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$t", cleanTitle);
        cmd.Parameters.AddWithValue("$u", url);
        cmd.ExecuteNonQuery();
        return true;
    }

    public void UpdateFaviconUrl(Guid id, string? faviconUrl)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE quick_pins SET favicon_url = $f WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$f", (object?)faviconUrl ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void Remove(Guid id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM quick_pins WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
        ReindexAll(conn);
    }

    public bool MoveByOffset(Guid id, int delta)
    {
        if (delta == 0) return false;
        var items = GetAll().ToList();
        var idx = items.FindIndex(p => p.Id == id);
        if (idx < 0) return false;
        var targetIdx = Math.Clamp(idx + delta, 0, items.Count - 1);
        if (targetIdx == idx) return false;

        var item = items[idx];
        items.RemoveAt(idx);
        items.Insert(targetIdx, item);
        Reorder(items.Select(x => x.Id).ToList());
        return true;
    }

    public void Reorder(IReadOnlyList<Guid> orderedIds)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        for (int i = 0; i < orderedIds.Count; i++)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE quick_pins SET order_index = $ord WHERE id = $id;";
            cmd.Parameters.AddWithValue("$ord", i);
            cmd.Parameters.AddWithValue("$id", orderedIds[i].ToString());
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void ReindexAll(Microsoft.Data.Sqlite.SqliteConnection conn)
    {
        var ids = new List<string>();
        using (var sel = conn.CreateCommand())
        {
            sel.CommandText = "SELECT id FROM quick_pins ORDER BY order_index ASC, created_utc ASC;";
            using var r = sel.ExecuteReader();
            while (r.Read()) ids.Add(r.GetString(0));
        }

        using var tx = conn.BeginTransaction();
        for (int i = 0; i < ids.Count; i++)
        {
            using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE quick_pins SET order_index = $ord WHERE id = $id;";
            upd.Parameters.AddWithValue("$ord", i);
            upd.Parameters.AddWithValue("$id", ids[i]);
            upd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static bool UriEquals(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        if (Uri.TryCreate(a, UriKind.Absolute, out var ua) && Uri.TryCreate(b, UriKind.Absolute, out var ub))
        {
            return string.Equals(ua.Scheme, ub.Scheme, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(ua.Host, ub.Host, StringComparison.OrdinalIgnoreCase) &&
                   ua.Port == ub.Port &&
                   string.Equals(ua.AbsolutePath.TrimEnd('/'), ub.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal) &&
                   string.Equals(ua.Query, ub.Query, StringComparison.Ordinal);
        }
        return false;
    }
}
