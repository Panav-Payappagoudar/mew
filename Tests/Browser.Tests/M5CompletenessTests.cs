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
        Assert.Equal(3, db.GetSchemaVersion());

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
        Assert.Empty(histStore.Search("secret.html"));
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
