using System;
using System.Collections.Generic;

namespace Browser.Core.Storage;

public sealed record FilterListSubscription(
    string Id,
    string Name,
    string SourceUrl,
    bool IsEnabled,
    int RuleCount,
    DateTimeOffset? LastUpdatedUtc,
    string? CachedRules);

public sealed class AdBlockStore
{
    private readonly SqliteDatabase _db;

    public AdBlockStore(SqliteDatabase db)
    {
        _db = db;
    }

    public IReadOnlyList<string> GetAllowlist()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT domain FROM adblock_allowlist ORDER BY domain ASC";

        var list = new List<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(r.GetString(0));
        }
        return list;
    }

    public void AddToAllowlist(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO adblock_allowlist (domain, added_utc) VALUES ($d, $ts)
            ON CONFLICT(domain) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$d", domain.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public void RemoveFromAllowlist(string domain)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM adblock_allowlist WHERE domain = $d";
        cmd.Parameters.AddWithValue("$d", domain.Trim().ToLowerInvariant());
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<FilterListSubscription> GetFilterLists()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT id, name, source_url, is_enabled, rule_count, last_updated_utc, cached_rules FROM adblock_filter_lists";

        var list = new List<FilterListSubscription>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new FilterListSubscription(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt32(3) != 0,
                r.GetInt32(4),
                r.IsDBNull(5) ? null : DateTimeOffset.Parse(r.GetString(5)),
                r.IsDBNull(6) ? null : r.GetString(6)));
        }
        return list;
    }

    public void UpsertFilterList(FilterListSubscription sub)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO adblock_filter_lists (id, name, source_url, is_enabled, rule_count, last_updated_utc, cached_rules)
            VALUES ($id, $n, $u, $en, $rc, $lu, $cr)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                source_url = excluded.source_url,
                is_enabled = excluded.is_enabled,
                rule_count = excluded.rule_count,
                last_updated_utc = excluded.last_updated_utc,
                cached_rules = COALESCE(excluded.cached_rules, adblock_filter_lists.cached_rules);
            """;
        cmd.Parameters.AddWithValue("$id", sub.Id);
        cmd.Parameters.AddWithValue("$n", sub.Name);
        cmd.Parameters.AddWithValue("$u", sub.SourceUrl);
        cmd.Parameters.AddWithValue("$en", sub.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$rc", sub.RuleCount);
        cmd.Parameters.AddWithValue("$lu", (object?)sub.LastUpdatedUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cr", (object?)sub.CachedRules ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
