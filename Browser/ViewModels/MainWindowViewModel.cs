using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Browser.BrowserEngine;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Browser.ViewModels;

public sealed record CommandPaletteEntry(
    string Title,
    string Subtitle,
    string ShortcutHint,
    Action Execute);

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly BrowserSettings _settings;
    private readonly BookmarkStore _bookmarks;
    private readonly QuickPinStore? _quickPinStore;
    private readonly HistoryStore _history;
    private readonly FilterEngine _filterEngine;
    private readonly AdBlockStore _adBlockStore;
    private readonly SitePermissionStore _permissionStore;
    private readonly WorkspaceManager _workspaceManager;
    private readonly OmniboxSuggestionService _suggestionsService;
    private readonly FaviconCacheService? _faviconCache;
    private readonly Guid _windowId;
    private readonly WindowCoordinationCallbacks? _coordinator;

    public bool IsPrivateWindow { get; }
    public ITabManager TabManager { get; }
    public SidebarViewModel Sidebar { get; }
    public SplitViewState SplitView { get; }
    public ObservableCollection<OmniboxSuggestion> Suggestions { get; } = [];
    public ObservableCollection<QuickPinItemViewModel> QuickPins { get; } = [];
    public ObservableCollection<BookmarkEntry> BookmarksBarItems { get; } = [];
    public ObservableCollection<CommandPaletteEntry> PaletteItems { get; } = [];

    [ObservableProperty]
    public partial string AddressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "New Tab";

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool CanGoBack { get; set; }

    [ObservableProperty]
    public partial bool CanGoForward { get; set; }

    [ObservableProperty]
    public partial bool IsStartPageVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorHeadline { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FailedUrl { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChromeVisible))]
    public partial bool IsFullScreen { get; set; }

    public bool IsChromeVisible => !IsFullScreen;

    [ObservableProperty]
    public partial string ZoomDisplay { get; set; } = "100%";

    [ObservableProperty]
    public partial bool ShowZoomBadge { get; set; }

    [ObservableProperty]
    public partial bool IsCurrentPageBookmarked { get; set; }

    [ObservableProperty]
    public partial bool CanShowPageTools { get; set; }

    [ObservableProperty]
    public partial bool IsSuggestionsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplitPrimaryFocused))]
    [NotifyPropertyChangedFor(nameof(IsSplitSecondaryFocused))]
    public partial bool IsSplitViewActive { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplitPrimaryFocused))]
    public partial bool IsPrimaryPaneFocused { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplitSecondaryFocused))]
    public partial bool IsSecondaryPaneFocused { get; set; }

    public bool IsSplitPrimaryFocused => IsSplitViewActive && IsPrimaryPaneFocused;
    public bool IsSplitSecondaryFocused => IsSplitViewActive && IsSecondaryPaneFocused;

    [ObservableProperty]
    public partial bool HasQuickPins { get; set; }

    [ObservableProperty]
    public partial bool HasNoQuickPins { get; set; }

    [ObservableProperty]
    public partial bool ShowQuickPinsSection { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHomeButton { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowSidebarButton { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowBookmarksButton { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHistoryButton { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowDownloadsButton { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowSplitViewButton { get; set; } = true;

    [ObservableProperty]
    public partial bool IsCommandPaletteOpen { get; set; }

    [ObservableProperty]
    public partial string CommandPaletteQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasEmptyCommandPaletteResults { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommandPaletteMenuText))]
    public partial string CommandPaletteShortcutDisplay { get; set; } = ShortcutRegistry.DefaultCommandPaletteShortcut;

    public string CommandPaletteMenuText => $"Command Palette ({CommandPaletteShortcutDisplay})";

    [ObservableProperty]
    public partial string SiteSecurityGlyph { get; set; } = "\uE83D";

    [ObservableProperty]
    public partial string SiteCertificateDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSiteCertificateDetail { get; set; }

    [ObservableProperty]
    public partial string SiteMixedContentDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSiteMixedContentDetail { get; set; }

    [ObservableProperty]
    public partial bool HasActiveSiteHost { get; set; }

    [ObservableProperty]
    public partial string SiteHostLabel { get; set; } = "Mew Start Page";

    [ObservableProperty]
    public partial string SiteSecurityLabel { get; set; } = "Local native view";

    [ObservableProperty]
    public partial bool IsCurrentSiteSecure { get; set; }

    [ObservableProperty]
    public partial bool IsCurrentSiteAllowlisted { get; set; }

    [ObservableProperty]
    public partial string SiteAllowlistButtonText { get; set; } = "Pause blocking on this site";

    [ObservableProperty]
    public partial string SiteShieldSummary { get; set; } = "Ad & tracker blocking active";

    [ObservableProperty]
    public partial string SitePermissionsSummary { get; set; } = "Permissions: Default (prompt on request)";

    [ObservableProperty]
    public partial bool IsFindBarOpen { get; set; }

    [ObservableProperty]
    public partial string FindQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FindStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsReaderModeOpen { get; set; }

    [ObservableProperty]
    public partial double ReaderFontSize { get; set; } = 18.0;

    [ObservableProperty]
    public partial bool IsReaderDarkTheme { get; set; } = true;

    [ObservableProperty]
    public partial int BlockedCount { get; set; }

    [ObservableProperty]
    public partial bool ShowBlockedCountBadge { get; set; }

    [ObservableProperty]
    public partial bool IsCrashRecoveryBannerOpen { get; set; }

    [ObservableProperty]
    public partial bool IsPopupBlockedBannerOpen { get; set; }

    [ObservableProperty]
    public partial string BlockedPopupMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowBookmarksBar { get; set; }

    [ObservableProperty]
    public partial bool IsDownloadToastOpen { get; set; }

    [ObservableProperty]
    public partial string DownloadToastMessage { get; set; } = string.Empty;

    public string BookmarkStarGlyph => IsCurrentPageBookmarked ? "\uE735" : "\uE734";

    public BrowserTabModel? FocusedTargetTab
    {
        get
        {
            if (SplitView.IsEnabled && SplitView.FocusedPane == SplitPaneFocus.Secondary &&
                SplitView.SecondaryTabId is { } secId)
            {
                return TabManager.Tabs.FirstOrDefault(t => t.Id == secId) ?? TabManager.ActiveTab;
            }
            return TabManager.ActiveTab;
        }
    }

    public event Func<Guid, string, Task>? NavigateTabRequested;
    public event Action<Guid>? ResetTabToStartPageRequested;
    public event Action<Guid>? BackRequested;
    public event Action<Guid>? ForwardRequested;
    public event Action<Guid>? ReloadRequested;
    public event Action<Guid>? HardReloadRequested;
    public event Action<Guid>? StopRequested;
    public event Action<Guid>? PrintRequested;
    public event Action<Guid>? SavePageRequested;
    public event Action? OpenFileRequested;
    public event Func<Guid, double, Task>? ZoomChangeRequested;
    public event Action<bool>? FullScreenToggleRequested;
    public event Func<Task>? ToggleReaderModeRequested;
    public event Func<Task>? RefreshReaderHtmlRequested;
    public event Action? SplitLayoutChanged;
    public event Func<string, Task>? FindQueryChanged;
    public event Action<bool>? FindStepRequested;
    public event Action? FindClosed;
    public event Action? OpenPrivacyDialogRequested;
    public event Action? OpenSettingsDialogRequested;
    public event Action? NewWindowRequested;
    public event Action? NewPrivateWindowRequested;
    public event Action? FocusAddressBarRequested;
    public event Action? FocusSearchBarRequested;
    public event Action? OpenCommandPaletteRequested;
    public event Action? OpenBlockedPopupOnceRequested;
    public event Action? AlwaysAllowBlockedPopupsRequested;
    public event Action? BookmarksBarPreferenceChanged;
    public event Action? OpenLastDownloadRequested;
    public event Action? ShowLastDownloadInFolderRequested;
    public event Action? OpenDevToolsRequested;
    public event Action? ViewPageSourceRequested;

    public MainWindowViewModel(
        BrowserSettings settings,
        BookmarkStore bookmarks,
        HistoryStore history,
        FilterEngine filterEngine,
        AdBlockStore adBlockStore,
        SitePermissionStore permissionStore,
        WindowSessionContext sessionContext,
        QuickPinStore? quickPinStore = null,
        FaviconCacheService? faviconCache = null)
    {
        _settings = settings;
        _bookmarks = bookmarks;
        _quickPinStore = quickPinStore;
        _history = history;
        _filterEngine = filterEngine;
        _adBlockStore = adBlockStore;
        _permissionStore = permissionStore;
        _workspaceManager = sessionContext.WorkspaceManager;
        _suggestionsService = sessionContext.Suggestions;
        _faviconCache = faviconCache;
        _windowId = sessionContext.WindowId;
        _coordinator = sessionContext.Coordinator;
        IsPrivateWindow = sessionContext.IsPrivateWindow;
        IsCrashRecoveryBannerOpen = sessionContext.WasCrashRecovered;
        TabManager = sessionContext.TabManager;
        Sidebar = sessionContext.Sidebar;
        SplitView = sessionContext.SplitView;
        ReaderFontSize = settings.ReaderFontSize;
        IsReaderDarkTheme = settings.ReaderDarkBackground;
        ShowBookmarksBar = settings.ShowBookmarksBar;
        RefreshToolbarPreferences();
        CommandPaletteShortcutDisplay = ShortcutRegistry.NormalizeCommandPaletteShortcut(settings.CommandPaletteShortcut);

        SplitView.Changed += () =>
        {
            IsSplitViewActive = SplitView.IsEnabled;
            IsPrimaryPaneFocused = !SplitView.IsEnabled || SplitView.FocusedPane == SplitPaneFocus.Primary;
            IsSecondaryPaneFocused = SplitView.IsEnabled && SplitView.FocusedPane == SplitPaneFocus.Secondary;
            SplitLayoutChanged?.Invoke();
        };

        if (TabManager.Tabs.Count == 0)
        {
            TabManager.CreateTab(isPrivate: IsPrivateWindow);
        }
        else
        {
            Sidebar.RefreshFromManager();
        }

        RefreshQuickPins();
        RefreshBookmarksBar();
    }

    [RelayCommand]
    public async Task SubmitAddressAsync(string? inputOverride = null)
    {
        IsSuggestionsOpen = false;
        var targetTab = FocusedTargetTab ?? TabManager.CreateTab();
        var raw = inputOverride ?? AddressText;
        var engine = SearchEngineRegistry.GetById(
            _settings.DefaultSearchEngineId,
            _settings.CustomSearchUrlTemplate);

        var parsed = AddressInputParser.Parse(raw, engine, _settings.HttpsUpgradeEnabled);
        if (parsed.Kind == ParsedInputKind.Empty)
        {
            return;
        }

        if (parsed.Kind == ParsedInputKind.SearchQuery &&
            !_settings.AddressBarSearchEnabled &&
            !raw.TrimStart().StartsWith("? ", StringComparison.Ordinal))
        {
            return;
        }

        if (parsed.Kind == ParsedInputKind.InternalUri &&
            parsed.TargetUri.StartsWith("mew://newtab", StringComparison.OrdinalIgnoreCase))
        {
            targetTab.Url = string.Empty;
            targetTab.Title = "New Tab";
            targetTab.LastErrorText = null;
            targetTab.CanGoBack = false;
            targetTab.CanGoForward = false;
            targetTab.LifecycleState = TabLifecycleState.Unloaded;
            ResetTabToStartPageRequested?.Invoke(targetTab.Id);
            ShowStartPage();
            Sidebar.RefreshFromManager();
            return;
        }

        targetTab.Url = parsed.TargetUri;
        targetTab.LastErrorText = null;
        HasError = false;
        if (!SplitView.IsEnabled)
        {
            IsStartPageVisible = false;
        }
        AddressText = parsed.TargetUri;
        Sidebar.RefreshFromManager();

        if (NavigateTabRequested is not null)
        {
            await NavigateTabRequested.Invoke(targetTab.Id, parsed.TargetUri);
        }
    }

    public void UpdateSuggestions(string query)
    {
        Suggestions.Clear();
        if (!_settings.SearchSuggestionsEnabled || string.IsNullOrWhiteSpace(query))
        {
            IsSuggestionsOpen = false;
            return;
        }

        var engine = SearchEngineRegistry.GetById(
            _settings.DefaultSearchEngineId,
            _settings.CustomSearchUrlTemplate);
        var hits = _suggestionsService.GetSuggestions(query, engine, _settings.HttpsUpgradeEnabled);

        foreach (var item in hits)
        {
            Suggestions.Add(item);
        }

        IsSuggestionsOpen = Suggestions.Count > 0;
    }

    public async Task ActivateSuggestionAsync(OmniboxSuggestion suggestion)
    {
        IsSuggestionsOpen = false;
        if (suggestion.Kind == SuggestionKind.OpenTab && suggestion.TabId is { } tid)
        {
            if (suggestion.WindowId is { } targetWinId && targetWinId != _windowId)
            {
                _coordinator?.FocusTabInWindow(targetWinId, tid);
                return;
            }

            if (TabManager.Tabs.FirstOrDefault(t => t.Id == tid) is { } tab &&
                tab.SpaceId != TabManager.ActiveSpaceId)
            {
                _workspaceManager.SwitchSpace(tab.SpaceId);
            }
            TabManager.SelectTab(tid);
            return;
        }

        await SubmitAddressAsync(suggestion.Url);
    }

    [RelayCommand]
    private void OpenBlockedPopupOnce()
    {
        IsPopupBlockedBannerOpen = false;
        OpenBlockedPopupOnceRequested?.Invoke();
    }

    [RelayCommand]
    private void AlwaysAllowBlockedPopups()
    {
        IsPopupBlockedBannerOpen = false;
        AlwaysAllowBlockedPopupsRequested?.Invoke();
    }

    [RelayCommand]
    private void GoBack()
    {
        if (FocusedTargetTab is { } tab) BackRequested?.Invoke(tab.Id);
    }

    [RelayCommand]
    private void GoForward()
    {
        if (FocusedTargetTab is { } tab) ForwardRequested?.Invoke(tab.Id);
    }

    [RelayCommand]
    private void ReloadOrStop()
    {
        if (FocusedTargetTab is not { } tab) return;
        if (tab.IsBlankStartPage)
        {
            HasError = false;
            tab.LastErrorText = null;
            ShowStartPage();
            ReloadRequested?.Invoke(tab.Id);
            return;
        }
        if (IsLoading)
        {
            StopRequested?.Invoke(tab.Id);
        }
        else
        {
            HasError = false;
            tab.LastErrorText = null;
            ReloadRequested?.Invoke(tab.Id);
        }
    }

    [RelayCommand]
    private void OpenNewTab() => TabManager.CreateTab(isPrivate: IsPrivateWindow);

    [RelayCommand]
    private void OpenNewWindow() => NewWindowRequested?.Invoke();

    [RelayCommand]
    private void OpenNewPrivateWindow() => NewPrivateWindowRequested?.Invoke();

    [RelayCommand]
    private void HardReload()
    {
        if (FocusedTargetTab is not { } tab) return;
        HasError = false;
        tab.LastErrorText = null;
        HardReloadRequested?.Invoke(tab.Id);
    }

    [RelayCommand]
    private void PrintPage()
    {
        if (FocusedTargetTab is { IsBlankStartPage: false } tab)
        {
            PrintRequested?.Invoke(tab.Id);
        }
    }

    [RelayCommand]
    private void SavePage()
    {
        if (FocusedTargetTab is { IsBlankStartPage: false } tab)
        {
            SavePageRequested?.Invoke(tab.Id);
        }
    }

    [RelayCommand]
    private void OpenFile() => OpenFileRequested?.Invoke();

    [RelayCommand]
    private void OpenPrivacyDialog() => OpenPrivacyDialogRequested?.Invoke();

    [RelayCommand]
    private void OpenSettingsDialog() => OpenSettingsDialogRequested?.Invoke();

    [RelayCommand]
    private void CloseActiveTab()
    {
        if (TabManager.ActiveTab is { } tab)
        {
            if (SplitView.IsEnabled && (SplitView.PrimaryTabId == tab.Id || SplitView.SecondaryTabId == tab.Id))
            {
                SplitView.Exit();
            }
            TabManager.CloseTab(tab.Id);
        }
    }

    public bool TryCloseActiveTabOrRequestWindowClose()
    {
        if (TabManager.ActiveTab is not { } tab) return false;
        if (SplitView.IsEnabled && (SplitView.PrimaryTabId == tab.Id || SplitView.SecondaryTabId == tab.Id))
        {
            SplitView.Exit();
        }
        return TabManager.TryCloseTabOrRequestWindowClose(tab.Id);
    }

    public void RefreshToolbarPreferences()
    {
        ShowHomeButton = _settings.ShowHomeButtonOnToolbar;
        ShowSidebarButton = _settings.ShowSidebarButtonOnToolbar;
        ShowBookmarksButton = _settings.ShowBookmarksButtonOnToolbar;
        ShowHistoryButton = _settings.ShowHistoryButtonOnToolbar;
        ShowDownloadsButton = _settings.ShowDownloadsButtonOnToolbar;
        ShowSplitViewButton = _settings.ShowSplitViewButtonOnToolbar;
        ShowBookmarksBar = _settings.ShowBookmarksBar;
        ShowQuickPinsSection = _settings.ShowQuickPinsOnStartPage;
    }

    [RelayCommand]
    private void DuplicateActiveTab()
    {
        if (TabManager.ActiveTab is { } tab)
        {
            TabManager.DuplicateTab(tab.Id);
        }
    }

    [RelayCommand]
    private void ReopenClosedTab() => TabManager.ReopenLastClosedTab();

    [RelayCommand]
    private void ToggleBookmark()
    {
        var tab = FocusedTargetTab;
        if (tab is null || tab.IsBlankStartPage) return;

        if (_bookmarks.IsBookmarked(tab.Url))
        {
            _bookmarks.RemoveByUrl(tab.Url);
            IsCurrentPageBookmarked = false;
        }
        else
        {
            _bookmarks.Upsert(tab.Title, tab.Url, "Bookmarks", tab.FaviconUrl);
            IsCurrentPageBookmarked = true;
        }
        OnPropertyChanged(nameof(BookmarkStarGlyph));
        RefreshQuickPins();
        RefreshBookmarksBar();
    }

    public void RefreshBookmarksBar()
    {
        BookmarksBarItems.Clear();
        foreach (var bm in _bookmarks.GetToolbarBookmarks().Take(24))
        {
            BookmarksBarItems.Add(bm);
        }
    }

    [RelayCommand]
    private void ToggleBookmarksBar()
    {
        ShowBookmarksBar = !ShowBookmarksBar;
        _settings.ShowBookmarksBar = ShowBookmarksBar;
        if (ShowBookmarksBar)
        {
            RefreshBookmarksBar();
        }
        BookmarksBarPreferenceChanged?.Invoke();
    }

    [RelayCommand]
    private void OpenLastDownload()
    {
        IsDownloadToastOpen = false;
        OpenLastDownloadRequested?.Invoke();
    }

    [RelayCommand]
    private void ShowLastDownloadInFolder()
    {
        IsDownloadToastOpen = false;
        ShowLastDownloadInFolderRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenDevTools() => OpenDevToolsRequested?.Invoke();

    [RelayCommand]
    private void ViewPageSource() => ViewPageSourceRequested?.Invoke();

    [RelayCommand]
    private async Task GoHomeAsync()
    {
        var home = _settings.HomeButtonOpensNewTab || string.IsNullOrWhiteSpace(_settings.HomepageUrl)
            ? "mew://newtab"
            : _settings.HomepageUrl;
        await SubmitAddressAsync(home);
    }

    [RelayCommand]
    private void OpenCommandPalette()
    {
        IsSuggestionsOpen = false;
        CommandPaletteQuery = string.Empty;
        RefreshCommandPalette(string.Empty);
        IsCommandPaletteOpen = true;
        OpenCommandPaletteRequested?.Invoke();
    }

    [RelayCommand]
    private void CloseCommandPalette()
    {
        IsCommandPaletteOpen = false;
        CommandPaletteQuery = string.Empty;
        PaletteItems.Clear();
    }

    [RelayCommand]
    private void ToggleCurrentSiteAllowlist()
    {
        if (!HasActiveSiteHost || string.IsNullOrWhiteSpace(SiteHostLabel))
        {
            return;
        }

        if (IsCurrentSiteAllowlisted)
        {
            _adBlockStore.RemoveFromAllowlist(SiteHostLabel);
        }
        else
        {
            _adBlockStore.AddToAllowlist(SiteHostLabel);
        }

        _filterEngine.SetAllowlist(_adBlockStore.GetAllowlist());
        if (FocusedTargetTab is { } tab)
        {
            RefreshSiteShieldState(tab, null);
            ReloadRequested?.Invoke(tab.Id);
        }
    }

    partial void OnCommandPaletteQueryChanged(string value)
    {
        if (IsCommandPaletteOpen)
        {
            RefreshCommandPalette(value);
        }
    }

    partial void OnIsSuggestionsOpenChanged(bool value)
    {
        if (!value && Suggestions.Count > 0)
        {
            Suggestions.Clear();
        }
    }

    public void ExecutePaletteEntry(CommandPaletteEntry entry)
    {
        CloseCommandPalette();
        entry.Execute();
    }

    public void RefreshQuickPins()
    {
        QuickPins.Clear();
        ShowQuickPinsSection = _settings.ShowQuickPinsOnStartPage;
        if (_quickPinStore is null)
        {
            HasQuickPins = false;
            HasNoQuickPins = true;
            return;
        }

        foreach (var entry in _quickPinStore.GetAll())
        {
            var host = Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri)
                ? (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host)
                : entry.Url;
            var vm = new QuickPinItemViewModel(entry.Id, entry.Title, host, entry.Url, entry.FaviconUrl);
            if (_faviconCache is not null &&
                (_faviconCache.TryGetCached(entry.FaviconUrl ?? entry.Url, out var cachedImg) ||
                 _faviconCache.TryGetCached(entry.Url, out cachedImg)) &&
                cachedImg is not null)
            {
                vm.FaviconImage = cachedImg;
            }
            QuickPins.Add(vm);
        }

        HasQuickPins = QuickPins.Count > 0;
        HasNoQuickPins = QuickPins.Count == 0;
        _ = LoadQuickPinFaviconsAsync();
    }

    public async Task LoadQuickPinFaviconsAsync()
    {
        if (_faviconCache is null || QuickPins.Count == 0) return;
        foreach (var pin in QuickPins.ToList())
        {
            if (pin.HasFavicon) continue;
            var (img, resolvedUrl) = await _faviconCache.FetchSiteFaviconAsync(pin.Url, pin.FaviconUrl);
            if (img is not null)
            {
                pin.FaviconImage = img;
                if (!string.IsNullOrWhiteSpace(resolvedUrl) &&
                    !string.Equals(resolvedUrl, pin.FaviconUrl, StringComparison.Ordinal))
                {
                    pin.FaviconUrl = resolvedUrl;
                    _quickPinStore?.UpdateFaviconUrl(pin.Id, resolvedUrl);
                }
            }
        }
    }

    public bool TryAddQuickPin(string? title, string? url, out string? error)
    {
        if (_quickPinStore is null)
        {
            error = "Quick Pin storage unavailable.";
            return false;
        }
        bool ok = _quickPinStore.TryAdd(title, url, out _, out error);
        if (ok) RefreshQuickPins();
        return ok;
    }

    public bool TryEditQuickPin(Guid id, string? title, string? url, out string? error)
    {
        if (_quickPinStore is null)
        {
            error = "Quick Pin storage unavailable.";
            return false;
        }
        bool ok = _quickPinStore.TryUpdate(id, title, url, out error);
        if (ok) RefreshQuickPins();
        return ok;
    }

    public void RemoveQuickPin(Guid id)
    {
        _quickPinStore?.Remove(id);
        RefreshQuickPins();
    }

    public void MoveQuickPin(Guid id, int delta)
    {
        if (_quickPinStore?.MoveByOffset(id, delta) == true)
        {
            RefreshQuickPins();
        }
    }

    public void RefreshCommandPalette(string query)
    {
        var q = query?.Trim() ?? string.Empty;
        var candidates = new List<CommandPaletteEntry>
        {
            new("New Tab", "Open a blank tab", "Ctrl+T", () => OpenNewTab()),
            new("New Window", "Open an independent browser window", "Ctrl+N", () => OpenNewWindow()),
            new("New Private Window", "Isolated ephemeral browsing window", "Ctrl+Shift+N", () => OpenNewPrivateWindow()),
            new("Duplicate Tab", "Open copy of active tab", "Ctrl+Shift+D", () => DuplicateActiveTab()),
            new("Reopen Closed Tab", "Restore recently closed tab", "Ctrl+Shift+T", () => ReopenClosedTab()),
            new("Close Current Tab", "Close focused tab", "Ctrl+W", () => CloseActiveTab()),
            new("Focus Address Bar", "Edit URL or navigate directly", "Ctrl+L", () => FocusAddressBarRequested?.Invoke()),
            new("Search in Address Bar", "Jump to omnibox search mode", "Ctrl+K", () => FocusSearchBarRequested?.Invoke()),
            new("Reload Page", "Reload active page", "Ctrl+R", () => ReloadOrStop()),
            new("Hard Reload Page", "Reload bypassing browser cache", "Ctrl+Shift+R", () => HardReload()),
            new("Toggle Vertical Sidebar", "Expand or collapse sidebar", "Ctrl+B", () => Sidebar.ToggleExpandedCommand.Execute(null)),
            new("Toggle Split View", "Browse two pages side-by-side", "Ctrl+\\", () => ToggleSplitWithNewTab()),
            new("Reader Mode", "Clean article view on current page", "Ctrl+Alt+R", () => _ = ToggleReaderModeRequested?.Invoke()),
            new("Find in Page", "Search text inside current page", "Ctrl+F", () => OpenFindBar()),
            new("Developer Tools", "Inspect DOM, Console & Network", "F12", OpenDevTools),
            new("View Page Source", "Open HTML source in a new tab", "Ctrl+U", ViewPageSource),
            new("Home Page", "Navigate active tab to homepage", "Alt+Home", () => _ = GoHomeAsync()),
            new("Print Page...", "Print or export current page to PDF", "Ctrl+P", () => PrintPage()),
            new("Save Page As...", "Save current page to disk", "Ctrl+S", () => SavePage()),
            new("Open Local File...", "Open HTML, PDF, or media file", "Ctrl+O", () => OpenFile()),
            new("Bookmarks", "Browse saved bookmarks", "Ctrl+Shift+O", () => Sidebar.OpenBookmarksCommand.Execute(null)),
            new("Toggle Bookmarks Bar", "Show or hide quick bookmarks toolbar", "Ctrl+Shift+B", ToggleBookmarksBar),
            new("History", "View browsing history", "Ctrl+H", () => Sidebar.OpenHistoryCommand.Execute(null)),
            new("Downloads", "View downloaded files", "Ctrl+J", () => Sidebar.OpenDownloadsCommand.Execute(null)),
            new("Clear Browsing Data...", "Clear history, cookies & cached data", "Ctrl+Shift+Delete", () => OpenPrivacyDialog()),
            new("Performance & Memory", "Inspect live WebView2 memory usage", "", () => Sidebar.OpenPerformanceDialogCommand.Execute(null)),
            new("Privacy & Ad Blocking", "Manage rules, allowlist & site data", "", () => OpenPrivacyDialog()),
            new("Settings & Shortcuts", "Configure browser preferences & check updates", "Ctrl+,", () => OpenSettingsDialog()),
        };

        if (HasActiveSiteHost)
        {
            candidates.Add(new CommandPaletteEntry(
                SiteAllowlistButtonText,
                $"Site Shield · {SiteHostLabel}",
                "",
                ToggleCurrentSiteAllowlist));
        }

        foreach (var tab in TabManager.Tabs)
        {
            var captured = tab;
            var label = string.IsNullOrWhiteSpace(tab.Title) ? "New Tab" : tab.Title;
            var sub = tab.IsBlankStartPage ? "Open Tab · Start Page" : $"Switch to Tab · {AddressInputParser.FormatDisplayUrl(tab.Url)}";
            candidates.Add(new CommandPaletteEntry(label, sub, "Tab", () =>
            {
                if (captured.SpaceId != TabManager.ActiveSpaceId)
                {
                    _workspaceManager.SwitchSpace(captured.SpaceId);
                }
                TabManager.SelectTab(captured.Id);
            }));
        }

        if (TabManager.ActiveTab is { } activeForMove && !activeForMove.IsBlankStartPage)
        {
            var moveId = activeForMove.Id;
            candidates.Add(new CommandPaletteEntry(
                "Move Active Tab to New Window",
                "Detach current tab into an independent browser window",
                "",
                () => _ = _coordinator?.MoveTabToWindowAsync(_windowId, moveId, null)));
        }

        if (_coordinator is not null)
        {
            foreach (var ext in _coordinator.SearchOtherWindowTabs(_windowId, IsPrivateWindow, string.Empty))
            {
                if (ext.WindowId is { } wid && ext.TabId is { } tid)
                {
                    candidates.Add(new CommandPaletteEntry(
                        ext.Title,
                        $"{ext.Subtitle} · {AddressInputParser.FormatDisplayUrl(ext.Url)}",
                        "Window",
                        () => _coordinator.FocusTabInWindow(wid, tid)));
                }
            }
        }

        if (!string.IsNullOrEmpty(q))
        {
            foreach (var bm in _bookmarks.GetAll(q).Take(5))
            {
                var u = bm.Url;
                candidates.Add(new CommandPaletteEntry(bm.Title, $"Bookmark · {u}", "Open", () => _ = SubmitAddressAsync(u)));
            }

            foreach (var hist in _history.Search(q, 5))
            {
                var u = hist.Url;
                candidates.Add(new CommandPaletteEntry(hist.Title, $"History · {u}", "Open", () => _ = SubmitAddressAsync(u)));
            }
        }

        var filtered = string.IsNullOrEmpty(q)
            ? candidates.Take(14)
            : candidates
                .Where(c => c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            c.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                .Take(14);

        PaletteItems.Clear();
        foreach (var item in filtered)
        {
            PaletteItems.Add(item);
        }
        HasEmptyCommandPaletteResults = PaletteItems.Count == 0;
    }

    public void RefreshShortcutHints()
    {
        CommandPaletteShortcutDisplay = ShortcutRegistry.NormalizeCommandPaletteShortcut(_settings.CommandPaletteShortcut);
    }

    [RelayCommand]
    private async Task ToggleReaderModeAsync()
    {
        if (ToggleReaderModeRequested is not null)
        {
            await ToggleReaderModeRequested.Invoke();
        }
    }

    [RelayCommand]
    private async Task IncreaseReaderFontAsync()
    {
        ReaderFontSize = Math.Min(28, ReaderFontSize + 2);
        _settings.ReaderFontSize = ReaderFontSize;
        if (RefreshReaderHtmlRequested is not null) await RefreshReaderHtmlRequested.Invoke();
    }

    [RelayCommand]
    private async Task DecreaseReaderFontAsync()
    {
        ReaderFontSize = Math.Max(13, ReaderFontSize - 2);
        _settings.ReaderFontSize = ReaderFontSize;
        if (RefreshReaderHtmlRequested is not null) await RefreshReaderHtmlRequested.Invoke();
    }

    [RelayCommand]
    private async Task ToggleReaderThemeAsync()
    {
        IsReaderDarkTheme = !IsReaderDarkTheme;
        _settings.ReaderDarkBackground = IsReaderDarkTheme;
        if (RefreshReaderHtmlRequested is not null) await RefreshReaderHtmlRequested.Invoke();
    }

    [RelayCommand]
    private void ToggleSplitOrientation()
    {
        var next = SplitView.Orientation == SplitOrientation.Horizontal
            ? SplitOrientation.Vertical
            : SplitOrientation.Horizontal;
        SplitView.SetOrientation(next);
    }

    [RelayCommand]
    private void SwapSplitPanes() => SplitView.SwapPanes();

    [RelayCommand]
    private void ExitSplitView() => SplitView.Exit();

    [RelayCommand]
    private void ToggleSplitWithNewTab()
    {
        if (SplitView.IsEnabled)
        {
            SplitView.Exit();
            return;
        }

        var primary = TabManager.ActiveTab ?? TabManager.CreateTab();
        var other = TabManager.GetTabsForSpace(TabManager.ActiveSpaceId)
            .FirstOrDefault(t => t.Id != primary.Id)
            ?? TabManager.CreateTab(activate: false);

        SplitView.Enable(primary.Id, other.Id);
        if (other.IsBlankStartPage)
        {
            FocusAddressBarRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void OpenFindBar()
    {
        IsFindBarOpen = true;
    }

    [RelayCommand]
    private void CloseFindBar()
    {
        IsFindBarOpen = false;
        FindQuery = string.Empty;
        FindStatusText = string.Empty;
        FindClosed?.Invoke();
    }

    [RelayCommand]
    private void FindNext() => FindStepRequested?.Invoke(true);

    [RelayCommand]
    private void FindPrevious() => FindStepRequested?.Invoke(false);

    partial void OnFindQueryChanged(string value)
    {
        _ = FindQueryChanged?.Invoke(value);
    }

    [RelayCommand]
    private async Task ZoomInAsync()
    {
        if (FocusedTargetTab is { } tab)
        {
            var next = Math.Min(2.5, Math.Round(tab.ZoomFactor + 0.1, 2));
            await ApplyZoomAsync(tab, next);
        }
    }

    [RelayCommand]
    private async Task ZoomOutAsync()
    {
        if (FocusedTargetTab is { } tab)
        {
            var next = Math.Max(0.5, Math.Round(tab.ZoomFactor - 0.1, 2));
            await ApplyZoomAsync(tab, next);
        }
    }

    [RelayCommand]
    private async Task ZoomResetAsync()
    {
        if (FocusedTargetTab is { } tab)
        {
            await ApplyZoomAsync(tab, 1.0);
        }
    }

    [RelayCommand]
    private void ToggleFullScreen()
    {
        IsFullScreen = !IsFullScreen;
        FullScreenToggleRequested?.Invoke(IsFullScreen);
    }

    private async Task ApplyZoomAsync(BrowserTabModel tab, double zoom)
    {
        tab.ZoomFactor = zoom;
        UpdateZoomIndicator(zoom);
        if (ZoomChangeRequested is not null)
        {
            await ZoomChangeRequested.Invoke(tab.Id, zoom);
        }
    }

    public void ShowStartPage()
    {
        IsStartPageVisible = !SplitView.IsEnabled;
        HasError = false;
        IsLoading = false;
        AddressText = string.Empty;
        PageTitle = "New Tab";
        CanGoBack = false;
        CanGoForward = false;
        CanShowPageTools = false;
        IsCurrentPageBookmarked = false;
        OnPropertyChanged(nameof(BookmarkStarGlyph));
        RefreshSiteShieldState(FocusedTargetTab, null);
        RefreshQuickPins();
    }

    public void SyncFromActiveTab(BrowserTabModel tab, WebView2TabHost? host, bool isAddressBarFocused)
    {
        bool showStart = !SplitView.IsEnabled && tab.IsBlankStartPage;
        if (showStart && !IsStartPageVisible)
        {
            RefreshQuickPins();
        }

        IsStartPageVisible = showStart;
        IsLoading = tab.IsLoading;
        CanGoBack = tab.CanGoBack;
        CanGoForward = tab.CanGoForward;
        PageTitle = string.IsNullOrWhiteSpace(tab.Title) ? "Mew" : tab.Title;
        CanShowPageTools = !tab.IsBlankStartPage;
        IsCurrentPageBookmarked = !tab.IsBlankStartPage && _bookmarks.IsBookmarked(host?.CurrentUrl ?? tab.Url);
        BlockedCount = host?.BlockedRequestCount ?? 0;
        ShowBlockedCountBadge = BlockedCount > 0;
        OnPropertyChanged(nameof(BookmarkStarGlyph));
        UpdateZoomIndicator(tab.ZoomFactor);
        RefreshSiteShieldState(tab, host);

        if (!isAddressBarFocused)
        {
            AddressText = AddressInputParser.FormatDisplayUrl(host?.CurrentUrl ?? tab.Url);
        }

        if (!string.IsNullOrEmpty(tab.LastErrorText) && !SplitView.IsEnabled)
        {
            HasError = true;
            FailedUrl = tab.Url;
            ErrorHeadline = "Unable to reach this page";
            ErrorDetail = tab.LastErrorText;
        }
        else
        {
            HasError = false;
        }
    }

    public void ShowNavigationError(BrowserTabModel tab, ErrorPageInfo error)
    {
        tab.LastErrorText = error.Detail;
        if (FocusedTargetTab?.Id != tab.Id || SplitView.IsEnabled)
        {
            return;
        }

        HasError = true;
        IsLoading = false;
        FailedUrl = error.FailedUrl;
        ErrorHeadline = error.Headline;
        ErrorDetail = error.Detail;
        ErrorCode = error.ErrorCode;
    }

    public void ClearError()
    {
        if (FocusedTargetTab is { } tab)
        {
            tab.LastErrorText = null;
        }
        HasError = false;
        ErrorHeadline = string.Empty;
        ErrorDetail = string.Empty;
        ErrorCode = string.Empty;
    }

    private void UpdateZoomIndicator(double zoom)
    {
        ZoomDisplay = $"{Math.Round(zoom * 100)}%";
        ShowZoomBadge = Math.Abs(zoom - 1.0) > 0.01;
    }

    public void RefreshSiteShieldState(BrowserTabModel? tab, WebView2TabHost? host)
    {
        var rawUrl = host?.CurrentUrl;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            rawUrl = tab?.Url;
        }

        if (tab is null || tab.IsBlankStartPage || string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            HasActiveSiteHost = false;
            IsCurrentSiteSecure = false;
            IsCurrentSiteAllowlisted = false;
            SiteSecurityGlyph = "\uE83D";
            HasSiteCertificateDetail = false;
            SiteCertificateDetail = string.Empty;
            HasSiteMixedContentDetail = false;
            SiteMixedContentDetail = string.Empty;
            SiteHostLabel = "Mew Start Page";
            SiteSecurityLabel = "Local native view";
            SiteAllowlistButtonText = "Pause blocking on this site";
            SiteShieldSummary = "Ad & tracker blocking is enabled globally.";
            SitePermissionsSummary = "Permissions: Default (prompt on request)";
            return;
        }

        HasActiveSiteHost = true;
        SiteHostLabel = uri.Host;
        var sec = host?.CurrentSecurityInfo;
        bool isHttps = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
        bool hasCertErr = sec?.HasCertificateError == true || sec?.SecurityState == "insecure-broken";
        bool hasMixed = !string.IsNullOrWhiteSpace(sec?.MixedContentWarning);

        IsCurrentSiteSecure = isHttps && !hasCertErr && !hasMixed;
        SiteSecurityGlyph = hasCertErr ? "\uE814" : (IsCurrentSiteSecure ? "\uE72E" : "\uE7BA");

        if (hasCertErr)
        {
            SiteSecurityLabel = $"Certificate error ({sec?.ErrorStatusText ?? "Untrusted"})";
        }
        else if (hasMixed)
        {
            SiteSecurityLabel = "HTTPS with mixed content warning";
        }
        else
        {
            SiteSecurityLabel = isHttps
                ? "Connection is encrypted (HTTPS)"
                : $"Unencrypted ({uri.Scheme.ToUpperInvariant()})";
        }

        if (sec is not null && (!string.IsNullOrWhiteSpace(sec.Issuer) || !string.IsNullOrWhiteSpace(sec.Subject)))
        {
            var issuer = string.IsNullOrWhiteSpace(sec.Issuer) ? "Unknown CA" : sec.Issuer;
            var expiry = sec.ValidToUtc is { } vt ? $" · Valid until {vt.ToLocalTime():yyyy-MM-dd}" : string.Empty;
            SiteCertificateDetail = $"Certificate issued by {issuer}{expiry}";
            HasSiteCertificateDetail = true;
        }
        else
        {
            SiteCertificateDetail = string.Empty;
            HasSiteCertificateDetail = false;
        }

        SiteMixedContentDetail = sec?.MixedContentWarning ?? string.Empty;
        HasSiteMixedContentDetail = !string.IsNullOrWhiteSpace(SiteMixedContentDetail);

        IsCurrentSiteAllowlisted = _filterEngine.IsSiteAllowlisted(uri.Host);
        SiteAllowlistButtonText = IsCurrentSiteAllowlisted
            ? "Resume blocking on this site"
            : "Pause blocking on this site";

        int blocked = host?.BlockedRequestCount ?? 0;
        SiteShieldSummary = IsCurrentSiteAllowlisted
            ? "Blocking is paused for this site."
            : blocked == 0
                ? "0 trackers blocked on this page."
                : $"{blocked} request{(blocked == 1 ? "" : "s")} blocked on this page.";

        var origin = $"{uri.Scheme}://{uri.Authority}";
        var perms = _permissionStore.GetAll()
            .Where(p => string.Equals(p.Origin, origin, StringComparison.OrdinalIgnoreCase))
            .ToList();
        SitePermissionsSummary = perms.Count == 0
            ? "Permissions: Default (prompt on request)"
            : "Permissions: " + string.Join(", ", perms.Select(p => $"{p.PermissionKind}={p.Decision}"));
    }
}
