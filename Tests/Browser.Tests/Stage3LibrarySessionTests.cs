using System;
using System.IO;
using System.Linq;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class Stage3LibrarySessionTests : IDisposable
{
    private readonly string _tempDir;

    public Stage3LibrarySessionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewStage3_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void AppDatabaseMigrations_UpgradesV1ToV2WithBackup_AndSupportsV2Features()
    {
        var dbPath = Path.Combine(_tempDir, "app.db");
        var v1 = new SqliteDatabase(dbPath);
        v1.EnsureSchema();
        Assert.Equal(SqliteDatabase.BaselineSchemaVersion, v1.GetSchemaVersion());

        new BookmarkStore(v1).Upsert("Legacy Site", "https://legacy.example", "Bookmarks");
        SqliteConnection.ClearAllPools();

        var v2 = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        v2.EnsureSchema();
        Assert.Equal(AppDatabaseMigrations.LatestSchemaVersion, v2.GetSchemaVersion());
        Assert.True(File.Exists($"{dbPath}.bak.v1"));

        var storeV2 = new BookmarkStore(v2);
        var loaded = storeV2.GetAll();
        Assert.Single(loaded);
        Assert.Equal("https://legacy.example", loaded[0].Url);

        storeV2.Upsert("Pinned Bar", "https://bar.example", "Bookmarks Bar", showOnBar: true);
        Assert.Single(storeV2.GetToolbarBookmarks());
    }

    [Fact]
    public void BookmarkStore_NestedFolders_Duplicates_AndHtmlRoundTripWork()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "bm.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        var store = new BookmarkStore(db);

        store.CreateFolder("Work/Engineering/Specs");
        var b1 = store.Upsert("Docs Slash", "https://docs.example.org/guide/", "Work/Engineering", showOnBar: false);
        var b2 = store.Upsert("Docs Hash", "https://docs.example.org/guide#intro", "Bookmarks", showOnBar: true);
        store.Upsert("Main Bar", "https://news.example.org", "Bookmarks Bar", showOnBar: true);

        Assert.Contains("Work/Engineering/Specs", store.GetFolders());
        Assert.Single(store.FindDuplicateGroups());
        int removed = store.RemoveDuplicates();
        Assert.Equal(1, removed);

        var survivor = store.GetAll().First(x => x.Url.Contains("docs.example.org", StringComparison.OrdinalIgnoreCase));
        Assert.True(store.UpdateBookmark(survivor.Id, "Guide Updated", "https://docs.example.org/guide/", "Work/Engineering/Specs", true));
        Assert.Equal(2, store.GetToolbarBookmarks().Count);

        var html = store.ExportToHtml();
        var injectedHtml = html + "\n<DT><A HREF=\"javascript:alert(1)\">Bad</A>";

        store.ClearAll();
        Assert.Empty(store.GetAll());

        int imported = store.ImportFromHtml(injectedHtml);
        Assert.Equal(2, imported);
        Assert.DoesNotContain(store.GetAll(), x => x.Url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(store.GetAll(), x => x.Folder.Contains("Engineering", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void HistoryStore_DateGrouping_AndDeleteSinceTimeRangeWork()
    {
        var dbPath = Path.Combine(_tempDir, "hist.db");
        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();
        var store = new HistoryStore(db);

        var now = DateTimeOffset.UtcNow;
        using (var conn = db.CreateConnection())
        {
            void InsertRaw(string url, DateTimeOffset ts)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO history (url, title, visit_count, last_visited_utc) VALUES ($u, $u, 1, $ts)";
                cmd.Parameters.AddWithValue("$u", url);
                cmd.Parameters.AddWithValue("$ts", ts.ToString("O"));
                cmd.ExecuteNonQuery();
            }

            InsertRaw("https://old.example", now.AddDays(-5));
            InsertRaw("https://recent.example", now.AddMinutes(-15));
        }

        int deleted = store.DeleteSince(now.AddHours(-1));
        Assert.Equal(1, deleted);

        var remaining = store.Search();
        Assert.Single(remaining);
        Assert.Equal("https://old.example", remaining[0].Url);

        var refLocalNow = DateTimeOffset.Now;
        var todayUtc = refLocalNow.ToUniversalTime();
        var yesterdayUtc = refLocalNow.AddDays(-1).ToUniversalTime();
        Assert.Equal("Today", HistoryStore.GetDateBucketLabel(todayUtc, refLocalNow));
        Assert.Equal("Yesterday", HistoryStore.GetDateBucketLabel(yesterdayUtc, refLocalNow));
    }

    [Fact]
    public void ClosedTabStore_RoundTripsOrderedClosedHistoryAcrossRestart()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "closed.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        var closedStore = new ClosedTabStore(db);
        var tm1 = new TabManager();
        tm1.TabClosedRecorded += e => closedStore.Push(e);

        var t1 = tm1.CreateTab("https://first.example", "First");
        var t2 = tm1.CreateTab("https://second.example", "Second");
        tm1.CloseTab(t1.Id);
        System.Threading.Thread.Sleep(15);
        tm1.CloseTab(t2.Id);

        // Simulate restart with fresh TabManager
        var tm2 = new TabManager();
        tm2.TabRestored += _ => closedStore.PopLatest();
        tm2.LoadClosedHistory(closedStore.GetRecent(30));

        Assert.True(tm2.CanReopenClosedTab);
        var restored1 = tm2.ReopenLastClosedTab();
        Assert.Equal("https://second.example", restored1?.Url);

        var restored2 = tm2.ReopenLastClosedTab();
        Assert.Equal("https://first.example", restored2?.Url);
        Assert.Empty(closedStore.GetRecent(10));
    }

    [Fact]
    public void DownloadStore_UpsertsUpdatesStateAndClearsCleanly()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "dl.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        var store = new DownloadStore(db);

        var id = Guid.NewGuid();
        var started = DateTimeOffset.UtcNow;
        store.Upsert(new DownloadRecord(
            id,
            "https://github.com/Panav-Payappagoudar/mew/releases/download/v1.4.9/MewBrowserSetup-win-x64.exe",
            "MewBrowserSetup-win-x64.exe",
            @"C:\Downloads\MewBrowserSetup-win-x64.exe",
            4096,
            0,
            "InProgress",
            started,
            null));

        store.Upsert(new DownloadRecord(
            id,
            "https://github.com/Panav-Payappagoudar/mew/releases/download/v1.4.9/MewBrowserSetup-win-x64.exe",
            "MewBrowserSetup-win-x64.exe",
            @"C:\Downloads\MewBrowserSetup-win-x64.exe",
            4096,
            4096,
            "Completed",
            started,
            DateTimeOffset.UtcNow));

        var recent = store.GetRecent(10);
        Assert.Single(recent);
        Assert.Equal("Completed", recent[0].State);
        Assert.Equal(4096, recent[0].ReceivedBytes);
        Assert.NotNull(recent[0].CompletedUtc);

        store.ClearAll();
        Assert.Empty(store.GetRecent(10));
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
