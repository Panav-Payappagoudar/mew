using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record SitePermissionRecord(
    string Origin,
    string PermissionKind,
    string Decision,
    DateTimeOffset UpdatedUtc);

public sealed class SitePermissionStore
{
    private readonly SqliteDatabase _db;

    public SitePermissionStore(SqliteDatabase db)
    {
        _db = db;
    }

    public string? GetDecision(string origin, string permissionKind)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT decision FROM site_permissions WHERE origin = $o AND permission_kind = $pk LIMIT 1";
        cmd.Parameters.AddWithValue("$o", origin);
        cmd.Parameters.AddWithValue("$pk", permissionKind);
        return cmd.ExecuteScalar() as string;
    }

    public void SetDecision(string origin, string permissionKind, string decision)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO site_permissions (origin, permission_kind, decision, updated_utc)
            VALUES ($o, $pk, $d, $ts)
            ON CONFLICT(origin, permission_kind) DO UPDATE SET
                decision = excluded.decision,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$o", origin);
        cmd.Parameters.AddWithValue("$pk", permissionKind);
        cmd.Parameters.AddWithValue("$d", decision);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<SitePermissionRecord> GetAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT origin, permission_kind, decision, updated_utc FROM site_permissions ORDER BY origin ASC";

        var list = new List<SitePermissionRecord>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SitePermissionRecord(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                DateTimeOffset.Parse(r.GetString(3))));
        }
        return list;
    }

    public void Remove(string origin, string permissionKind)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM site_permissions WHERE origin = $o AND permission_kind = $pk";
        cmd.Parameters.AddWithValue("$o", origin);
        cmd.Parameters.AddWithValue("$pk", permissionKind);
        cmd.ExecuteNonQuery();
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM site_permissions";
        cmd.ExecuteNonQuery();
    }
}
