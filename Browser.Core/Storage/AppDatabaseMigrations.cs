using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Browser.Core.Storage;

public static class AppDatabaseMigrations
{
    public const int LatestSchemaVersion = 4;

    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new DatabaseMigration(
            2,
            "Add bookmark ordering, bookmarks bar visibility, and nested bookmark folders table",
            ApplyV2),
        new DatabaseMigration(
            3,
            "Add per-site zoom persistence table",
            ApplyV3),
        new DatabaseMigration(
            4,
            "Add manually managed Start Page quick_pins table",
            ApplyV4)
    ];

    private static void ApplyV2(SqliteConnection conn, SqliteTransaction tx)
    {
        if (!ColumnExists(conn, tx, "bookmarks", "order_index"))
        {
            using var c1 = conn.CreateCommand();
            c1.Transaction = tx;
            c1.CommandText = "ALTER TABLE bookmarks ADD COLUMN order_index INTEGER NOT NULL DEFAULT 0;";
            c1.ExecuteNonQuery();
        }

        if (!ColumnExists(conn, tx, "bookmarks", "show_on_bar"))
        {
            using var c2 = conn.CreateCommand();
            c2.Transaction = tx;
            c2.CommandText = "ALTER TABLE bookmarks ADD COLUMN show_on_bar INTEGER NOT NULL DEFAULT 0;";
            c2.ExecuteNonQuery();
        }

        using var c3 = conn.CreateCommand();
        c3.Transaction = tx;
        c3.CommandText =
            """
            CREATE TABLE IF NOT EXISTS bookmark_folders (
                path TEXT PRIMARY KEY,
                created_utc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_bookmarks_folder_order ON bookmarks(folder, order_index, created_utc);
            """;
        c3.ExecuteNonQuery();
    }

    private static void ApplyV3(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS site_zoom (
                origin TEXT PRIMARY KEY,
                zoom_factor REAL NOT NULL,
                updated_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static void ApplyV4(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS quick_pins (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                url TEXT NOT NULL UNIQUE,
                favicon_url TEXT NULL,
                order_index INTEGER NOT NULL DEFAULT 0,
                created_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static bool ColumnExists(SqliteConnection conn, SqliteTransaction tx, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (string.Equals(r.GetString(1), column, System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
