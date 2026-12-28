using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Browser.Core.Storage;

public sealed record DatabaseMigration(
    int TargetVersion,
    string Description,
    Action<SqliteConnection, SqliteTransaction> Apply);

public sealed class SqliteDatabase
{
    public const int BaselineSchemaVersion = 1;

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly IReadOnlyList<DatabaseMigration> _migrations;
    private bool _initialized;
    private readonly object _initLock = new();

    public bool WasDatabaseRecovered { get; private set; }
    public int SchemaVersion { get; private set; }

    public SqliteDatabase(string databasePath, IReadOnlyList<DatabaseMigration>? migrations = null)
    {
        _databasePath = databasePath;
        _migrations = migrations ?? [];
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };
        _connectionString = builder.ToString();
    }

    public SqliteConnection CreateConnection()
    {
        EnsureSchema();
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    public void EnsureSchema()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            try
            {
                InitializeAndVerifySchema();
            }
            catch (SqliteException)
            {
                QuarantineCorruptedDatabase();
                InitializeAndVerifySchema();
                WasDatabaseRecovered = true;
            }

            _initialized = true;
        }
    }

    private void InitializeAndVerifySchema()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using (var check = conn.CreateCommand())
        {
            check.CommandText = "PRAGMA quick_check(1);";
            var res = check.ExecuteScalar() as string;
            if (!string.Equals(res, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new SqliteException("Database integrity check failed: " + res, 11);
            }
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText =
                """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA foreign_keys = ON;

                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS spaces (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    accent_hex TEXT NOT NULL,
                    icon_glyph TEXT NOT NULL,
                    order_index INTEGER NOT NULL,
                    active_tab_id TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS tab_groups (
                    id TEXT PRIMARY KEY,
                    space_id TEXT NOT NULL,
                    title TEXT NOT NULL,
                    color_hex TEXT NOT NULL,
                    is_collapsed INTEGER NOT NULL DEFAULT 0,
                    order_index INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS session_tabs (
                    id TEXT PRIMARY KEY,
                    space_id TEXT NOT NULL,
                    group_id TEXT NULL,
                    title TEXT NOT NULL,
                    url TEXT NOT NULL,
                    favicon_url TEXT NULL,
                    is_pinned INTEGER NOT NULL DEFAULT 0,
                    zoom_factor REAL NOT NULL DEFAULT 1.0,
                    saved_scroll_y REAL NOT NULL DEFAULT 0.0,
                    order_index INTEGER NOT NULL,
                    last_activated_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS bookmarks (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    url TEXT NOT NULL UNIQUE,
                    folder TEXT NOT NULL DEFAULT 'Bookmarks',
                    favicon_url TEXT NULL,
                    created_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    url TEXT NOT NULL UNIQUE,
                    title TEXT NOT NULL,
                    visit_count INTEGER NOT NULL DEFAULT 1,
                    last_visited_utc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_history_last_visited ON history(last_visited_utc DESC);

                CREATE TABLE IF NOT EXISTS downloads (
                    id TEXT PRIMARY KEY,
                    url TEXT NOT NULL,
                    file_name TEXT NOT NULL,
                    file_path TEXT NOT NULL,
                    total_bytes INTEGER NOT NULL DEFAULT 0,
                    received_bytes INTEGER NOT NULL DEFAULT 0,
                    state TEXT NOT NULL,
                    started_utc TEXT NOT NULL,
                    completed_utc TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS closed_tabs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    url TEXT NOT NULL,
                    title TEXT NOT NULL,
                    favicon_url TEXT NULL,
                    space_id TEXT NOT NULL,
                    group_id TEXT NULL,
                    was_pinned INTEGER NOT NULL DEFAULT 0,
                    closed_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS adblock_allowlist (
                    domain TEXT PRIMARY KEY,
                    added_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS adblock_filter_lists (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    source_url TEXT NOT NULL,
                    is_enabled INTEGER NOT NULL DEFAULT 1,
                    rule_count INTEGER NOT NULL DEFAULT 0,
                    last_updated_utc TEXT NULL,
                    cached_rules TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS site_permissions (
                    origin TEXT NOT NULL,
                    permission_kind TEXT NOT NULL,
                    decision TEXT NOT NULL,
                    updated_utc TEXT NOT NULL,
                    PRIMARY KEY (origin, permission_kind)
                );
                """;
        cmd.ExecuteNonQuery();

        int version = ReadUserVersion(conn);
        if (version < BaselineSchemaVersion)
        {
            SetUserVersion(conn, null, BaselineSchemaVersion);
            version = BaselineSchemaVersion;
        }

        var pending = new List<DatabaseMigration>();
        foreach (var m in _migrations)
        {
            if (m.TargetVersion > version)
            {
                pending.Add(m);
            }
        }
        pending.Sort((a, b) => a.TargetVersion.CompareTo(b.TargetVersion));

        if (pending.Count > 0)
        {
            TryCreateMigrationBackup(conn, version);
            foreach (var migration in pending)
            {
                using var tx = conn.BeginTransaction();
                migration.Apply(conn, tx);
                SetUserVersion(conn, tx, migration.TargetVersion);
                tx.Commit();
                version = migration.TargetVersion;
            }
        }

        SchemaVersion = version;
    }

    public int GetSchemaVersion()
    {
        using var conn = CreateConnection();
        return ReadUserVersion(conn);
    }

    public bool BackupToFile(string destinationPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var source = CreateConnection();
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath }.ToString());
            dest.Open();
            source.BackupDatabase(dest);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void TryCreateMigrationBackup(SqliteConnection openConn, int oldVersion)
    {
        try
        {
            var backupPath = $"{_databasePath}.bak.v{oldVersion}";
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath }.ToString());
            dest.Open();
            openConn.BackupDatabase(dest);
        }
        catch
        {
            // Continue migration if backup directory cannot write duplicate snapshot
        }
    }

    private static int ReadUserVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        var scalar = cmd.ExecuteScalar();
        return scalar is long lv ? (int)lv : 0;
    }

    private static void SetUserVersion(SqliteConnection conn, SqliteTransaction? tx, int version)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA user_version = {version};";
        cmd.ExecuteNonQuery();
    }

    private void QuarantineCorruptedDatabase()
    {
        SqliteConnection.ClearAllPools();
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        TryMoveOrDelete(_databasePath, $"{_databasePath}.corrupt.{stamp}");
        TryMoveOrDelete(_databasePath + "-wal", null);
        TryMoveOrDelete(_databasePath + "-shm", null);
        TryMoveOrDelete(_databasePath + "-journal", null);
    }

    private static void TryMoveOrDelete(string path, string? archivePath)
    {
        try
        {
            if (!File.Exists(path)) return;
            if (archivePath is not null)
            {
                File.Move(path, archivePath, overwrite: true);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch
        {
            try { File.Delete(path); } catch { }
        }
    }
}
