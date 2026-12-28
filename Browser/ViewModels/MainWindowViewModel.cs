using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Browser.BrowserEngine;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Browser.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly BrowserSettings _settings;
    private readonly BookmarkStore _bookmarks;
    private readonly OmniboxSuggestionService _suggestionsService;

    public bool IsPrivateWindow { get; }
    public ITabManager TabManager { get; }
    public SidebarViewModel Sidebar { get; }
    public SplitViewState SplitView { get; }
    public ObservableCollection<OmniboxSuggestion> Suggestions { get; } = [];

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
    public partial bool IsSplitViewActive { get; set; }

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
    public event Action<Guid>? BackRequested;
    public event Action<Guid>? ForwardRequested;
    public event Action<Guid>? ReloadRequested;
    public event Action<Guid>? StopRequested;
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
    public event Action? NewPrivateWindowRequested;

    public MainWindowViewModel(
        BrowserSettings settings,
        BookmarkStore bookmarks,
        WindowSessionContext sessionContext)
    {
        _settings = settings;
        _bookmarks = bookmarks;
        _suggestionsService = sessionContext.Suggestions;
        IsPrivateWindow = sessionContext.IsPrivateWindow;
        IsCrashRecoveryBannerOpen = sessionContext.WasCrashRecovered;
        TabManager = sessionContext.TabManager;
        Sidebar = sessionContext.Sidebar;
        SplitView = sessionContext.SplitView;
        ReaderFontSize = settings.ReaderFontSize;
        IsReaderDarkTheme = settings.ReaderDarkBackground;

        SplitView.Changed += () =>
        {
            IsSplitViewActive = SplitView.IsEnabled;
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

        if (parsed.Kind == ParsedInputKind.InternalUri &&
            parsed.TargetUri.StartsWith("mew://newtab", StringComparison.OrdinalIgnoreCase))
        {
            targetTab.Url = string.Empty;
            targetTab.Title = "New Tab";
            targetTab.LastErrorText = null;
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
        var engine = SearchEngineRegistry.GetById(
            _settings.DefaultSearchEngineId,
            _settings.CustomSearchUrlTemplate);
        var hits = _suggestionsService.GetSuggestions(query, engine, _settings.HttpsUpgradeEnabled);

        Suggestions.Clear();
        foreach (var item in hits)
        {
            Suggestions.Add(item);
        }

        IsSuggestionsOpen = Suggestions.Count > 0 && !string.IsNullOrWhiteSpace(query);
    }

    public async Task ActivateSuggestionAsync(OmniboxSuggestion suggestion)
    {
        IsSuggestionsOpen = false;
        if (suggestion.Kind == SuggestionKind.OpenTab && suggestion.TabId is { } tid)
        {
            TabManager.SelectTab(tid);
            return;
        }

        await SubmitAddressAsync(suggestion.Url);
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
    private void OpenNewPrivateWindow() => NewPrivateWindowRequested?.Invoke();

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
    }

    public void SyncFromActiveTab(BrowserTabModel tab, WebView2TabHost? host, bool isAddressBarFocused)
    {
        IsStartPageVisible = !SplitView.IsEnabled && tab.IsBlankStartPage;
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
}
