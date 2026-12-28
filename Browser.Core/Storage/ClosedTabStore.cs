using System;
using System.Collections.Generic;
using Browser.Core.Tabs;

namespace Browser.Core.Storage;

public sealed class ClosedTabStore
{
    private readonly SqliteDatabase _db;

    public ClosedTabStore(SqliteDatabase db)
    {
        _db = db;
    }

    public void Push(ClosedTabEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Url)) return;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO closed_tabs (url, title, favicon_url, space_id, group_id, was_pinned, closed_utc)
            VALUES ($u, $t, $fav, $sp, $grp, $pin, $c);
            DELETE FROM closed_tabs WHERE id NOT IN (SELECT id FROM closed_tabs ORDER BY id DESC LIMIT 30);
            """;
        cmd.Parameters.AddWithValue("$u", entry.Url);
        cmd.Parameters.AddWithValue("$t", entry.Title);
        cmd.Parameters.AddWithValue("$fav", (object?)entry.FaviconUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sp", entry.SpaceId.ToString());
        cmd.Parameters.AddWithValue("$grp", (object?)entry.GroupId?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pin", entry.WasPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$c", entry.ClosedUtc.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<ClosedTabEntry> GetRecent(int limit = 20)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT url, title, favicon_url, space_id, group_id, was_pinned, closed_utc FROM closed_tabs ORDER BY id DESC LIMIT $lim";
        cmd.Parameters.AddWithValue("$lim", limit);

        var list = new List<ClosedTabEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ClosedTabEntry(
                r.GetString(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                Guid.Parse(r.GetString(3)),
                r.IsDBNull(4) ? null : Guid.Parse(r.GetString(4)),
                r.GetInt32(5) != 0,
                DateTimeOffset.Parse(r.GetString(6))));
        }

        return list;
    }

    public void PopLatest()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM closed_tabs WHERE id = (SELECT id FROM closed_tabs ORDER BY id DESC LIMIT 1)";
        cmd.ExecuteNonQuery();
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM closed_tabs";
        cmd.ExecuteNonQuery();
    }
}
