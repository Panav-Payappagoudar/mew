using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record DownloadRecord(
    Guid Id,
    string Url,
    string FileName,
    string FilePath,
    long TotalBytes,
    long ReceivedBytes,
    string State,
    DateTimeOffset StartedUtc,
    DateTimeOffset? CompletedUtc);

public sealed class DownloadStore
{
    private readonly SqliteDatabase _db;

    public DownloadStore(SqliteDatabase db)
    {
        _db = db;
    }

    public void Upsert(DownloadRecord record)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO downloads (id, url, file_name, file_path, total_bytes, received_bytes, state, started_utc, completed_utc)
            VALUES ($id, $u, $fn, $fp, $tot, $rec, $st, $start, $comp)
            ON CONFLICT(id) DO UPDATE SET
                total_bytes = excluded.total_bytes,
                received_bytes = excluded.received_bytes,
                state = excluded.state,
                completed_utc = excluded.completed_utc;
            """;
        cmd.Parameters.AddWithValue("$id", record.Id.ToString());
        cmd.Parameters.AddWithValue("$u", record.Url);
        cmd.Parameters.AddWithValue("$fn", record.FileName);
        cmd.Parameters.AddWithValue("$fp", record.FilePath);
        cmd.Parameters.AddWithValue("$tot", record.TotalBytes);
        cmd.Parameters.AddWithValue("$rec", record.ReceivedBytes);
        cmd.Parameters.AddWithValue("$st", record.State);
        cmd.Parameters.AddWithValue("$start", record.StartedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$comp", (object?)record.CompletedUtc?.ToString("O") ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<DownloadRecord> GetRecent(int limit = 50)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, url, file_name, file_path, total_bytes, received_bytes, state, started_utc, completed_utc FROM downloads ORDER BY started_utc DESC LIMIT $lim";
        cmd.Parameters.AddWithValue("$lim", limit);

        var list = new List<DownloadRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new DownloadRecord(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetInt64(5),
                reader.GetString(6),
                DateTimeOffset.Parse(reader.GetString(7)),
                reader.IsDBNull(8) ? null : DateTimeOffset.Parse(reader.GetString(8))));
        }

        return list;
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM downloads";
        cmd.ExecuteNonQuery();
    }
}
