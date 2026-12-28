using System;
using System.Collections.Generic;
using Browser.Core.Workspaces;

namespace Browser.Core.Storage;

public sealed class WorkspaceStore
{
    private readonly SqliteDatabase _db;

    public WorkspaceStore(SqliteDatabase db)
    {
        _db = db;
    }

    public IReadOnlyList<SpaceModel> LoadAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, accent_hex, icon_glyph, order_index, active_tab_id FROM spaces ORDER BY order_index ASC";

        var list = new List<SpaceModel>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new SpaceModel
            {
                Id = Guid.Parse(reader.GetString(0)),
                Name = reader.GetString(1),
                AccentHex = reader.GetString(2),
                IconGlyph = reader.GetString(3),
                OrderIndex = reader.GetInt32(4),
                ActiveTabId = reader.IsDBNull(5) ? null : Guid.Parse(reader.GetString(5))
            });
        }

        return list;
    }

    public void SaveAll(IEnumerable<SpaceModel> spaces)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM spaces";
            del.ExecuteNonQuery();
        }

        foreach (var s in spaces)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText =
                """
                INSERT INTO spaces (id, name, accent_hex, icon_glyph, order_index, active_tab_id)
                VALUES ($id, $n, $a, $g, $o, $at)
                """;
            ins.Parameters.AddWithValue("$id", s.Id.ToString());
            ins.Parameters.AddWithValue("$n", s.Name);
            ins.Parameters.AddWithValue("$a", s.AccentHex);
            ins.Parameters.AddWithValue("$g", s.IconGlyph);
            ins.Parameters.AddWithValue("$o", s.OrderIndex);
            ins.Parameters.AddWithValue("$at", (object?)s.ActiveTabId?.ToString() ?? DBNull.Value);
            ins.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
