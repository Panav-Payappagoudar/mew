using System;
using System.IO;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Xunit;

namespace Browser.Tests;

public class Stage2NavigationAndPopupTests
{
    [Fact]
    public void RemoveTabWithoutRecordingHistory_RemovesTabWithoutClosedHistoryEntry()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://one.example", "One");
        var t2 = manager.CreateTab("https://two.example", "Two");

        manager.RemoveTabWithoutRecordingHistory(t2.Id);

        Assert.Single(manager.Tabs);
        Assert.Equal(t1.Id, manager.ActiveTab?.Id);
        Assert.False(manager.CanReopenClosedTab);
        Assert.Empty(manager.ClosedHistory);
    }

    [Fact]
    public void PopupPolicy_AllowsUserInitiatedPopupAndChoosesPopupWindowWhenSized()
    {
        Assert.Equal(
            PopupDisposition.OpenPopupWindow,
            PopupPolicy.Evaluate(isUserInitiated: true, hasExplicitPopupFeatures: true, savedPermissionDecision: null));

        Assert.Equal(
            PopupDisposition.OpenTab,
            PopupPolicy.Evaluate(isUserInitiated: true, hasExplicitPopupFeatures: false, savedPermissionDecision: null));
    }

    [Fact]
    public void PopupPolicy_BlocksUnsolicitedPopupUnlessAllowlisted()
    {
        Assert.Equal(
            PopupDisposition.BlockUnsolicited,
            PopupPolicy.Evaluate(isUserInitiated: false, hasExplicitPopupFeatures: true, savedPermissionDecision: null));

        Assert.Equal(
            PopupDisposition.OpenPopupWindow,
            PopupPolicy.Evaluate(isUserInitiated: false, hasExplicitPopupFeatures: true, savedPermissionDecision: "Allow"));

        Assert.Equal(
            PopupDisposition.BlockUnsolicited,
            PopupPolicy.Evaluate(isUserInitiated: true, hasExplicitPopupFeatures: true, savedPermissionDecision: "Deny"));
    }

    [Fact]
    public void PopupPolicy_TryExtractOrigin_OnlyAcceptsHttpAndHttps()
    {
        Assert.Equal("https://accounts.google.com", PopupPolicy.TryExtractOrigin("https://accounts.google.com/o/oauth2/v2/auth?client_id=1"));
        Assert.Equal("http://127.0.0.1:8080", PopupPolicy.TryExtractOrigin("http://127.0.0.1:8080/login"));
        Assert.Null(PopupPolicy.TryExtractOrigin("about:blank"));
        Assert.Null(PopupPolicy.TryExtractOrigin("file:///C:/test.html"));
    }

    [Fact]
    public void OmniboxSuggestionService_ScopeFiltersAndCrossWindowTabsWork()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mew_omnibox_{Guid.NewGuid():N}.db");
        try
        {
            var db = new SqliteDatabase(dbPath);
            var bookmarks = new BookmarkStore(db);
            var history = new HistoryStore(db);
            var tabs = new TabManager();
            var localTab = tabs.CreateTab("https://github.com/dotnet", "dotnet");

            bookmarks.Upsert("MS Docs", "https://docs.microsoft.com", "Dev");
            history.RecordVisit("https://reddit.com", "Reddit");

            var extWinId = Guid.NewGuid();
            var extTabId = Guid.NewGuid();
            var svc = new OmniboxSuggestionService(
                tabs,
                bookmarks,
                history,
                q => string.IsNullOrEmpty(q) || "oauth".Contains(q, StringComparison.OrdinalIgnoreCase)
                    ? [new OmniboxSuggestion(SuggestionKind.OpenTab, "OAuth Console", "https://auth.example", "Window 2", extTabId, extWinId)]
                    : []);

            var engine = SearchEngineRegistry.GetById("google");
            var tabScope = svc.GetSuggestions("@tabs oauth", engine, true);
            Assert.Single(tabScope);
            Assert.Equal(extWinId, tabScope[0].WindowId);
            Assert.Equal(extTabId, tabScope[0].TabId);

            var bmScope = svc.GetSuggestions("@bookmarks docs", engine, true);
            Assert.Single(bmScope);
            Assert.Equal(SuggestionKind.Bookmark, bmScope[0].Kind);

            var histScope = svc.GetSuggestions("@history reddit", engine, true);
            Assert.Single(histScope);
            Assert.Equal(SuggestionKind.History, histScope[0].Kind);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
