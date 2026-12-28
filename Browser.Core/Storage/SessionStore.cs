using System;
using System.Collections.Generic;
using System.Linq;
using Browser.Core.Tabs;

namespace Browser.Core.Storage;

public sealed record PersistedSessionData(
    IReadOnlyList<BrowserTabModel> Tabs,
    IReadOnlyList<TabGroupModel> Groups);

public sealed class SessionStore
{
    private readonly SqliteDatabase _db;

    public SessionStore(SqliteDatabase db)
    {
        _db = db;
    }

    public PersistedSessionData Load()
    {
        using var conn = _db.CreateConnection();

        var groups = new List<TabGroupModel>();
        using (var gcmd = conn.CreateCommand())
        {
            gcmd.CommandText =
                "SELECT id, space_id, title, color_hex, is_collapsed, order_index FROM tab_groups ORDER BY order_index ASC";
            using var r = gcmd.ExecuteReader();
            while (r.Read())
            {
                groups.Add(new TabGroupModel
                {
                    Id = Guid.Parse(r.GetString(0)),
                    SpaceId = Guid.Parse(r.GetString(1)),
                    Title = r.GetString(2),
                    ColorHex = r.GetString(3),
                    IsCollapsed = r.GetInt32(4) != 0,
                    OrderIndex = r.GetInt32(5)
                });
            }
        }

        var tabs = new List<BrowserTabModel>();
        using (var tcmd = conn.CreateCommand())
        {
            tcmd.CommandText =
                """
                SELECT id, space_id, group_id, title, url, favicon_url, is_pinned, zoom_factor, saved_scroll_y, order_index, last_activated_utc
                FROM session_tabs
                ORDER BY order_index ASC
                """;
            using var r = tcmd.ExecuteReader();
            while (r.Read())
            {
                tabs.Add(new BrowserTabModel
                {
                    Id = Guid.Parse(r.GetString(0)),
                    SpaceId = Guid.Parse(r.GetString(1)),
                    GroupId = r.IsDBNull(2) ? null : Guid.Parse(r.GetString(2)),
                    Title = r.GetString(3),
                    Url = r.GetString(4),
                    FaviconUrl = r.IsDBNull(5) ? null : r.GetString(5),
                    IsPinned = r.GetInt32(6) != 0,
                    ZoomFactor = r.GetDouble(7),
                    SavedScrollY = r.GetDouble(8),
                    OrderIndex = r.GetInt32(9),
                    LastActivatedUtc = DateTimeOffset.Parse(r.GetString(10)),
                    LifecycleState = TabLifecycleState.Unloaded
                });
            }
        }

        return new PersistedSessionData(tabs, groups);
    }

    public void Save(IEnumerable<BrowserTabModel> tabs, IEnumerable<TabGroupModel> groups)
    {
        // Never persist private tabs to disk
        var nonPrivateTabs = tabs.Where(t => !t.IsPrivate).ToList();
        var groupList = groups.ToList();

        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();

        using (var clearTabs = conn.CreateCommand())
        {
            clearTabs.Transaction = tx;
            clearTabs.CommandText = "DELETE FROM session_tabs";
            clearTabs.ExecuteNonQuery();
        }

        using (var clearGroups = conn.CreateCommand())
        {
            clearGroups.Transaction = tx;
            clearGroups.CommandText = "DELETE FROM tab_groups";
            clearGroups.ExecuteNonQuery();
        }

        foreach (var g in groupList)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO tab_groups (id, space_id, title, color_hex, is_collapsed, order_index)
                VALUES ($id, $sp, $t, $c, $col, $o)
                """;
            cmd.Parameters.AddWithValue("$id", g.Id.ToString());
            cmd.Parameters.AddWithValue("$sp", g.SpaceId.ToString());
            cmd.Parameters.AddWithValue("$t", g.Title);
            cmd.Parameters.AddWithValue("$c", g.ColorHex);
            cmd.Parameters.AddWithValue("$col", g.IsCollapsed ? 1 : 0);
            cmd.Parameters.AddWithValue("$o", g.OrderIndex);
            cmd.ExecuteNonQuery();
        }

        foreach (var t in nonPrivateTabs)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO session_tabs (id, space_id, group_id, title, url, favicon_url, is_pinned, zoom_factor, saved_scroll_y, order_index, last_activated_utc)
                VALUES ($id, $sp, $grp, $t, $u, $fav, $pin, $z, $sy, $o, $la)
                """;
            cmd.Parameters.AddWithValue("$id", t.Id.ToString());
            cmd.Parameters.AddWithValue("$sp", t.SpaceId.ToString());
            cmd.Parameters.AddWithValue("$grp", (object?)t.GroupId?.ToString() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$t", t.Title);
            cmd.Parameters.AddWithValue("$u", t.Url);
            cmd.Parameters.AddWithValue("$fav", (object?)t.FaviconUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pin", t.IsPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$z", t.ZoomFactor);
            cmd.Parameters.AddWithValue("$sy", t.SavedScrollY);
            cmd.Parameters.AddWithValue("$o", t.OrderIndex);
            cmd.Parameters.AddWithValue("$la", t.LastActivatedUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
