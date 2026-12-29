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

        // 1. Seed a genuine current-schema database populated with user data
        int currentVer = AppDatabaseMigrations.LatestSchemaVersion;
        int nextVer = currentVer + 1;
        var baseDb = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        baseDb.EnsureSchema();
        Assert.Equal(currentVer, baseDb.GetSchemaVersion());

        var bmStore = new BookmarkStore(baseDb);
        bmStore.Upsert("Important Bookmark", "https://example.org/important", "Bookmarks", showOnBar: true);

        var histStore = new HistoryStore(baseDb);
        histStore.RecordVisit("https://example.org/article", "Saved Article");

        var dlStore = new DownloadStore(baseDb);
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

        // 2. Attempt upgrade with a deliberately broken next migration (invalid SQL halfway through)
        var brokenMigrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(nextVer, "Broken next migration", (conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    CREATE TABLE v_next_temp (id INTEGER PRIMARY KEY);
                    INSERT INTO v_next_temp VALUES (1);
                    THIS IS INVALID SQL SYNTAX AND MUST ROLL BACK;
                    """;
                cmd.ExecuteNonQuery();
            })
        };

        var upgradeDb = new SqliteDatabase(dbPath, brokenMigrations);
        var migEx = Assert.Throws<DatabaseMigrationException>(() => upgradeDb.EnsureSchema());
        Assert.Equal(nextVer, migEx.TargetVersion);
        Assert.NotNull(migEx.BackupPath);
        Assert.True(File.Exists(migEx.BackupPath!), "Pre-migration backup must exist after failed migration");
        Assert.True(SqliteDatabase.VerifyDatabaseIntegrity(migEx.BackupPath!), "Pre-migration backup must pass SQLite integrity check");

        // 3. Original DB must NOT be quarantined or wiped to empty!
        Assert.Empty(Directory.GetFiles(_tempDir, "*.corrupt.*"));
        Assert.True(File.Exists(dbPath));
        Assert.True(SqliteDatabase.VerifyDatabaseIntegrity(dbPath));

        // Re-open at current version cleanly and confirm every user row survived + temp table rolled back
        var verifyDb = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        verifyDb.EnsureSchema();
        Assert.Equal(currentVer, verifyDb.GetSchemaVersion());
        Assert.Single(new BookmarkStore(verifyDb).GetAll());
        Assert.Equal("Important Bookmark", new BookmarkStore(verifyDb).GetAll()[0].Title);
        Assert.Single(new HistoryStore(verifyDb).Search("article"));
        Assert.Single(new DownloadStore(verifyDb).GetRecent());

        using var conn = verifyDb.CreateConnection();
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='v_next_temp';";
        Assert.Equal(0L, Convert.ToInt64(checkCmd.ExecuteScalar()));

        // 4. Subsequent corrected migration succeeds cleanly on the preserved database
        SqliteConnection.ClearAllPools();
        var fixedMigrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(nextVer, "Valid next migration", (c, t) =>
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = t;
                cmd.CommandText = "CREATE TABLE IF NOT EXISTS v_next_meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);";
                cmd.ExecuteNonQuery();
            })
        };
        var recoveredDb = new SqliteDatabase(dbPath, fixedMigrations);
        recoveredDb.EnsureSchema();
        Assert.Equal(nextVer, recoveredDb.GetSchemaVersion());
        Assert.Single(new BookmarkStore(recoveredDb).GetAll());
    }

    [Fact]
    public void EnsureSchema_V3ToV4Migration_PreservesDataAndCreatesQuickPinsTable()
    {
        var dbPath = Path.Combine(_tempDir, "v3_to_v4.db");
        var v3Migrations = AppDatabaseMigrations.All.Where(m => m.TargetVersion <= 3).ToList();
        var v3Db = new SqliteDatabase(dbPath, v3Migrations);
        v3Db.EnsureSchema();
        Assert.Equal(3, v3Db.GetSchemaVersion());
        new BookmarkStore(v3Db).Upsert("Pre-V4 Bookmark", "https://example.org/pre-v4");
        new SiteZoomStore(v3Db).SetZoom("https://example.org", 1.25);

        SqliteConnection.ClearAllPools();

        var v4Db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        v4Db.EnsureSchema();
        Assert.Equal(AppDatabaseMigrations.LatestSchemaVersion, v4Db.GetSchemaVersion());
        Assert.Single(new BookmarkStore(v4Db).GetAll());
        Assert.Equal(1.25, new SiteZoomStore(v4Db).GetZoom("https://example.org"));

        var qpStore = new QuickPinStore(v4Db);
        Assert.Empty(qpStore.GetAll());
        Assert.True(qpStore.TryAdd("Mew", "https://github.com/Panav-Payappagoudar/mew", out _, out _));
        Assert.Single(qpStore.GetAll());
    }

    [Fact]
    public void EnsureSchema_BackupFailure_AbortsMigrationBeforeAnyDdl()
    {
        int currentVer = AppDatabaseMigrations.LatestSchemaVersion;
        int nextVer = currentVer + 1;
        var dbPath = Path.Combine(_tempDir, "bak_fail.db");
        var baseDb = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        baseDb.EnsureSchema();
        new BookmarkStore(baseDb).Upsert("Keep Me", "https://example.org/keep");
        SqliteConnection.ClearAllPools();

        // Obstruct .bak.vN path with a directory so SQLite online backup cannot write it
        Directory.CreateDirectory($"{dbPath}.bak.v{currentVer}");

        bool migrationDdlInvoked = false;
        var nextMigrations = new List<DatabaseMigration>(AppDatabaseMigrations.All)
        {
            new(nextVer, "Should not run without verified backup", (_, _) => migrationDdlInvoked = true)
        };

        var upgradeDb = new SqliteDatabase(dbPath, nextMigrations);
        var ex = Assert.Throws<DatabaseMigrationException>(() => upgradeDb.EnsureSchema());
        Assert.Equal(nextVer, ex.TargetVersion);
        Assert.Null(ex.BackupPath);
        Assert.False(migrationDdlInvoked, "Migration DDL must not execute if pre-migration backup fails");
        Assert.Equal(currentVer, new SqliteDatabase(dbPath, AppDatabaseMigrations.All).GetSchemaVersion());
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
        Assert.Equal(AppDatabaseMigrations.LatestSchemaVersion, db.GetSchemaVersion());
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
