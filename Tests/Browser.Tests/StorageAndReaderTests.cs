using System;
using System.IO;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.ReaderMode;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Xunit;

namespace Browser.Tests;

public class StorageAndReaderTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteDatabase _db;

    public StorageAndReaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new SqliteDatabase(Path.Combine(_tempDir, "test.db"));
        _db.EnsureSchema();
    }

    [Fact]
    public void SettingsStore_RoundTripsSettings()
    {
        var store = new SettingsStore(_db);
        var settings = new BrowserSettings
        {
            DefaultSearchEngineId = "duckduckgo",
            Theme = AppThemeMode.Light,
            SuspensionTimeoutSeconds = 120,
            AdBlockingEnabled = false
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal("duckduckgo", loaded.DefaultSearchEngineId);
        Assert.Equal(AppThemeMode.Light, loaded.Theme);
        Assert.Equal(120, loaded.SuspensionTimeoutSeconds);
        Assert.False(loaded.AdBlockingEnabled);
    }

    [Fact]
    public void BookmarkAndHistoryStores_SearchAndDeleteWork()
    {
        var bookmarks = new BookmarkStore(_db);
        var history = new HistoryStore(_db);

        bookmarks.Upsert("GitHub", "https://github.com", "Dev");
        Assert.True(bookmarks.IsBookmarked("https://github.com"));
        Assert.Single(bookmarks.GetAll("git"));

        history.RecordVisit("https://github.com", "GitHub");
        history.RecordVisit("https://github.com", "GitHub");
        var hits = history.Search("github");
        Assert.Single(hits);
        Assert.Equal(2, hits[0].VisitCount);

        bookmarks.RemoveByUrl("https://github.com");
        Assert.False(bookmarks.IsBookmarked("https://github.com"));
    }

    [Fact]
    public void SessionStore_ExcludesPrivateTabsAndLoadsUnloaded()
    {
        var sessionStore = new SessionStore(_db);
        var spaceId = Guid.NewGuid();
        var normal = new BrowserTabModel { SpaceId = spaceId, Title = "Docs", Url = "https://learn.microsoft.com", IsPinned = true };
        var secret = new BrowserTabModel { SpaceId = spaceId, Title = "Secret", Url = "https://private.example", IsPrivate = true };

        sessionStore.Save([normal, secret], []);
        var loaded = sessionStore.Load();

        Assert.Single(loaded.Tabs);
        Assert.Equal("https://learn.microsoft.com", loaded.Tabs[0].Url);
        Assert.True(loaded.Tabs[0].IsPinned);
        Assert.Equal(TabLifecycleState.Unloaded, loaded.Tabs[0].LifecycleState);
    }

    [Fact]
    public void WorkspaceManager_SwitchesSpacesPreservingTabsPerSpace()
    {
        var tabs = new TabManager();
        var spaces = new WorkspaceManager(tabs);
        var personalId = spaces.ActiveSpace.Id;
        var personalTab = tabs.CreateTab("https://github.com", "GitHub");

        var work = spaces.CreateSpace("Work");
        Assert.Equal(work.Id, spaces.ActiveSpace.Id);
        Assert.Single(tabs.GetTabsForSpace(work.Id));

        spaces.SwitchSpace(personalId);
        Assert.Equal(personalId, spaces.ActiveSpace.Id);
        Assert.Equal(personalTab.Id, tabs.ActiveTab?.Id);
    }

    [Fact]
    public void OmniboxSuggestionService_PrioritizesOpenTabsBookmarksAndHistory()
    {
        var tabs = new TabManager();
        tabs.CreateTab("https://en.wikipedia.org/wiki/Windows", "Windows - Wikipedia");
        var bookmarks = new BookmarkStore(_db);
        bookmarks.Upsert("WinUI Docs", "https://learn.microsoft.com/windows/apps/winui/", "Dev");
        var history = new HistoryStore(_db);
        history.RecordVisit("https://win.example.com", "Win Example");

        var svc = new OmniboxSuggestionService(tabs, bookmarks, history);
        var suggestions = svc.GetSuggestions("win", SearchEngineRegistry.GetById("google"), preferHttps: true);

        Assert.Contains(suggestions, s => s.Kind == SuggestionKind.OpenTab);
        Assert.Contains(suggestions, s => s.Kind == SuggestionKind.Bookmark);
        Assert.Contains(suggestions, s => s.Kind == SuggestionKind.History);
    }

    [Fact]
    public void ReaderHtmlBuilder_EncodesTextAndFiltersUnsafeImageUrls()
    {
        var json = """
        {
          "title": "Hello <script>alert(1)</script>",
          "byline": "Author",
          "siteName": "Example",
          "url": "https://example.com/post",
          "blocks": [
            { "type": "p", "text": "Paragraph with <b>html</b> text." },
            { "type": "img", "src": "javascript:alert(1)", "alt": "bad" },
            { "type": "img", "src": "https://example.com/photo.jpg", "alt": "good" }
          ]
        }
        """;

        var parsed = ReaderHtmlBuilder.ParseExtractedJson(json);
        Assert.NotNull(parsed);
        var html = ReaderHtmlBuilder.BuildReaderHtml(parsed!, fontSizePx: 20, darkTheme: true);

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("javascript:alert(1)", html);
        Assert.Contains("https://example.com/photo.jpg", html);
    }

    [Fact]
    public void SqliteDatabase_RecoversCleanlyFromCorruptedFile()
    {
        var corruptPath = Path.Combine(_tempDir, "corrupt_mew.db");
        File.WriteAllText(corruptPath, "THIS IS NOT A VALID SQLITE FILE!!!");

        var recoveredDb = new SqliteDatabase(corruptPath);
        recoveredDb.EnsureSchema();

        Assert.True(recoveredDb.WasDatabaseRecovered);
        var store = new BookmarkStore(recoveredDb);
        store.Upsert("Recovered", "https://example.com");
        Assert.Single(store.GetAll());
        Assert.NotEmpty(Directory.GetFiles(_tempDir, "corrupt_mew.db.corrupt.*"));
    }

    [Fact]
    public void SettingsStore_And_WindowPlacementCalculator_HandleMultiMonitorDisconnectsAndScaling()
    {
        var store = new SettingsStore(_db);
        var offscreenSaved = new WindowPlacementState(3200, 120, 1400, 900, IsMaximized: false);
        store.SaveWindowPlacement(offscreenSaved);

        var loaded = store.LoadWindowPlacement();
        Assert.NotNull(loaded);
        Assert.Equal(3200, loaded!.X);

        var primary = new PixelRect(0, 0, 1920, 1152);
        var safeAfterDisconnect = WindowPlacementCalculator.ClampToMonitorWorkArea(
            loaded,
            [primary],
            primary,
            rasterizationScale: 1.5);

        Assert.True(safeAfterDisconnect.X >= primary.X);
        Assert.True(safeAfterDisconnect.Y >= primary.Y);
        Assert.True(safeAfterDisconnect.X + safeAfterDisconnect.Width <= primary.X + primary.Width);
        Assert.True(safeAfterDisconnect.Y + safeAfterDisconnect.Height <= primary.Y + primary.Height);

        var tiny = WindowPlacementCalculator.ClampToMonitorWorkArea(
            new WindowPlacementState(100, 100, 200, 150, IsMaximized: false),
            [primary],
            primary,
            rasterizationScale: 2.0);
        Assert.Equal(1040, tiny.Width);
        Assert.Equal(800, tiny.Height);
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
