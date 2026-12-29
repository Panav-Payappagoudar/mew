using System;
using System.Collections.Generic;
using System.IO;
using Browser.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class SqliteMigrationSafetyTests : IDisposable
{
    private readonly string _tempDir;

    public SqliteMigrationSafetyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewSqlSafe_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void EnsureSchema_FailedMigration_PreservesDatabaseAndDataWithoutQuarantine()
    {
        var dbPath = Path.Combine(_tempDir, "mew.db");

        // 1. Seed a genuine v3 database populated with user data
        var v3Db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        v3Db.EnsureSchema();
        Assert.Equal(3, v3Db.GetSchemaVersion());

        var bmStore = new BookmarkStore(v3Db);
        bmStore.Upsert("Important Bookmark", "https://example.org/important", "Bookmarks", showOnBar: true);

        var histStore = new HistoryStore(v3Db);
        histStore.RecordVisit("https://example.org/article", "Saved Article");

        var dlStore = new DownloadStore(v3Db);
        dlStore.Upsert(new DownloadRecord(
            Guid.NewGuid(),
            "https://example.org/archive.zip",
            "archive.zip",
            @"C:\Downloads\archive.zip",
            4096,
            4096,
            "Completed",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow));

        SqliteConnection.ClearAllPools();

        // 2. Attempt upgrade with a deliberately broken v4 migration (invalid SQL halfway through)
        var brokenMigrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(4, "Broken V4 migration", (conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    CREATE TABLE v4_temp (id INTEGER PRIMARY KEY);
                    INSERT INTO v4_temp VALUES (1);
                    THIS IS INVALID SQL SYNTAX AND MUST ROLL BACK;
                    """;
                cmd.ExecuteNonQuery();
            })
        };

        var upgradeDb = new SqliteDatabase(dbPath, brokenMigrations);
        var migEx = Assert.Throws<DatabaseMigrationException>(() => upgradeDb.EnsureSchema());
        Assert.Equal(4, migEx.TargetVersion);
        Assert.NotNull(migEx.BackupPath);
        Assert.True(File.Exists(migEx.BackupPath!), "Pre-migration backup must exist after failed migration");
        Assert.True(SqliteDatabase.VerifyDatabaseIntegrity(migEx.BackupPath!), "Pre-migration backup must pass SQLite integrity check");

        // 3. Original DB must NOT be quarantined or wiped to empty!
        Assert.Empty(Directory.GetFiles(_tempDir, "*.corrupt.*"));
        Assert.True(File.Exists(dbPath));
        Assert.True(SqliteDatabase.VerifyDatabaseIntegrity(dbPath));

        // Re-open at v3 cleanly and confirm every user row survived + temp table rolled back
        var verifyDb = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        verifyDb.EnsureSchema();
        Assert.Equal(3, verifyDb.GetSchemaVersion());
        Assert.Single(new BookmarkStore(verifyDb).GetAll());
        Assert.Equal("Important Bookmark", new BookmarkStore(verifyDb).GetAll()[0].Title);
        Assert.Single(new HistoryStore(verifyDb).Search("article"));
        Assert.Single(new DownloadStore(verifyDb).GetRecent());

        using var conn = verifyDb.CreateConnection();
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='v4_temp';";
        Assert.Equal(0L, Convert.ToInt64(checkCmd.ExecuteScalar()));

        // 4. Subsequent corrected v4 migration succeeds cleanly on the preserved database
        SqliteConnection.ClearAllPools();
        var fixedMigrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(4, "Valid V4 migration", (c, t) =>
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = t;
                cmd.CommandText = "CREATE TABLE IF NOT EXISTS v4_meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);";
                cmd.ExecuteNonQuery();
            })
        };
        var recoveredDb = new SqliteDatabase(dbPath, fixedMigrations);
        recoveredDb.EnsureSchema();
        Assert.Equal(4, recoveredDb.GetSchemaVersion());
        Assert.Single(new BookmarkStore(recoveredDb).GetAll());
    }

    [Fact]
    public void EnsureSchema_BackupFailure_AbortsMigrationBeforeAnyDdl()
    {
        var dbPath = Path.Combine(_tempDir, "bak_fail.db");
        var v3Db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        v3Db.EnsureSchema();
        new BookmarkStore(v3Db).Upsert("Keep Me", "https://example.org/keep");
        SqliteConnection.ClearAllPools();

        // Obstruct .bak.v3 path with a directory so SQLite online backup cannot write it
        Directory.CreateDirectory($"{dbPath}.bak.v3");

        bool migrationDdlInvoked = false;
        var v4Migrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(4, "Should not run without verified backup", (_, _) => migrationDdlInvoked = true)
        };

        var upgradeDb = new SqliteDatabase(dbPath, v4Migrations);
        var ex = Assert.Throws<DatabaseMigrationException>(() => upgradeDb.EnsureSchema());
        Assert.Equal(4, ex.TargetVersion);
        Assert.Null(ex.BackupPath);
        Assert.False(migrationDdlInvoked, "Migration DDL must not execute if pre-migration backup fails");
        Assert.Equal(3, new SqliteDatabase(dbPath, AppDatabaseMigrations.All).GetSchemaVersion());
        Assert.Single(new BookmarkStore(new SqliteDatabase(dbPath, AppDatabaseMigrations.All)).GetAll());
    }

    [Fact]
    public void EnsureSchema_CorruptedDatabase_StillQuarantinesAndRecovers()
    {
        var dbPath = Path.Combine(_tempDir, "corrupt.db");
        File.WriteAllBytes(dbPath, new byte[4096]);
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
        {
            var garbage = new byte[4096];
            rng.GetBytes(garbage);
            File.WriteAllBytes(dbPath, garbage);
        }

        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();

        Assert.True(db.WasDatabaseRecovered);
        Assert.Equal(3, db.GetSchemaVersion());
        Assert.NotEmpty(Directory.GetFiles(_tempDir, "*.corrupt.*"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
