using System;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Downloads;
using Browser.ViewModels;

namespace Browser.Services;

public sealed class WindowSessionContext
{
    public Guid WindowId { get; } = Guid.NewGuid();
    public bool IsPrivateWindow { get; }
    public bool WasCrashRecovered { get; }
    public ITabManager TabManager { get; }
    public WorkspaceManager WorkspaceManager { get; }
    public SplitViewState SplitView { get; }
    public SidebarViewModel Sidebar { get; }
    public OmniboxSuggestionService Suggestions { get; }
    public SessionPersistenceService? SessionPersistence { get; }

    public WindowSessionContext(
        bool isPrivateWindow,
        bool wasCrashRecovered,
        BrowserSettings settings,
        BookmarkStore bookmarks,
        HistoryStore history,
        ITabManager tabManager,
        WorkspaceManager workspaceManager,
        SplitViewState splitView,
        FaviconCacheService faviconCache,
        DownloadManagerService downloadManager,
        SessionPersistenceService? sessionPersistence = null)
    {
        IsPrivateWindow = isPrivateWindow;
        WasCrashRecovered = wasCrashRecovered;
        TabManager = tabManager;
        WorkspaceManager = workspaceManager;
        SplitView = splitView;
        SessionPersistence = sessionPersistence;
        Sidebar = new SidebarViewModel(tabManager, workspaceManager, settings, faviconCache, downloadManager);
        Suggestions = new OmniboxSuggestionService(tabManager, bookmarks, history);
    }
}
