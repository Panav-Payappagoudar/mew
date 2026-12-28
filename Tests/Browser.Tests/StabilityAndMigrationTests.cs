using System;
using System.IO;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Xunit;

namespace Browser.Tests;

public class StabilityAndMigrationTests : IDisposable
{
    private readonly string _tempDir;

    public StabilityAndMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewStability_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SqliteDatabase_InitializesSchemaVersion1_AppliesMigrationWithBackup_AndPreservesData()
    {
        var dbPath = Path.Combine(_tempDir, "migrating.db");

        // Step 1: Initialize baseline v1 and write user data
        var dbV1 = new SqliteDatabase(dbPath);
        dbV1.EnsureSchema();
        Assert.Equal(SqliteDatabase.BaselineSchemaVersion, dbV1.GetSchemaVersion());

        var bookmarks = new BookmarkStore(dbV1);
        bookmarks.Upsert("Example", "https://example.org/", "Work");

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        // Step 2: Apply incremental v2 migration and verify backup + existing row preservation
        var migrationV2 = new DatabaseMigration(
            2,
            "Add test migration marker column",
            (conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "ALTER TABLE bookmarks ADD COLUMN notes TEXT NOT NULL DEFAULT '';";
                cmd.ExecuteNonQuery();
            });

        var dbV2 = new SqliteDatabase(dbPath, [migrationV2]);
        dbV2.EnsureSchema();

        Assert.Equal(2, dbV2.GetSchemaVersion());
        Assert.True(File.Exists($"{dbPath}.bak.v1"));

        var preserved = new BookmarkStore(dbV2).GetAll();
        Assert.Single(preserved);
        Assert.Equal("https://example.org/", preserved[0].Url);

        // Idempotent re-init does not re-run v2 migration
        var dbV2Again = new SqliteDatabase(dbPath, [migrationV2]);
        dbV2Again.EnsureSchema();
        Assert.Equal(2, dbV2Again.GetSchemaVersion());
    }

    [Fact]
    public void SqliteDatabase_BackupToFile_CreatesReadableCopy()
    {
        var dbPath = Path.Combine(_tempDir, "source.db");
        var backupPath = Path.Combine(_tempDir, "backups", "manual_backup.db");

        var db = new SqliteDatabase(dbPath);
        db.EnsureSchema();
        new BookmarkStore(db).Upsert("Learn", "https://learn.microsoft.com");

        Assert.True(db.BackupToFile(backupPath));
        Assert.True(File.Exists(backupPath));

        var restored = new SqliteDatabase(backupPath);
        restored.EnsureSchema();
        var items = new BookmarkStore(restored).GetAll();
        Assert.Single(items);
        Assert.Equal("https://learn.microsoft.com", items[0].Url);
    }

    [Fact]
    public void TabManager_Stress500Operations_MaintainsOrderAndActiveTabInvariant()
    {
        var tm = new TabManager();
        var spaceA = tm.ActiveSpaceId;
        var initial = tm.CreateTab("https://start.example", "Start");
        var rng = new Random(42);

        for (int step = 0; step < 500; step++)
        {
            int op = rng.Next(6);
            var currentTabs = tm.GetTabsForSpace(spaceA);
            switch (op)
            {
                case 0:
                    tm.CreateTab($"https://site{step}.example", $"Tab {step}", activate: step % 2 == 0);
                    break;
                case 1 when currentTabs.Count > 0:
                    var pick = currentTabs[rng.Next(currentTabs.Count)];
                    tm.DuplicateTab(pick.Id, activate: false);
                    break;
                case 2 when currentTabs.Count > 1:
                    tm.CloseTab(currentTabs[rng.Next(currentTabs.Count)].Id);
                    break;
                case 3 when currentTabs.Count > 0:
                    tm.TogglePin(currentTabs[rng.Next(currentTabs.Count)].Id);
                    break;
                case 4 when currentTabs.Count > 1:
                    tm.MoveTab(currentTabs[rng.Next(currentTabs.Count)].Id, rng.Next(currentTabs.Count));
                    break;
                case 5:
                    tm.ReopenLastClosedTab();
                    break;
            }

            var verified = tm.GetTabsForSpace(spaceA);
            Assert.NotEmpty(verified);
            Assert.NotNull(tm.ActiveTab);
            for (int i = 0; i < verified.Count; i++)
            {
                Assert.Equal(i, verified[i].OrderIndex);
            }
        }
    }

    [Fact]
    public void WorkspaceManager_RapidSwitchAndDelete_PreservesCleanState()
    {
        var tm = new TabManager();
        var wm = new WorkspaceManager(tm);
        var defaultSpace = wm.ActiveSpace.Id;

        for (int i = 0; i < 15; i++)
        {
            var s = wm.CreateSpace($"Space {i}");
            tm.CreateTab($"https://s{i}.example", $"S{i}");
            wm.SwitchSpace(defaultSpace);
            wm.SwitchSpace(s.Id);
            Assert.True(wm.DeleteSpace(s.Id));
            Assert.Empty(tm.GetTabsForSpace(s.Id));
            Assert.Equal(defaultSpace, wm.ActiveSpace.Id);
        }
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}
