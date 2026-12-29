using System;
using System.IO;
using System.Text;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Utilities;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class QuickPinsAndPolicyTests : IDisposable
{
    private readonly string _tempDir;

    public QuickPinsAndPolicyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewQP_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void QuickPinStore_StartsEmpty_NeverAutoPopulatesFromHistoryOrBookmarks()
    {
        var dbPath = Path.Combine(_tempDir, "qp_empty.db");
        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();

        var history = new HistoryStore(db);
        history.RecordVisit("https://mail.google.com", "Gmail");
        history.RecordVisit("https://en.wikipedia.org", "Wikipedia");

        var bookmarks = new BookmarkStore(db);
        bookmarks.Upsert("GitHub", "https://github.com", showOnBar: true);

        var pins = new QuickPinStore(db);
        Assert.Empty(pins.GetAll());
    }

    [Fact]
    public void QuickPinStore_SupportsManualAddEditReorderRemoveAndValidation()
    {
        var dbPath = Path.Combine(_tempDir, "qp_crud.db");
        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();
        var pins = new QuickPinStore(db);

        // Reject invalid / dangerous URLs
        Assert.False(pins.TryAdd("Bad JS", "javascript:alert(1)", out _, out _));
        Assert.False(pins.TryAdd("Empty", "   ", out _, out _));

        // Add normalized URL and duplicate check
        Assert.True(pins.TryAdd("GitHub", "github.com", out var gh, out var err));
        Assert.Null(err);
        Assert.NotNull(gh);
        Assert.Equal("https://github.com/", gh!.Url);

        Assert.False(pins.TryAdd("Dup GitHub", "https://github.com/", out _, out var dupErr));
        Assert.Contains("already exists", dupErr, StringComparison.OrdinalIgnoreCase);

        Assert.True(pins.TryAdd("Docs", "https://learn.microsoft.com/en-us/windows/", out var docs, out _));
        Assert.NotNull(docs);

        // Edit existing pin
        Assert.True(pins.TryUpdate(docs!.Id, "Windows Dev Docs", "https://learn.microsoft.com/", out var editErr));
        Assert.Null(editErr);

        // Reorder and verify persistence across restart (fresh Store + DB instance)
        Assert.True(pins.MoveByOffset(docs.Id, -1));
        SqliteConnection.ClearAllPools();

        var dbReloaded = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        dbReloaded.EnsureSchema();
        var pinsReloaded = new QuickPinStore(dbReloaded);
        var ordered = pinsReloaded.GetAll();

        Assert.Equal(2, ordered.Count);
        Assert.Equal("Windows Dev Docs", ordered[0].Title);
        Assert.Equal("GitHub", ordered[1].Title);

        // Remove leaves proper single item and then empty state
        pinsReloaded.Remove(ordered[0].Id);
        Assert.Single(pinsReloaded.GetAll());
        pinsReloaded.Remove(ordered[1].Id);
        Assert.Empty(pinsReloaded.GetAll());
    }

    [Fact]
    public void FaviconDiscovery_ExtractsLinksPrioritizingStandardIconAndValidatesRasterMagic()
    {
        const string html = """
            <html><head>
              <link rel="apple-touch-icon" href="/apple-icon.png">
              <link rel="icon" type="image/svg+xml" href="/logo.svg">
              <link rel="shortcut icon" href="../assets/favicon-32.png">
            </head></html>
            """;

        var urls = FaviconDiscovery.ExtractCandidateIconUrls("https://docs.example.com/guide/intro.html", html);
        Assert.Contains("https://docs.example.com/assets/favicon-32.png", urls);
        Assert.Contains("https://docs.example.com/apple-icon.png", urls);
        Assert.Contains("https://docs.example.com/favicon.ico", urls);
        Assert.DoesNotContain(urls, u => u.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("https://docs.example.com/assets/favicon-32.png", urls[0]);

        byte[] pngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];
        byte[] icoMagic = [0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x10, 0x10];
        byte[] htmlError = Encoding.UTF8.GetBytes("<!DOCTYPE html><html>404</html>");

        Assert.True(FaviconDiscovery.IsSupportedRasterImageBytes(pngMagic));
        Assert.True(FaviconDiscovery.IsSupportedRasterImageBytes(icoMagic));
        Assert.False(FaviconDiscovery.IsSupportedRasterImageBytes(htmlError));
        Assert.False(FaviconDiscovery.IsSupportedRasterImageBytes([]));
    }

    [Fact]
    public void WindowClosePolicy_FollowsConventionalCtrlWSemantics()
    {
        Assert.Equal(CtrlWAction.CloseActiveTab, WindowClosePolicy.DetermineCtrlWAction(3, 1, false));
        Assert.Equal(CtrlWAction.CloseActiveTab, WindowClosePolicy.DetermineCtrlWAction(2, 2, true));
        Assert.Equal(CtrlWAction.CloseWindow, WindowClosePolicy.DetermineCtrlWAction(1, 2, false));
        Assert.Equal(CtrlWAction.CloseWindow, WindowClosePolicy.DetermineCtrlWAction(1, 1, true));
        Assert.Equal(CtrlWAction.CloseApplicationWithOptionalConfirm, WindowClosePolicy.DetermineCtrlWAction(1, 1, false));
    }

    [Fact]
    public void TabManager_TryCloseAndInsertOrder_BehavePredictably()
    {
        var tm = new TabManager { OpenNewTabsAtEnd = false };
        var t1 = tm.CreateTab("https://a.com", "A", activate: true);
        var t2 = tm.CreateTab("https://b.com", "B", activate: true);
        tm.SelectTab(t1.Id);
        var insertedNext = tm.CreateTab("https://c.com", "C", activate: true);

        var ordered = tm.GetTabsForSpace(tm.ActiveSpaceId);
        Assert.Equal([t1.Id, insertedNext.Id, t2.Id], new[] { ordered[0].Id, ordered[1].Id, ordered[2].Id });

        Assert.True(tm.TryCloseTabOrRequestWindowClose(insertedNext.Id));
        Assert.True(tm.TryCloseTabOrRequestWindowClose(t2.Id));
        Assert.Single(tm.Tabs);

        // Closing the final remaining tab records closed history and returns false so the window closes (retaining the tab if user cancels)
        Assert.False(tm.TryCloseTabOrRequestWindowClose(t1.Id));
        Assert.Single(tm.Tabs);
        Assert.True(tm.CanReopenClosedTab);
    }

    [Fact]
    public void BrowserSettings_CategoryResetAndLegacyMigration_PreserveSemantics()
    {
        var dbPath = Path.Combine(_tempDir, "settings_legacy.db");
        var db = new SqliteDatabase(dbPath, AppDatabaseMigrations.All);
        db.EnsureSchema();

        var legacyJson = """
            {
              "RestoreLastSession": false,
              "IsSidebarExpanded": false,
              "Theme": 1
            }
            """;
        var store = new SettingsStore(db);
        // Save serialized legacy-equivalent settings via SettingsStore directly into settings kv table
        using (var conn = db.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT OR REPLACE INTO settings(key, value) VALUES ('browser_settings_v1', $v);";
            cmd.Parameters.AddWithValue("$v", legacyJson);
            cmd.ExecuteNonQuery();
        }

        var loaded = store.Load();
        Assert.Equal(StartupBehavior.OpenNewTabPage, loaded.StartupBehavior);
        Assert.Equal(SidebarBehaviorMode.AlwaysCollapsed, loaded.SidebarMode);
        Assert.Equal(AppThemeMode.Light, loaded.Theme);

        loaded.ShowHomeButtonOnToolbar = false;
        loaded.RestoreDefaultToolbar();
        Assert.True(loaded.ShowHomeButtonOnToolbar);

        loaded.HomepageUrl = "https://news.ycombinator.com";
        loaded.ResetCategory("general");
        Assert.Equal("mew://newtab", loaded.HomepageUrl);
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
