using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record HistoryEntry(
    long Id,
    string Url,
    string Title,
    int VisitCount,
    DateTimeOffset LastVisitedUtc);

public sealed class HistoryStore
{
    private readonly SqliteDatabase _db;

    public HistoryStore(SqliteDatabase db)
    {
        _db = db;
    }

    public void RecordVisit(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("mew://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO history (url, title, visit_count, last_visited_utc)
            VALUES ($u, $t, 1, $ts)
            ON CONFLICT(url) DO UPDATE SET
                title = CASE WHEN length(excluded.title) > 0 THEN excluded.title ELSE history.title END,
                visit_count = history.visit_count + 1,
                last_visited_utc = excluded.last_visited_utc;
            """;
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title.Trim());
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public int BatchImportVisits(IEnumerable<(string Url, string Title, DateTimeOffset LastVisitedUtc)> entries)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        int count = 0;

        foreach (var (url, title, visitedUtc) in entries)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("mew://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO history (url, title, visit_count, last_visited_utc)
                VALUES ($u, $t, 1, $ts)
                ON CONFLICT(url) DO UPDATE SET
                    title = CASE WHEN length(excluded.title) > 0 THEN excluded.title ELSE history.title END,
                    visit_count = history.visit_count + 1,
                    last_visited_utc = CASE
                        WHEN excluded.last_visited_utc > history.last_visited_utc THEN excluded.last_visited_utc
                        ELSE history.last_visited_utc
                    END;
                """;
            cmd.Parameters.AddWithValue("$u", url);
            cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title.Trim());
            cmd.Parameters.AddWithValue("$ts", visitedUtc.ToUniversalTime().ToString("O"));
            cmd.ExecuteNonQuery();
            count++;
        }

        tx.Commit();
        return count;
    }

    public IReadOnlyList<HistoryEntry> Search(string? query = null, int limit = 100)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();

        if (string.IsNullOrWhiteSpace(query))
        {
            cmd.CommandText =
                "SELECT id, url, title, visit_count, last_visited_utc FROM history ORDER BY last_visited_utc DESC LIMIT $lim";
        }
        else
        {
            cmd.CommandText =
                """
                SELECT id, url, title, visit_count, last_visited_utc
                FROM history
                WHERE url LIKE $q OR title LIKE $q
                ORDER BY visit_count DESC, last_visited_utc DESC
                LIMIT $lim
                """;
            cmd.Parameters.AddWithValue("$q", $"%{query.Trim()}%");
        }

        cmd.Parameters.AddWithValue("$lim", limit);
        var list = new List<HistoryEntry>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new HistoryEntry(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                DateTimeOffset.Parse(reader.GetString(4))));
        }

        return list;
    }

    public void DeleteEntry(long id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public int DeleteSince(DateTimeOffset cutoffUtc)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE last_visited_utc >= $cutoff";
        cmd.Parameters.AddWithValue("$cutoff", cutoffUtc.ToUniversalTime().ToString("O"));
        return cmd.ExecuteNonQuery();
    }

    public static string GetDateBucketLabel(DateTimeOffset visitedUtc, DateTimeOffset? localNowOverride = null)
    {
        var nowLocal = (localNowOverride ?? DateTimeOffset.Now).ToLocalTime().Date;
        var visitedLocal = visitedUtc.ToLocalTime().Date;

        if (visitedLocal == nowLocal)
        {
            return "Today";
        }
        if (visitedLocal == nowLocal.AddDays(-1))
        {
            return "Yesterday";
        }
        return visitedLocal.ToString("ddd, MMM d, yyyy");
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM history";
        cmd.ExecuteNonQuery();
    }
}
