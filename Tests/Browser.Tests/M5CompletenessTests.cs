using System;
using System.IO;
using System.Linq;
using Browser.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class M5CompletenessTests : IDisposable
{
    private readonly string _tempDir;

    public M5CompletenessTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewM5_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SiteZoomStore_V3Migration_PersistsAndClearsPerOriginZoom()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "zoom.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        Assert.Equal(AppDatabaseMigrations.LatestSchemaVersion, db.GetSchemaVersion());

        var zoomStore = new SiteZoomStore(db);
        Assert.Null(zoomStore.GetZoom("https://docs.example.com/guide"));

        zoomStore.SetZoom("https://docs.example.com/page1", 1.35);
        Assert.Equal(1.35, zoomStore.GetZoom("https://docs.example.com/other/page2"));
        Assert.Null(zoomStore.GetZoom("https://other.example.com/"));

        // Clamped within [0.5, 2.5]
        zoomStore.SetZoom("https://tiny.example.com", 0.1);
        Assert.Equal(0.5, zoomStore.GetZoom("https://tiny.example.com"));

        zoomStore.ClearZoom("https://docs.example.com");
        Assert.Null(zoomStore.GetZoom("https://docs.example.com"));
    }

    [Fact]
    public void SiteZoomStore_DefaultZoomPropagation_PreservesPerSiteZoomAndUpdatesUnloadedOrSuspendedTabs()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "zoom_prop.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        var zoomStore = new SiteZoomStore(db);
        zoomStore.SetZoom("https://docs.example.com", 1.5);

        var liveDefaultTab = new Browser.Core.Tabs.BrowserTabModel
        {
            Url = "https://news.example.com/",
            ZoomFactor = 1.25,
            HasCustomZoom = false,
            LifecycleState = Browser.Core.Tabs.TabLifecycleState.Active
        };
        var livePerSiteTab = new Browser.Core.Tabs.BrowserTabModel
        {
            Url = "https://docs.example.com/guide",
            ZoomFactor = 1.5,
            HasCustomZoom = true,
            LifecycleState = Browser.Core.Tabs.TabLifecycleState.Suspended
        };
        var unloadedOldDefaultTab = new Browser.Core.Tabs.BrowserTabModel
        {
            Url = "https://wiki.example.com/",
            ZoomFactor = 1.25,
            HasCustomZoom = false,
            LifecycleState = Browser.Core.Tabs.TabLifecycleState.Unloaded
        };
        var privateCustomTab = new Browser.Core.Tabs.BrowserTabModel
        {
            Url = "https://docs.example.com/",
            IsPrivate = true,
            ZoomFactor = 1.75,
            HasCustomZoom = true,
            LifecycleState = Browser.Core.Tabs.TabLifecycleState.Active
        };

        var liveIds = new[] { liveDefaultTab.Id, livePerSiteTab.Id, privateCustomTab.Id };
        var appliedLive = new System.Collections.Generic.Dictionary<Guid, double>();

        SiteZoomStore.PropagateDefaultZoomToTabs(
            [liveDefaultTab, livePerSiteTab, unloadedOldDefaultTab, privateCustomTab],
            windowIsPrivate: false,
            zoomStore,
            defaultZoomFactor: 1.10,
            id => Array.Exists(liveIds, x => x == id),
            (tab, z) =>
            {
                appliedLive[tab.Id] = z;
                tab.ZoomFactor = z;
            });

        Assert.Equal(1.10, appliedLive[liveDefaultTab.Id]);
        Assert.Equal(1.5, appliedLive[livePerSiteTab.Id]);
        Assert.Equal(1.5, livePerSiteTab.ZoomFactor);
        Assert.Equal(1.10, unloadedOldDefaultTab.ZoomFactor);
        Assert.False(appliedLive.ContainsKey(privateCustomTab.Id));
        Assert.Equal(1.75, privateCustomTab.ZoomFactor);
    }

    [Fact]
    public void ChromiumProfileImporter_ImportsBookmarksAndLockedHistorySafely()
    {
        var localAppData = Path.Combine(_tempDir, "LocalAppData");
        var edgeDefault = Path.Combine(localAppData, "Microsoft", "Edge", "User Data", "Default");
        var chromeProf1 = Path.Combine(localAppData, "Google", "Chrome", "User Data", "Profile 1");
        Directory.CreateDirectory(edgeDefault);
        Directory.CreateDirectory(chromeProf1);

        var bookmarksJson = """
        {
          "roots": {
            "bookmark_bar": {
              "children": [
                { "type": "url", "name": "Mew Repo", "url": "https://github.com/Panav-Payappagoudar/mew" },
                { "type": "url", "name": "Bad JS", "url": "javascript:alert(1)" },
                {
                  "type": "folder",
                  "name": "Engineering",
                  "children": [
                    { "type": "url", "name": "DotNet Docs", "url": "https://learn.microsoft.com/dotnet" }
                  ]
                }
              ]
            },
            "other": {
              "children": [
                { "type": "url", "name": "SQLite", "url": "https://sqlite.org/" }
              ]
            }
          }
        }
        """;
        File.WriteAllText(Path.Combine(edgeDefault, "Bookmarks"), bookmarksJson);
        File.WriteAllText(Path.Combine(chromeProf1, "Bookmarks"), """{"roots":{"bookmark_bar":{"children":[]}}}""");

        // Create simulated Chromium History SQLite DB and hold it open with ReadWrite share (simulating running browser)
        var histPath = Path.Combine(edgeDefault, "History");
        using (var histConn = new SqliteConnection($"Data Source={histPath};Pooling=False"))
        {
            histConn.Open();
            using var cmd = histConn.CreateCommand();
            cmd.CommandText =
                """
                CREATE TABLE urls (id INTEGER PRIMARY KEY, url TEXT, title TEXT, last_visit_time INTEGER);
                INSERT INTO urls (url, title, last_visit_time) VALUES
                  ('https://github.com/Panav-Payappagoudar/mew', 'Mew on GitHub', 13380000000000000),
                  ('file:///C:/secret.html', 'Local Skip', 13380000000000000);
                """;
            cmd.ExecuteNonQuery();
        }

        using var sharedOpenStream = new FileStream(histPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var detected = ChromiumProfileImporter.DetectAvailableProfiles(localAppData);
        Assert.Equal(2, detected.Count);
        Assert.Contains(detected, p => p.BrowserName == "Microsoft Edge" && p.ProfileDirectoryName == "Default" && p.HasBookmarks && p.HasHistory);
        Assert.Contains(detected, p => p.BrowserName == "Google Chrome" && p.ProfileDirectoryName == "Profile 1");

        var mewDb = new SqliteDatabase(Path.Combine(_tempDir, "mew.db"), AppDatabaseMigrations.All);
        mewDb.EnsureSchema();
        var bmStore = new BookmarkStore(mewDb);
        var histStore = new HistoryStore(mewDb);

        var summary = ChromiumProfileImporter.ImportFromProfileDirectory(
            "Microsoft Edge",
            "Default",
            edgeDefault,
            bmStore,
            histStore);

        Assert.Equal(3, summary.BookmarksImported);
        Assert.Equal(1, summary.HistoryImported);

        var allBm = bmStore.GetAll();
        Assert.Contains(allBm, b => b.Url == "https://github.com/Panav-Payappagoudar/mew" && b.ShowOnBar);
        Assert.Contains(allBm, b => b.Url == "https://learn.microsoft.com/dotnet" && b.Folder == "Bookmarks Bar/Engineering");
        Assert.Contains(allBm, b => b.Url == "https://sqlite.org/");
        Assert.DoesNotContain(allBm, b => b.Url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase));

        var allHist = histStore.Search("github.com");
        Assert.Single(allHist);
        // 13380000000000000 Chrome WebKit microseconds since 1601-01-01 is 2024-12-27 (preserved rather than overwritten with today's UTC date)
        var expectedVisitUtc = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(13380000000000000L * 10);
        Assert.Equal(expectedVisitUtc, allHist[0].LastVisitedUtc);
        Assert.Empty(histStore.Search("secret.html"));

        // Verify large batch import scales cleanly in a single transaction
        var batchDbPath = Path.Combine(edgeDefault, "History");
        using (var histConn2 = new SqliteConnection($"Data Source={batchDbPath};Pooling=False"))
        {
            histConn2.Open();
            using var tx = histConn2.BeginTransaction();
            using var ins = histConn2.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO urls (url, title, last_visit_time) VALUES ($u, $t, $ts);";
            var pu = ins.Parameters.Add("$u", SqliteType.Text);
            var pt = ins.Parameters.Add("$t", SqliteType.Text);
            var pts = ins.Parameters.Add("$ts", SqliteType.Integer);
            for (int i = 0; i < 250; i++)
            {
                pu.Value = $"https://batch.example.org/page/{i}";
                pt.Value = $"Batch {i}";
                pts.Value = 13380000000000000L + (i * 1_000_000L);
                ins.ExecuteNonQuery();
            }
            tx.Commit();
        }

        var summary2 = ChromiumProfileImporter.ImportFromProfileDirectory("Microsoft Edge", "Default", edgeDefault, bmStore, histStore);
        Assert.Equal(3, bmStore.GetAll().Count);
        Assert.Equal(251, summary2.HistoryImported);
        Assert.Single(histStore.Search("github.com"));
        Assert.Equal(250, histStore.Search("batch.example.org", 500).Count);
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
