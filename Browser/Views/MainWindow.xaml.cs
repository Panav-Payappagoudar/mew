using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Browser.AdBlocking;
using Browser.BrowserEngine;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.ReaderMode;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Utilities;
using Browser.Downloads;
using Browser.Privacy;
using Browser.Services;
using Browser.UI;
using Browser.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Browser.Views;

public sealed partial class MainWindow : Window
{
    // WinUI 3 x:Load codegen emits dataRoot.FindName(...) on the root XAML class,
    // which Window does not inherit directly from FrameworkElement.
    internal object? FindName(string name) => (Content as FrameworkElement)?.FindName(name);

    private readonly WindowSessionContext _sessionContext;
    private readonly IWebView2EnvironmentService _environmentService;
    private readonly FaviconCacheService _faviconCache;
    private readonly ProcessMemoryProfiler _memoryProfiler;
    private readonly BrowserSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly HistoryStore _historyStore;
    private readonly BookmarkStore _bookmarkStore;
    private readonly SiteZoomStore? _siteZoomStore;
    private readonly FilterEngine _filterEngine;
    private readonly FilterListUpdater _filterUpdater;
    private readonly AdBlockStore _adBlockStore;
    private readonly SitePermissionStore _permissionStore;
    private readonly WebResourceBlockerService _blockerService;
    private readonly PrivacyService _privacyService;
    private readonly DownloadManagerService _downloadManager;
    private readonly TabLifecycleCoordinator _lifecycleCoordinator;
    private readonly Action _openNewWindowAction;
    private readonly Action _openPrivateWindowAction;
    private readonly Func<int> _openWindowCountProvider;
    private readonly bool _persistWindowPlacement;
    private readonly int _initialWindowIndex;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<MainWindow> _logger;
    private const int MaxOpenChildPopups = 6;

    private readonly Dictionary<Guid, WebView2TabHost> _tabHosts = new();
    private readonly Dictionary<Guid, string> _lastAppliedZoomOrigins = new();
    private readonly Dictionary<Guid, Guid> _pendingDownloadTabOpeners = new();
    private readonly Dictionary<Guid, int> _tabActiveDownloadCounts = new();
    private readonly HashSet<Guid> _deferredCloseAfterDownloadTabs = [];
    private readonly HashSet<Guid> _blankNewWindowTabs = [];
    private readonly List<PopupBrowserWindow> _childPopups = [];
    private readonly HashSet<string> _privateSessionAllowedPopupOrigins = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private readonly SemaphoreSlim _readerInitLock = new(1, 1);
    private readonly Debouncer _placementDebouncer = new(TimeSpan.FromMilliseconds(600));
    private readonly WindowPlacementHelper _placementHelper;

    private WebView2? _readerWebView;
    private SettingsWindow? _settingsWindow;
    private ExtractedArticle? _currentReaderArticle;
    private WeakReference<Control>? _preOverlayFocus;
    private string? _lastBlockedPopupUri;
    private string? _lastBlockedPopupOrigin;
    private bool _lastBlockedPopupPreferWindow;
    private DownloadItemViewModel? _lastCompletedDownload;
    private bool _isAddressBoxFocused;
    private bool _isAddressBoxPointerOver;
    private bool _isDraggingSplitter;
    private double _splitterStartPos;
    private double _splitterStartRatio;
    private bool _isClosed;
    private bool _confirmedClose;
    private bool _isCloseConfirmationPending;
    private bool _privateCleanupCompleted;
    private bool _dpiHooked;
    private bool _initialHomepageApplied;
    private bool _wasMaximizedBeforeFullScreen;
    private int _activeModalDialogCount;
    private BrowserShortcutCommand _lastShortcutCommand = BrowserShortcutCommand.None;
    private DateTimeOffset _lastShortcutTimestampUtc = DateTimeOffset.MinValue;

    public bool IsClosed => _isClosed;
    public MainWindowViewModel ViewModel { get; }
    public WindowSessionContext SessionContext => _sessionContext;
    public IReadOnlyList<PopupBrowserWindow> ChildPopups => _childPopups;
    public int TotalPopupsOpenedCount { get; private set; }
    public int BlockedPopupsCount { get; private set; }

    public MainWindow(
        WindowSessionContext sessionContext,
        MainWindowViewModel viewModel,
        IWebView2EnvironmentService environmentService,
        FaviconCacheService faviconCache,
        ProcessMemoryProfiler memoryProfiler,
        BrowserSettings settings,
        SettingsStore settingsStore,
        HistoryStore historyStore,
        BookmarkStore bookmarkStore,
        FilterEngine filterEngine,
        FilterListUpdater filterUpdater,
        AdBlockStore adBlockStore,
        SitePermissionStore permissionStore,
        WebResourceBlockerService blockerService,
        PrivacyService privacyService,
        DownloadManagerService downloadManager,
        Action openNewWindowAction,
        Action openPrivateWindowAction,
        Func<int> openWindowCountProvider,
        bool persistWindowPlacement,
        int initialWindowIndex,
        ILoggerFactory loggerFactory,
        SiteZoomStore? siteZoomStore = null)
    {
        _sessionContext = sessionContext;
        ViewModel = viewModel;
        _environmentService = environmentService;
        _faviconCache = faviconCache;
        _memoryProfiler = memoryProfiler;
        _settings = settings;
        _settingsStore = settingsStore;
        _historyStore = historyStore;
        _bookmarkStore = bookmarkStore;
        _siteZoomStore = siteZoomStore;
        _filterEngine = filterEngine;
        _filterUpdater = filterUpdater;
        _adBlockStore = adBlockStore;
        _permissionStore = permissionStore;
        _blockerService = blockerService;
        _privacyService = privacyService;
        _downloadManager = downloadManager;
        _openNewWindowAction = openNewWindowAction;
        _openPrivateWindowAction = openPrivateWindowAction;
        _openWindowCountProvider = openWindowCountProvider;
        _persistWindowPlacement = persistWindowPlacement;
        _initialWindowIndex = initialWindowIndex;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<MainWindow>();

        InitializeComponent();

        _placementHelper = new WindowPlacementHelper(this);
        _placementHelper.DpiChanged += () => DispatcherQueue.TryEnqueue(UpdateTitleBarPassthroughRegions);

        _lifecycleCoordinator = new TabLifecycleCoordinator(
            ViewModel.TabManager,
            _settings,
            DispatcherQueue,
            loggerFactory.CreateLogger<TabLifecycleCoordinator>());

        _lifecycleCoordinator.AttachHostCallbacks(
            () => _tabHosts,
            GetVisibleTabIds,
            id =>
            {
                DisposeTabHost(id);
                return Task.CompletedTask;
            },
            () => ViewModel.Sidebar.RefreshFromManager());

        SidebarView.Bind(ViewModel.Sidebar, ShowModalDialogAsync);
        ConfigureWindowChrome();
        WireViewModelAndTabEvents();

        ApplyTheme(_settings.Theme);
        TitleBarGrid.SizeChanged += (_, _) =>
        {
            UpdateTitleBarPassthroughRegions();
            if (ViewModel.IsSuggestionsOpen) PositionSuggestionsOverlay();
        };
        ContentOverlayGrid.SizeChanged += (_, _) =>
        {
            if (ViewModel.IsSuggestionsOpen) PositionSuggestionsOverlay();
        };
        ViewModel.Sidebar.PropertyChanged += (_, sArgs) =>
        {
            if (sArgs.PropertyName is nameof(SidebarViewModel.IsExpanded) or nameof(SidebarViewModel.SidebarWidth) or nameof(SidebarViewModel.SidebarLayoutWidth))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (ViewModel.IsSuggestionsOpen) PositionSuggestionsOverlay();
                });
            }
        };
        RootGrid.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(RootGrid_PreviewKeyDown), false);
        RootGrid.Loaded += (_, _) =>
        {
            if (!_dpiHooked && Content?.XamlRoot is { } root)
            {
                _dpiHooked = true;
                root.Changed += (_, _) => UpdateTitleBarPassthroughRegions();
            }
            UpdateTitleBarPassthroughRegions();
            RestoreFocusToActiveTabContent();
            if (!_initialHomepageApplied)
            {
                _initialHomepageApplied = true;
                if (!_sessionContext.IsPrivateWindow &&
                    _settings.StartupBehavior == StartupBehavior.OpenHomepage &&
                    !_settings.HomeButtonOpensNewTab &&
                    ViewModel.TabManager.Tabs.Count == 1 &&
                    ViewModel.TabManager.Tabs[0].IsBlankStartPage &&
                    !string.IsNullOrWhiteSpace(_settings.HomepageUrl) &&
                    !_settings.HomepageUrl.Equals("mew://newtab", StringComparison.OrdinalIgnoreCase))
                {
                    DispatcherQueue.TryEnqueue(async () => await ViewModel.SubmitAddressAsync(_settings.HomepageUrl));
                }
            }
        };

        if (AppWindow is { } appWin)
        {
            appWin.Changed += OnAppWindowChanged;
            appWin.Closing += OnAppWindowClosing;
        }
        Closed += OnWindowClosed;

        ViewModel.Sidebar.RefreshSpaces();
        SyncActiveTabDisplay();
    }

    public async Task<string?> NavigateForVerificationAsync(Guid tabId, string url, int timeoutMs = 20000)
    {
        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is null) return "Tab not found";

        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = GetOrCreateTabHost(tab);
        double desiredZoom = ResolveDesiredZoomForUrl(url, tab.IsPrivate || _sessionContext.IsPrivateWindow);
        host.ApplyOriginZoomBeforeNavigation(desiredZoom);
        tab.ZoomFactor = host.ZoomFactor;
        if (SecurityNavigationPolicy.NormalizeOrigin(url) is { } startOrigin)
        {
            _lastAppliedZoomOrigins[tab.Id] = startOrigin;
        }
        tab.LifecycleState = TabLifecycleState.Active;
        ApplySplitLayout();

        void OnState(WebView2TabHost h)
        {
            if (!h.IsLoading && !string.IsNullOrEmpty(h.CurrentUrl))
            {
                tcs.TrySetResult(null);
            }
        }

        void OnFail(WebView2TabHost h, ErrorPageInfo err)
        {
            tcs.TrySetResult($"{err.ErrorCode}: {err.Detail}");
        }

        host.StateChanged += OnState;
        host.NavigationFailed += OnFail;
        try
        {
            await host.NavigateAsync(url);
            using var cts = new CancellationTokenSource(timeoutMs);
            using var reg = cts.Token.Register(() => tcs.TrySetResult("Timeout"));
            return await tcs.Task;
        }
        finally
        {
            host.StateChanged -= OnState;
            host.NavigationFailed -= OnFail;
        }
    }

    public WebView2TabHost? TryGetTabHost(Guid tabId)
        => _tabHosts.TryGetValue(tabId, out var host) ? host : null;

    public int LiveWebViewCount => _tabHosts.Count;
    public TabLifecycleCoordinator LifecycleCoordinator => _lifecycleCoordinator;
    public ProcessMemoryProfiler MemoryProfiler => _memoryProfiler;
    public DownloadManagerService DownloadManager => _downloadManager;
    public PrivacyService PrivacyService => _privacyService;
    public IWebView2EnvironmentService EnvironmentService => _environmentService;
    public double WindowRasterizationScale => _placementHelper.CurrentScale;

    public bool SimulateShellCommandForVerification(BrowserShortcutCommand command)
    {
        ExecuteShortcutCommand(command);
        return true;
    }

    internal VerticalSidebarView SidebarControlForVerification => SidebarView;
    internal TextBox AddressBoxForVerification => AddressBox;
    internal Border AddressBarBorderForVerification => AddressBarBorder;
    internal Border SuggestionsOverlayForVerification => SuggestionsOverlay;
    internal Grid ContentOverlayGridForVerification => ContentOverlayGrid;
    internal bool HasInteractiveOpenPopupForVerification() => HasInteractiveOpenPopup();
    internal Button[] ToolbarButtonsForVerification => [HomeButton, SidebarToggleBtn, BookmarksToolbarBtn, HistoryToolbarBtn, DownloadsToolbarBtn, SplitToggleBtn];
    internal bool IsToolbarButtonVisibleForVerification(string name) => name switch
    {
        "home" => HomeButton.Visibility == Visibility.Visible,
        "sidebar" => SidebarToggleBtn.Visibility == Visibility.Visible,
        "bookmarks" => BookmarksToolbarBtn.Visibility == Visibility.Visible,
        "history" => HistoryToolbarBtn.Visibility == Visibility.Visible,
        "downloads" => DownloadsToolbarBtn.Visibility == Visibility.Visible,
        "split" => SplitToggleBtn.Visibility == Visibility.Visible,
        _ => false
    };

    internal Task<CoreWebView2Profile?> GetOrEnsureNormalProfileForExtensionsForVerificationAsync()
        => GetOrEnsureNormalProfileForExtensionsAsync();

    internal async Task<T> MeasureDialogForVerificationAsync<T>(ContentDialog dialog, double maxWidthOverride, Func<ContentDialog, T> inspector)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            sender.Opened -= OnOpened;
            DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(250);
                try
                {
                    tcs.TrySetResult(inspector(sender));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
                finally
                {
                    try { sender.Hide(); } catch { }
                }
            });
        }

        dialog.Opened += OnOpened;
        if (maxWidthOverride > 0)
        {
            dialog.MaxWidth = maxWidthOverride;
            dialog.Width = maxWidthOverride;
        }
        await ShowModalDialogAsync(dialog);
        return await tcs.Task;
    }

    public async Task<(double avgOpenMs, double maxOpenMs)> MeasureMenuOpenLatencyForVerificationAsync(int cycles)
    {
        var times = new List<double>();
        for (int i = 0; i < cycles; i++)
        {
            var sw = Stopwatch.StartNew();
            if (MenuButton.Flyout is { } flyout)
            {
                flyout.ShowAt(MenuButton);
                await Task.Delay(35);
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
                flyout.Hide();
                await Task.Delay(25);
            }
        }
        return times.Count == 0 ? (0, 0) : (times.Average(), times.Max());
    }

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragTitleBar);

        if (AppWindow is { } appWindow)
        {
            appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            appWindow.Title = _sessionContext.IsPrivateWindow ? "Mew (Private)" : "Mew";

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mew.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            WindowPlacementState? saved = _persistWindowPlacement ? _settingsStore.LoadWindowPlacement() : null;
            if (_initialWindowIndex > 0 && saved is { IsMaximized: false })
            {
                int cascade = 28 * ((_initialWindowIndex - 1) % 6 + 1);
                saved = saved with { X = saved.X + cascade, Y = saved.Y + cascade };
            }
            else if (_initialWindowIndex > 0 && saved is null)
            {
                var wa = _placementHelper.GetPrimaryOrWindowWorkArea();
                double sc = _placementHelper.CurrentScale;
                int defW = (int)Math.Round(WindowPlacementCalculator.DefaultWidth * sc);
                int defH = (int)Math.Round(WindowPlacementCalculator.DefaultHeight * sc);
                int offset = 28 * (_initialWindowIndex % 6);
                saved = new WindowPlacementState(
                    wa.X + Math.Max(0, (wa.Width - defW) / 2) + offset,
                    wa.Y + Math.Max(0, (wa.Height - defH) / 2) + offset,
                    defW,
                    defH,
                    IsMaximized: false);
            }

            _placementHelper.ApplyInitialPlacement(appWindow, saved);
        }
    }

    public void ApplyTheme(AppThemeMode mode)
    {
        var (_, effectiveLight, _) = ThemePaletteManager.ApplyTheme(mode, RootGrid, AppWindow);

        foreach (var host in _tabHosts.Values)
        {
            host.SetThemeBackground(effectiveLight);
            if (host.Core is { } core)
            {
                _privacyService.ApplyProfileAndSecuritySettings(core, _sessionContext.IsPrivateWindow);
            }
        }

        UpdateAddressBarVisualState();
        UpdateSplitPaneButtonStyles();
    }

    private void WireViewModelAndTabEvents()
    {
        ViewModel.NavigateTabRequested += NavigateTabAsync;
        ViewModel.ResetTabToStartPageRequested += id =>
        {
            DisposeTabHost(id);
            ApplySplitLayout();
        };
        ViewModel.BackRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.GoBack(); };
        ViewModel.ForwardRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.GoForward(); };
        ViewModel.ReloadRequested += async id =>
        {
            var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == id);
            if (tab is { IsBlankStartPage: true } ||
                (tab is not null && string.Equals(tab.Url, "about:blank", StringComparison.OrdinalIgnoreCase)))
            {
                if (tab is not null && string.Equals(tab.Url, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    tab.Url = string.Empty;
                    tab.Title = "New Tab";
                }
                DisposeTabHost(id);
                ViewModel.ShowStartPage();
                ApplySplitLayout();
                return;
            }
            if (_tabHosts.TryGetValue(id, out var h))
            {
                if (tab is not null && !string.IsNullOrWhiteSpace(tab.Url) &&
                    (h.Core is null ||
                     string.IsNullOrWhiteSpace(h.CurrentUrl) ||
                     string.Equals(h.CurrentUrl, "about:blank", StringComparison.OrdinalIgnoreCase) ||
                     !string.Equals(h.CurrentUrl.TrimEnd('/'), tab.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
                {
                    await NavigateTabAsync(tab.Id, tab.Url);
                }
                else
                {
                    h.Reload();
                }
            }
            else if (tab is { IsBlankStartPage: false })
            {
                await NavigateTabAsync(tab.Id, tab.Url);
            }
        };
        ViewModel.HardReloadRequested += async id =>
        {
            var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == id);
            if (tab is { IsBlankStartPage: true } ||
                (tab is not null && string.Equals(tab.Url, "about:blank", StringComparison.OrdinalIgnoreCase)))
            {
                if (tab is not null && string.Equals(tab.Url, "about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    tab.Url = string.Empty;
                    tab.Title = "New Tab";
                }
                DisposeTabHost(id);
                ViewModel.ShowStartPage();
                ApplySplitLayout();
                return;
            }
            if (_tabHosts.TryGetValue(id, out var h))
            {
                if (tab is not null && !string.IsNullOrWhiteSpace(tab.Url) &&
                    (h.Core is null ||
                     string.IsNullOrWhiteSpace(h.CurrentUrl) ||
                     string.Equals(h.CurrentUrl, "about:blank", StringComparison.OrdinalIgnoreCase) ||
                     !string.Equals(h.CurrentUrl.TrimEnd('/'), tab.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
                {
                    await NavigateTabAsync(tab.Id, tab.Url);
                }
                else
                {
                    await h.HardReloadAsync();
                }
            }
            else if (tab is { IsBlankStartPage: false })
            {
                await NavigateTabAsync(tab.Id, tab.Url);
            }
        };
        ViewModel.StopRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.Stop(); };
        ViewModel.PrintRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.Print(); };
        ViewModel.SavePageRequested += async id => { if (_tabHosts.TryGetValue(id, out var h)) await h.SavePageAsync(); };
        ViewModel.OpenFileRequested += async () => await OpenLocalFileAsync();
        ViewModel.ZoomChangeRequested += async (id, factor) =>
        {
            if (_tabHosts.TryGetValue(id, out var h))
            {
                await h.SetZoomFactorAsync(factor);
                var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == id);
                if (tab is not null && !tab.IsPrivate && !_sessionContext.IsPrivateWindow &&
                    SecurityNavigationPolicy.NormalizeOrigin(tab.Url) is { } origin)
                {
                    _lastAppliedZoomOrigins[tab.Id] = origin;
                    if (Math.Abs(factor - _settings.DefaultZoomFactor) < 0.01)
                    {
                        tab.HasCustomZoom = false;
                        _siteZoomStore?.ClearZoom(origin);
                    }
                    else
                    {
                        tab.HasCustomZoom = true;
                        _siteZoomStore?.SetZoom(origin, factor);
                    }
                }
                else if (tab is not null)
                {
                    tab.HasCustomZoom = Math.Abs(factor - _settings.DefaultZoomFactor) >= 0.01;
                }
            }
        };
        ViewModel.FullScreenToggleRequested += SetWindowFullScreen;
        ViewModel.ToggleReaderModeRequested += ToggleReaderModeAsync;
        ViewModel.RefreshReaderHtmlRequested += RenderCurrentReaderArticleAsync;
        ViewModel.SplitLayoutChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            ApplySplitLayout();
            UpdateSplitPaneButtonStyles();
        });
        ViewModel.NewWindowRequested += () => _openNewWindowAction();
        ViewModel.NewPrivateWindowRequested += () => _openPrivateWindowAction();
        ViewModel.OpenPrivacyDialogRequested += async () => await ShowPrivacyDialogAsync(focusClearData: false);
        ViewModel.OpenSettingsDialogRequested += async () => await ShowSettingsDialogAsync();
        ViewModel.FocusAddressBarRequested += FocusAddressBar;
        ViewModel.FocusSearchBarRequested += FocusSearchBar;
        ViewModel.BookmarksBarPreferenceChanged += () => _ = _settingsStore.SaveAsync(_settings);
        ViewModel.OpenDevToolsRequested += () =>
        {
            if (ViewModel.FocusedTargetTab is { IsBlankStartPage: false } t && _tabHosts.TryGetValue(t.Id, out var h))
            {
                h.OpenDevTools();
            }
        };
        ViewModel.ViewPageSourceRequested += async () => await OpenActiveTabSourceAsync();
        ViewModel.OpenLastDownloadRequested += () =>
        {
            if (_lastCompletedDownload is { } dl && !DownloadManagerService.IsPotentiallyExecutable(dl.FilePath))
            {
                DownloadManagerService.OpenDownloadedFile(dl);
            }
            else
            {
                _ = ShowLibraryDialogAsync("downloads");
            }
        };
        ViewModel.ShowLastDownloadInFolderRequested += () =>
        {
            if (_lastCompletedDownload is { } dl)
            {
                DownloadManagerService.ShowInFolder(dl);
            }
        };
        _downloadManager.DownloadCompleted += OnDownloadCompleted;
        ViewModel.OpenBlockedPopupOnceRequested += () => DispatcherQueue.TryEnqueue(async () =>
        {
            if (!string.IsNullOrWhiteSpace(_lastBlockedPopupUri))
            {
                await OpenTargetInBestDispositionAsync(_lastBlockedPopupUri, _lastBlockedPopupPreferWindow);
            }
        });
        ViewModel.AlwaysAllowBlockedPopupsRequested += () => DispatcherQueue.TryEnqueue(async () =>
        {
            if (!string.IsNullOrWhiteSpace(_lastBlockedPopupOrigin))
            {
                if (_sessionContext.IsPrivateWindow)
                {
                    _privateSessionAllowedPopupOrigins.Add(_lastBlockedPopupOrigin);
                }
                else
                {
                    _permissionStore.SetDecision(_lastBlockedPopupOrigin, PopupPolicy.PermissionKind, "Allow");
                }
            }

            if (!string.IsNullOrWhiteSpace(_lastBlockedPopupUri))
            {
                await OpenTargetInBestDispositionAsync(_lastBlockedPopupUri, _lastBlockedPopupPreferWindow);
            }
        });
        ViewModel.OpenCommandPaletteRequested += () =>
        {
            CaptureFocusBeforeOverlay();
            DispatcherQueue.TryEnqueue(() =>
            {
                CommandPaletteList.SelectedIndex = ViewModel.PaletteItems.Count > 0 ? 0 : -1;
                CommandPaletteInput.Focus(FocusState.Programmatic);
            });
        };
        ViewModel.FindQueryChanged += async q =>
        {
            if (ViewModel.FocusedTargetTab is { } t && _tabHosts.TryGetValue(t.Id, out var h))
            {
                await h.StartFindAsync(q);
            }
        };
        ViewModel.FindStepRequested += next =>
        {
            if (ViewModel.FocusedTargetTab is { } t && _tabHosts.TryGetValue(t.Id, out var h))
            {
                if (next) h.FindNext();
                else h.FindPrevious();
            }
        };
        ViewModel.FindClosed += () =>
        {
            if (ViewModel.FocusedTargetTab is { } t && _tabHosts.TryGetValue(t.Id, out var h))
            {
                h.StopFind();
            }
            RestoreFocusAfterOverlay();
        };

        ViewModel.PropertyChanged += OnViewModelOverlayPropertyChanged;

        ViewModel.Sidebar.ToggleMuteRequested += id =>
        {
            if (_tabHosts.TryGetValue(id, out var h)) h.ToggleMute();
        };
        ViewModel.Sidebar.SuspendTabRequested += async id => await _lifecycleCoordinator.SuspendSpecificTabAsync(id);
        ViewModel.Sidebar.DiscardTabRequested += async id => await _lifecycleCoordinator.DiscardSpecificTabAsync(id);
        ViewModel.Sidebar.OpenInSplitViewRequested += async secondaryId =>
        {
            var primary = ViewModel.TabManager.ActiveTab;
            if (primary is null || primary.Id == secondaryId) return;
            ViewModel.SplitView.Enable(primary.Id, secondaryId);
            await EnsureSplitPaneLoadedAsync(secondaryId);
        };
        ViewModel.Sidebar.OpenPerformanceDialogRequested += async () => await ShowPerformanceDialogAsync();
        ViewModel.Sidebar.OpenLibraryDialogRequested += async section => await ShowLibraryDialogAsync(section);

        ViewModel.TabManager.ActiveTabChanged += _ => DispatcherQueue.TryEnqueue(SyncActiveTabDisplay);
        ViewModel.TabManager.TabClosing += tab => DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.SplitView.IsEnabled &&
                (ViewModel.SplitView.PrimaryTabId == tab.Id || ViewModel.SplitView.SecondaryTabId == tab.Id))
            {
                ViewModel.SplitView.Exit();
            }
            DisposeTabHost(tab.Id);
        });
        ViewModel.TabManager.TabRestored += tab =>
        {
            DispatcherQueue.TryEnqueue(async () =>
            {
                if (!tab.IsBlankStartPage)
                {
                    await NavigateTabAsync(tab.Id, tab.Url);
                }
            });
        };
    }

    private void OnViewModelOverlayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.IsCommandPaletteOpen):
                UpdateAnimatedOverlay(CommandPaletteOverlay, ViewModel.IsCommandPaletteOpen, slideOffsetY: -10, MotionSystem.OverlayDurationMs);
                if (!ViewModel.IsCommandPaletteOpen)
                {
                    RestoreFocusAfterOverlay();
                }
                break;

            case nameof(MainWindowViewModel.IsFindBarOpen):
                UpdateAnimatedOverlay(FindBarBorder, ViewModel.IsFindBarOpen, slideOffsetY: -8, MotionSystem.OverlayDurationMs);
                break;

            case nameof(MainWindowViewModel.IsSuggestionsOpen):
                if (ViewModel.IsSuggestionsOpen)
                {
                    PositionSuggestionsOverlay();
                }
                UpdateAnimatedOverlay(SuggestionsOverlay, ViewModel.IsSuggestionsOpen, slideOffsetY: -6, MotionSystem.HoverDurationMs);
                break;

            case nameof(MainWindowViewModel.HasError):
                UpdateAnimatedOverlay(ErrorOverlay, ViewModel.HasError, slideOffsetY: 0, MotionSystem.HoverDurationMs);
                break;

            case nameof(MainWindowViewModel.IsReaderModeOpen):
                UpdateAnimatedOverlay(ReaderOverlay, ViewModel.IsReaderModeOpen, slideOffsetY: 0, MotionSystem.OverlayDurationMs);
                if (!ViewModel.IsReaderModeOpen)
                {
                    CloseReaderWebView();
                    RestoreFocusToActiveTabContent();
                }
                break;
        }
    }

    private static void UpdateAnimatedOverlay(UIElement element, bool show, double slideOffsetY, int durationMs)
    {
        if (show)
        {
            element.IsHitTestVisible = true;
            MotionSystem.AnimateFadeSlideIn(element, slideOffsetY, durationMs);
        }
        else
        {
            element.IsHitTestVisible = false;
            MotionSystem.AnimateFadeOutAndCollapse(element, Math.Min(durationMs, MotionSystem.HoverDurationMs));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetKeyState")]
    private static extern short NativeGetKeyState(int nVirtKey);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short NativeGetAsyncKeyState(int nVirtKey);

    private static bool IsModifierDown(int nativeVk, VirtualKey xamlVk)
        => (NativeGetAsyncKeyState(nativeVk) & 0x8000) != 0 ||
           (NativeGetKeyState(nativeVk) & 0x8000) != 0 ||
           InputKeyboardSource.GetKeyStateForCurrentThread(xamlVk)
               .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private static ShortcutModifiers GetCurrentModifiers()
    {
        var mods = ShortcutModifiers.None;
        if (IsModifierDown(0x11 /* VK_CONTROL */, VirtualKey.Control))
        {
            mods |= ShortcutModifiers.Control;
        }
        if (IsModifierDown(0x10 /* VK_SHIFT */, VirtualKey.Shift))
        {
            mods |= ShortcutModifiers.Shift;
        }
        if (IsModifierDown(0x12 /* VK_MENU */, VirtualKey.Menu))
        {
            mods |= ShortcutModifiers.Alt;
        }
        return mods;
    }

    private bool HasInteractiveOpenPopup()
    {
        if (Content?.XamlRoot is not { } root) return false;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            if (popup.IsOpen && popup.Child is not ToolTip)
            {
                return true;
            }
        }
        return false;
    }

    private ShortcutFocusContext GetCurrentShortcutFocusContext()
    {
        if (_activeModalDialogCount > 0)
        {
            return ShortcutFocusContext.ModalDialogOpen;
        }

        if (HasInteractiveOpenPopup())
        {
            return ShortcutFocusContext.PopupMenuOpen;
        }

        if (Content?.XamlRoot is { } root)
        {
            var focused = FocusManager.GetFocusedElement(root);
            if (ReferenceEquals(focused, FindTextBox))
            {
                return ShortcutFocusContext.FindBarInput;
            }
            if (focused is TextBox or PasswordBox or RichEditBox)
            {
                return ShortcutFocusContext.ShellTextInput;
            }
            if ((focused is WebView2 || focused is null) &&
                ViewModel.FocusedTargetTab is { } focusedTab &&
                _tabHosts.TryGetValue(focusedTab.Id, out var focusedHost) &&
                focusedHost.IsEditableFocused)
            {
                return ShortcutFocusContext.WebPageEditable;
            }
        }

        return ShortcutFocusContext.WebPage;
    }

    private void ExecuteShortcutCommand(BrowserShortcutCommand command)
    {
        var now = DateTimeOffset.UtcNow;
        if (command == _lastShortcutCommand && (now - _lastShortcutTimestampUtc).TotalMilliseconds < 15)
        {
            return;
        }
        _lastShortcutCommand = command;
        _lastShortcutTimestampUtc = now;

        if (ViewModel.IsCommandPaletteOpen && command != BrowserShortcutCommand.OpenCommandPalette)
        {
            ViewModel.CloseCommandPaletteCommand.Execute(null);
        }

        switch (command)
        {
            case BrowserShortcutCommand.NewTab:
                ViewModel.OpenNewTabCommand.Execute(null);
                DispatcherQueue.TryEnqueue(() =>
                {
                    StartSearchBox.Text = string.Empty;
                    StartSearchBox.Focus(FocusState.Programmatic);
                });
                break;
            case BrowserShortcutCommand.CloseTab:
                _ = HandleCtrlWCloseAsync();
                break;
            case BrowserShortcutCommand.ReopenClosedTab:
                ViewModel.ReopenClosedTabCommand.Execute(null);
                break;
            case BrowserShortcutCommand.DuplicateTab:
                ViewModel.DuplicateActiveTabCommand.Execute(null);
                break;
            case BrowserShortcutCommand.NextTab:
                ViewModel.TabManager.SelectNextTab();
                break;
            case BrowserShortcutCommand.PreviousTab:
                ViewModel.TabManager.SelectPreviousTab();
                break;
            case BrowserShortcutCommand.SwitchToTab1:
            case BrowserShortcutCommand.SwitchToTab2:
            case BrowserShortcutCommand.SwitchToTab3:
            case BrowserShortcutCommand.SwitchToTab4:
            case BrowserShortcutCommand.SwitchToTab5:
            case BrowserShortcutCommand.SwitchToTab6:
            case BrowserShortcutCommand.SwitchToTab7:
            case BrowserShortcutCommand.SwitchToTab8:
                ViewModel.TabManager.SelectTabByIndex((int)command - (int)BrowserShortcutCommand.SwitchToTab1);
                break;
            case BrowserShortcutCommand.SwitchToLastTab:
                ViewModel.TabManager.SelectTabByIndex(int.MaxValue);
                break;
            case BrowserShortcutCommand.FocusAddressBar:
                FocusAddressBar();
                break;
            case BrowserShortcutCommand.FocusSearchBar:
                FocusSearchBar();
                break;
            case BrowserShortcutCommand.Reload:
                ViewModel.ReloadOrStopCommand.Execute(null);
                break;
            case BrowserShortcutCommand.HardReload:
                ViewModel.HardReloadCommand.Execute(null);
                break;
            case BrowserShortcutCommand.FindOnPage:
                CaptureFocusBeforeOverlay();
                ViewModel.IsSuggestionsOpen = false;
                ViewModel.OpenFindBarCommand.Execute(null);
                DispatcherQueue.TryEnqueue(() =>
                {
                    FindTextBox.Focus(FocusState.Programmatic);
                    FindTextBox.SelectAll();
                });
                break;
            case BrowserShortcutCommand.FindNext:
                if (!ViewModel.IsFindBarOpen)
                {
                    ExecuteShortcutCommand(BrowserShortcutCommand.FindOnPage);
                }
                else
                {
                    ViewModel.FindNextCommand.Execute(null);
                }
                break;
            case BrowserShortcutCommand.FindPrevious:
                if (ViewModel.IsFindBarOpen)
                {
                    ViewModel.FindPreviousCommand.Execute(null);
                }
                break;
            case BrowserShortcutCommand.BookmarkPage:
                ViewModel.ToggleBookmarkCommand.Execute(null);
                break;
            case BrowserShortcutCommand.OpenBookmarks:
                _ = ShowLibraryDialogAsync("bookmarks");
                break;
            case BrowserShortcutCommand.ToggleBookmarksBar:
                ViewModel.ToggleBookmarksBarCommand.Execute(null);
                break;
            case BrowserShortcutCommand.OpenHistory:
                _ = ShowLibraryDialogAsync("history");
                break;
            case BrowserShortcutCommand.OpenDownloads:
                _ = ShowLibraryDialogAsync("downloads");
                break;
            case BrowserShortcutCommand.NewWindow:
                _openNewWindowAction();
                break;
            case BrowserShortcutCommand.NewPrivateWindow:
                _openPrivateWindowAction();
                break;
            case BrowserShortcutCommand.CloseWindow:
                Close();
                break;
            case BrowserShortcutCommand.GoHome:
                _ = ViewModel.GoHomeCommand.ExecuteAsync(null);
                break;
            case BrowserShortcutCommand.ToggleFullScreen:
                ViewModel.ToggleFullScreenCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ZoomIn:
                ViewModel.ZoomInCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ZoomOut:
                ViewModel.ZoomOutCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ResetZoom:
                ViewModel.ZoomResetCommand.Execute(null);
                break;
            case BrowserShortcutCommand.Print:
                ViewModel.PrintPageCommand.Execute(null);
                break;
            case BrowserShortcutCommand.SavePage:
                ViewModel.SavePageCommand.Execute(null);
                break;
            case BrowserShortcutCommand.OpenFile:
                _ = OpenLocalFileAsync();
                break;
            case BrowserShortcutCommand.ClearBrowsingData:
                _ = ShowPrivacyDialogAsync(focusClearData: true);
                break;
            case BrowserShortcutCommand.GoBack:
                ViewModel.GoBackCommand.Execute(null);
                break;
            case BrowserShortcutCommand.GoForward:
                ViewModel.GoForwardCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ToggleSidebar:
                ViewModel.Sidebar.ToggleExpandedCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ToggleSplitView:
                ViewModel.ToggleSplitWithNewTabCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ToggleReaderMode:
                ViewModel.ToggleReaderModeCommand.Execute(null);
                break;
            case BrowserShortcutCommand.OpenDevTools:
                ViewModel.OpenDevToolsCommand.Execute(null);
                break;
            case BrowserShortcutCommand.ViewPageSource:
                ViewModel.ViewPageSourceCommand.Execute(null);
                break;
            case BrowserShortcutCommand.OpenSettings:
                _ = ShowSettingsDialogAsync();
                break;
            case BrowserShortcutCommand.OpenCommandPalette:
                ViewModel.IsSuggestionsOpen = false;
                ViewModel.OpenCommandPaletteCommand.Execute(null);
                break;
        }
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled) return;
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or
            VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or
            VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or
            VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        if (_activeModalDialogCount > 0 || HasInteractiveOpenPopup())
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            if (HandleEscapeKey())
            {
                e.Handled = true;
            }
            return;
        }

        var mods = GetCurrentModifiers();
        var context = GetCurrentShortcutFocusContext();
        var cmd = ShortcutRegistry.Resolve((int)e.Key, mods, context, _settings.CommandPaletteShortcut, _settings.CustomShortcuts);
        if (cmd != BrowserShortcutCommand.None)
        {
            e.Handled = true;
            ExecuteShortcutCommand(cmd);
        }
    }

    private bool HandleEscapeKey()
    {
        if (ViewModel.IsCommandPaletteOpen)
        {
            ViewModel.CloseCommandPaletteCommand.Execute(null);
            return true;
        }

        if (ViewModel.IsSuggestionsOpen)
        {
            DismissSuggestionsAndRestoreAddress();
            return true;
        }

        if (ViewModel.IsFindBarOpen)
        {
            ViewModel.CloseFindBarCommand.Execute(null);
            return true;
        }

        if (ViewModel.IsReaderModeOpen)
        {
            ViewModel.IsReaderModeOpen = false;
            return true;
        }

        if (ViewModel.IsLoading && ViewModel.FocusedTargetTab is { } tab && _tabHosts.TryGetValue(tab.Id, out var h))
        {
            h.Stop();
            return true;
        }

        return false;
    }

    private bool ShouldInterceptEscapeInWebView() =>
        _activeModalDialogCount == 0 &&
        (ViewModel.IsCommandPaletteOpen ||
         ViewModel.IsSuggestionsOpen ||
         ViewModel.IsFindBarOpen ||
         ViewModel.IsReaderModeOpen ||
         ViewModel.IsLoading);

    private async Task HandleCtrlWCloseAsync(Guid? specificTabId = null)
    {
        if (_isClosed) return;

        int openWindows = Math.Max(1, _openWindowCountProvider());
        var action = WindowClosePolicy.DetermineCtrlWAction(
            ViewModel.TabManager.Tabs.Count,
            openWindows,
            _sessionContext.IsPrivateWindow);

        if (action == CtrlWAction.CloseActiveTab)
        {
            var targetId = specificTabId ?? ViewModel.TabManager.ActiveTab?.Id;
            if (targetId is { } id)
            {
                if (ViewModel.SplitView.IsEnabled &&
                    (ViewModel.SplitView.PrimaryTabId == id || ViewModel.SplitView.SecondaryTabId == id))
                {
                    ViewModel.SplitView.Exit();
                }

                if (!ViewModel.TabManager.TryCloseTabOrRequestWindowClose(id))
                {
                    _confirmedClose = true;
                    Close();
                }
            }
            return;
        }

        if (action == CtrlWAction.CloseApplicationWithOptionalConfirm &&
            _downloadManager.HasActiveDownloads(privateOnly: false))
        {
            var dialog = new ContentDialog
            {
                Title = "Downloads in progress",
                Content = "One or more downloads are still running. Closing the last Mew window will cancel them and exit Mew.",
                PrimaryButtonText = "Exit Mew",
                CloseButtonText = "Keep Downloading",
                DefaultButton = ContentDialogButton.Close
            };
            if (await ShowModalDialogAsync(dialog) != ContentDialogResult.Primary)
            {
                return;
            }
        }

        _confirmedClose = true;
        Close();
    }

    private void EnsureNotFullScreenForOmnibox()
    {
        if (!ViewModel.IsFullScreen)
        {
            return;
        }

        if (ViewModel.FocusedTargetTab is { } tab &&
            _tabHosts.TryGetValue(tab.Id, out var host) &&
            host.Core is { ContainsFullScreenElement: true })
        {
            _ = host.ExecuteScriptRawAsync("document.exitFullscreen?.();");
        }

        ViewModel.ToggleFullScreenCommand.Execute(null);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern IntPtr NativeSetFocus(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr NativeFindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string? lpszWindow);

    private void ReclaimXamlWin32Focus()
    {
        var topHwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (topHwnd == IntPtr.Zero) return;
        var bridge = NativeFindWindowEx(topHwnd, IntPtr.Zero, "Microsoft.UI.Content.DesktopChildSiteBridge", null);
        NativeSetFocus(bridge != IntPtr.Zero ? bridge : topHwnd);
    }

    private void FocusAddressBar()
    {
        EnsureNotFullScreenForOmnibox();
        ReclaimXamlWin32Focus();
        _isAddressBoxFocused = true;
        UpdateAddressBarVisualState();
        AddressBox.Focus(FocusState.Programmatic);
        AddressBox.SelectAll();
    }

    private void FocusSearchBar()
    {
        EnsureNotFullScreenForOmnibox();
        ReclaimXamlWin32Focus();
        _isAddressBoxFocused = true;
        UpdateAddressBarVisualState();
        AddressBox.Focus(FocusState.Programmatic);
        ViewModel.AddressText = "? ";
        AddressBox.SelectionStart = 2;
        AddressBox.SelectionLength = 0;
        ViewModel.UpdateSuggestions("? ");
    }

    private void CaptureFocusBeforeOverlay()
    {
        if (Content?.XamlRoot is { } root &&
            FocusManager.GetFocusedElement(root) is Control ctrl &&
            !ReferenceEquals(ctrl, CommandPaletteInput) &&
            !ReferenceEquals(ctrl, FindTextBox))
        {
            _preOverlayFocus = new WeakReference<Control>(ctrl);
        }
    }

    private void RestoreFocusAfterOverlay()
    {
        if (_preOverlayFocus is not null && _preOverlayFocus.TryGetTarget(out var ctrl) && ctrl.IsLoaded)
        {
            _preOverlayFocus = null;
            ctrl.Focus(FocusState.Programmatic);
            return;
        }

        _preOverlayFocus = null;
        RestoreFocusToActiveTabContent();
    }

    private void RestoreFocusToActiveTabContent()
    {
        if (_isClosed || _activeModalDialogCount > 0 || ViewModel.IsCommandPaletteOpen || _isAddressBoxFocused)
        {
            return;
        }

        if (Content?.XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), FindTextBox))
        {
            return;
        }

        var targetTab = ViewModel.FocusedTargetTab;
        if (targetTab is null) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed || _activeModalDialogCount > 0 || ViewModel.IsCommandPaletteOpen || _isAddressBoxFocused)
            {
                return;
            }

            if (targetTab.IsBlankStartPage && !ViewModel.SplitView.IsEnabled)
            {
                StartSearchBox.Focus(FocusState.Programmatic);
            }
            else if (_tabHosts.TryGetValue(targetTab.Id, out var host) &&
                     host.Control is { Visibility: Visibility.Visible } ctrl)
            {
                ctrl.Focus(FocusState.Programmatic);
            }
        });
    }

    private void SetWindowFullScreen(bool fullScreen)
    {
        if (AppWindow is null) return;

        if (fullScreen)
        {
            _wasMaximizedBeforeFullScreen = AppWindow.Presenter is OverlappedPresenter p &&
                                            p.State == OverlappedPresenterState.Maximized;
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            TitleBarRow.Height = new GridLength(0);
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            TitleBarRow.Height = new GridLength(46);
            if (_wasMaximizedBeforeFullScreen && AppWindow.Presenter is OverlappedPresenter overlapped)
            {
                overlapped.Maximize();
            }
            UpdateTitleBarPassthroughRegions();
        }
    }

    private async Task OpenLocalFileAsync()
    {
        if (_isClosed) return;
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            picker.FileTypeFilter.Add(".html");
            picker.FileTypeFilter.Add(".htm");
            picker.FileTypeFilter.Add(".pdf");
            picker.FileTypeFilter.Add(".svg");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add("*");

            var hwnd = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();
            if (file is not null && !string.IsNullOrWhiteSpace(file.Path))
            {
                var uri = new Uri(file.Path).AbsoluteUri;
                await ViewModel.SubmitAddressAsync(uri);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Open file picker failed");
        }
    }

    private async Task NavigateTabAsync(Guid tabId, string url)
    {
        if (_isClosed) return;
        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is null) return;

        if (ViewModel.IsReaderModeOpen)
        {
            ViewModel.IsReaderModeOpen = false;
        }

        var host = GetOrCreateTabHost(tab);
        double desiredZoom = ResolveDesiredZoomForUrl(url, tab.IsPrivate || _sessionContext.IsPrivateWindow);
        host.ApplyOriginZoomBeforeNavigation(desiredZoom);
        tab.ZoomFactor = host.ZoomFactor;
        if (SecurityNavigationPolicy.NormalizeOrigin(url) is { } navOrigin)
        {
            _lastAppliedZoomOrigins[tab.Id] = navOrigin;
        }
        var restoreScroll = tab.LifecycleState == TabLifecycleState.Discarded ? tab.SavedScrollY : 0;
        tab.LifecycleState = TabLifecycleState.Active;
        ApplySplitLayout();
        await host.NavigateAsync(url, restoreScroll);
        if (_isClosed) return;
        _lifecycleCoordinator.SyncTimerState();
        _sessionContext.SessionPersistence?.ScheduleSave();
    }

    private WebView2TabHost GetOrCreateTabHost(BrowserTabModel tab)
    {
        if (_tabHosts.TryGetValue(tab.Id, out var existing))
        {
            return existing;
        }

        bool isPriv = _sessionContext.IsPrivateWindow || tab.IsPrivate;
        var profileName = isPriv
            ? $"Private_{_sessionContext.WindowId:N}"
            : "Default";

        var host = new WebView2TabHost(
            tab.Id,
            _environmentService,
            _faviconCache,
            _blockerService,
            _privacyService,
            DispatcherQueue,
            () => Content?.XamlRoot,
            _loggerFactory.CreateLogger<WebView2TabHost>(),
            isPriv,
            profileName,
            () => _settings.CommandPaletteShortcut,
            () => _settings.CustomShortcuts,
            ShouldInterceptEscapeInWebView,
            ShowModalDialogQueuedAsync);

        host.StateChanged += h => DispatcherQueue.TryEnqueue(() => OnTabHostStateChanged(h));
        host.FaviconUpdated += (h, img, uri) => DispatcherQueue.TryEnqueue(() =>
        {
            tab.FaviconUrl = uri;
            ViewModel.Sidebar.UpdateTabFavicon(h.TabId, img);
        });
        host.BlockedCountChanged += (h, count) => DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.FocusedTargetTab?.Id == h.TabId)
            {
                ViewModel.BlockedCount = count;
                ViewModel.ShowBlockedCountBadge = count > 0;
            }
        });
        host.NavigationFailed += (h, err) => DispatcherQueue.TryEnqueue(() => ViewModel.ShowNavigationError(tab, err));
        host.NewWindowRequested += (senderHost, nwArgs) => HandleNewWindowRequested(tab, senderHost, nwArgs);
        host.WindowCloseRequested += h => DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            if (_tabActiveDownloadCounts.TryGetValue(h.TabId, out int activeDl) && activeDl > 0)
            {
                _deferredCloseAfterDownloadTabs.Add(h.TabId);
                if (_pendingDownloadTabOpeners.TryGetValue(h.TabId, out var openerId) &&
                    openerId != Guid.Empty &&
                    ViewModel.TabManager.Tabs.Any(t => t.Id == openerId))
                {
                    h.SetVisible(false);
                    ViewModel.TabManager.SelectTab(openerId);
                    ApplySplitLayout();
                }
                return;
            }
            _ = HandleCtrlWCloseAsync(h.TabId);
        });
        host.FullScreenChanged += (_, isFs) => DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.TabManager.ActiveTab?.Id == tab.Id && ViewModel.IsFullScreen != isFs)
            {
                ViewModel.ToggleFullScreenCommand.Execute(null);
            }
        });
        host.UnsavedInputChanged += (_, dirty) => DispatcherQueue.TryEnqueue(() =>
        {
            tab.HasUnsavedInputHint = dirty;
        });
        host.DownloadStarting += (_, dlArgs) =>
        {
            var isPrivTab = isPriv;
            var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var op = dlArgs.DownloadOperation;
            _downloadManager.HandleDownloadStarting(dlArgs, DispatcherQueue, isPrivTab, () => ownerHwnd);

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isClosed) return;
                if (!string.IsNullOrEmpty(tab.LastErrorText) &&
                    (ViewModel.ErrorCode == "ConnectionAborted" || ViewModel.ErrorCode == "Disconnected"))
                {
                    tab.LastErrorText = null;
                    if (ViewModel.FocusedTargetTab?.Id == tab.Id)
                    {
                        ViewModel.ClearError();
                    }
                }

                bool wasBlankNewWindow = _blankNewWindowTabs.Remove(tab.Id);
                bool shouldTrackDownloadCompletion = wasBlankNewWindow ||
                                                     _deferredCloseAfterDownloadTabs.Contains(tab.Id) ||
                                                     op is { State: CoreWebView2DownloadState.InProgress };

                if (wasBlankNewWindow)
                {
                    _deferredCloseAfterDownloadTabs.Add(tab.Id);
                    if (_pendingDownloadTabOpeners.TryGetValue(tab.Id, out var openerId) &&
                        openerId != Guid.Empty &&
                        ViewModel.TabManager.Tabs.Any(t => t.Id == openerId))
                    {
                        if (_tabHosts.TryGetValue(tab.Id, out var dlHost))
                        {
                            dlHost.SetVisible(false);
                        }
                        ViewModel.TabManager.SelectTab(openerId);
                        ApplySplitLayout();
                    }
                }

                if (!shouldTrackDownloadCompletion)
                {
                    return;
                }

                void FinishDownloadTabTracking()
                {
                    if (_tabActiveDownloadCounts.TryGetValue(tab.Id, out int cur) && cur > 1)
                    {
                        _tabActiveDownloadCounts[tab.Id] = cur - 1;
                    }
                    else
                    {
                        _tabActiveDownloadCounts.Remove(tab.Id);
                    }

                    if (!_deferredCloseAfterDownloadTabs.Contains(tab.Id))
                    {
                        return;
                    }
                    if (_tabActiveDownloadCounts.TryGetValue(tab.Id, out int remaining) && remaining > 0)
                    {
                        return;
                    }

                    _deferredCloseAfterDownloadTabs.Remove(tab.Id);
                    _pendingDownloadTabOpeners.TryGetValue(tab.Id, out var openerId);
                    _pendingDownloadTabOpeners.Remove(tab.Id);

                    DispatcherQueue.TryEnqueue(async () =>
                    {
                        await Task.Delay(150);
                        if (_isClosed) return;
                        if (ViewModel.TabManager.Tabs.Any(t => t.Id == tab.Id))
                        {
                            ViewModel.TabManager.RemoveTabWithoutRecordingHistory(tab.Id);
                            if (openerId != Guid.Empty && ViewModel.TabManager.Tabs.Any(t => t.Id == openerId))
                            {
                                ViewModel.TabManager.SelectTab(openerId);
                            }
                        }
                    });
                }

                _tabActiveDownloadCounts[tab.Id] = _tabActiveDownloadCounts.TryGetValue(tab.Id, out int c) ? c + 1 : 1;
                if (op is null || op.State != CoreWebView2DownloadState.InProgress)
                {
                    FinishDownloadTabTracking();
                }
                else
                {
                    void OnTempDlStateChanged(CoreWebView2DownloadOperation senderOp, object _)
                    {
                        if (senderOp.State != CoreWebView2DownloadState.InProgress)
                        {
                            try { senderOp.StateChanged -= OnTempDlStateChanged; } catch { }
                            DispatcherQueue.TryEnqueue(FinishDownloadTabTracking);
                        }
                    }
                    op.StateChanged += OnTempDlStateChanged;
                }
            });
        };
        host.ExternalProtocolRequested += (_, externalUri) => DispatcherQueue.TryEnqueue(async () =>
        {
            await PromptExternalUriAsync(externalUri);
        });
        host.FindMatchCountChanged += (_, activeIdx, total) => DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.FindStatusText = total == 0 ? "0 / 0" : $"{activeIdx + 1} / {total}";
        });
        host.ShellShortcutPressed += (senderHost, k, mods) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_activeModalDialogCount > 0 || HasInteractiveOpenPopup())
            {
                return;
            }
            if (k == VirtualKey.Escape)
            {
                HandleEscapeKey();
                return;
            }
            var context = senderHost.IsEditableFocused
                ? ShortcutFocusContext.WebPageEditable
                : ShortcutFocusContext.WebPage;
            var cmd = ShortcutRegistry.Resolve((int)k, mods, context, _settings.CommandPaletteShortcut, _settings.CustomShortcuts);
            if (cmd != BrowserShortcutCommand.None)
            {
                ExecuteShortcutCommand(cmd);
            }
        });
        host.ProcessCrashed += (_, kind) => DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.ShowNavigationError(tab, new ErrorPageInfo(
                host.CurrentUrl,
                kind.ToString(),
                "This page stopped responding",
                "The page process ended unexpectedly. Reloading will start a clean renderer."));
        });
        host.ControlRecreated += (_, freshControl) => DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var existingCtrl in WebViewContainer.Children.OfType<WebView2>().ToList())
            {
                if (!ReferenceEquals(existingCtrl, freshControl) &&
                    !_tabHosts.Values.Any(v => !ReferenceEquals(v, host) && ReferenceEquals(v.Control, existingCtrl)))
                {
                    WebViewContainer.Children.Remove(existingCtrl);
                }
            }

            bool isLight = RootGrid.RequestedTheme == ElementTheme.Light ||
                           (RootGrid.RequestedTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Light);
            host.SetThemeBackground(isLight);
            freshControl.Visibility = Visibility.Collapsed;
            if (!WebViewContainer.Children.Contains(freshControl))
            {
                WebViewContainer.Children.Add(freshControl);
            }
            ApplySplitLayout();
        });

        var control = host.EnsureControlCreated();
        bool effectiveLight = RootGrid.RequestedTheme == ElementTheme.Light ||
                              (RootGrid.RequestedTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Light);
        host.SetThemeBackground(effectiveLight);
        var defaultForTab = ResolveDesiredZoomForUrl(tab.Url, isPriv);
        var hasPerSiteZoom = !isPriv && _siteZoomStore?.GetZoom(tab.Url) is not null;
        tab.HasCustomZoom = hasPerSiteZoom;
        var initialZoom = (tab.HasCustomZoom && Math.Abs(tab.ZoomFactor - 1.0) > 0.01)
            ? tab.ZoomFactor
            : defaultForTab;
        host.InitializeDefaultZoomFactor(initialZoom);
        tab.ZoomFactor = host.ZoomFactor;
        control.Visibility = Visibility.Collapsed;
        WebViewContainer.Children.Add(control);
        _tabHosts[tab.Id] = host;
        return host;
    }

    private void HandleNewWindowRequested(
        BrowserTabModel openerTab,
        WebView2TabHost openerHost,
        CoreWebView2NewWindowRequestedEventArgs args)
    {
        if (_isClosed || string.IsNullOrWhiteSpace(args.Uri))
        {
            args.Handled = true;
            return;
        }

        var openerOrigin = PopupPolicy.TryExtractOrigin(openerHost.CurrentUrl)
            ?? PopupPolicy.TryExtractOrigin(openerTab.Url);
        string? savedDecision;
        if (openerOrigin is null)
        {
            savedDecision = null;
        }
        else if (_sessionContext.IsPrivateWindow)
        {
            savedDecision = _privateSessionAllowedPopupOrigins.Contains(openerOrigin) ? "Allow" : null;
        }
        else
        {
            savedDecision = _permissionStore.GetDecision(openerOrigin, PopupPolicy.PermissionKind);
        }

        bool hasPopupFeatures = args.WindowFeatures is { } wf &&
            (wf.HasSize || wf.HasPosition || !wf.ShouldDisplayToolbar || !wf.ShouldDisplayMenuBar);

        _logger.LogDebug("NewWindow requested: Target={Target}, UserInit={UserInit}, ChildCount={ChildCount}",
            LogSanitizer.SanitizeUrlForLog(args.Uri, _sessionContext.IsPrivateWindow || openerTab.IsPrivate),
            args.IsUserInitiated,
            _childPopups.Count);

        var disposition = PopupPolicy.Evaluate(args.IsUserInitiated, hasPopupFeatures, savedDecision);
        if (disposition == PopupDisposition.OpenPopupWindow && _childPopups.Count >= MaxOpenChildPopups)
        {
            disposition = PopupDisposition.BlockUnsolicited;
        }
        if (disposition == PopupDisposition.BlockUnsolicited)
        {
            args.Handled = true;
            BlockedPopupsCount++;
            _lastBlockedPopupUri = args.Uri;
            _lastBlockedPopupOrigin = openerOrigin;
            _lastBlockedPopupPreferWindow = hasPopupFeatures;
            var hostDisplay = openerOrigin ?? "this site";
            ViewModel.BlockedPopupMessage = $"Blocked pop-up from {hostDisplay} ({args.Uri}).";
            ViewModel.IsPopupBlockedBannerOpen = true;
            _logger.LogInformation("Blocked unsolicited popup to {Target} from {Origin}",
                LogSanitizer.SanitizeUrlForLog(args.Uri, _sessionContext.IsPrivateWindow || openerTab.IsPrivate),
                openerOrigin is null ? "[unknown-origin]" : LogSanitizer.SanitizeUrlForLog(openerOrigin, _sessionContext.IsPrivateWindow || openerTab.IsPrivate));
            return;
        }

        _ = CompleteNewWindowRequestAsync(openerTab, openerHost, args, disposition);
    }

    private async Task CompleteNewWindowRequestAsync(
        BrowserTabModel openerTab,
        WebView2TabHost openerHost,
        CoreWebView2NewWindowRequestedEventArgs args,
        PopupDisposition disposition)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (_isClosed)
            {
                args.Handled = true;
                return;
            }

            bool isPriv = _sessionContext.IsPrivateWindow || openerTab.IsPrivate;
            string profileName = isPriv ? $"Private_{_sessionContext.WindowId:N}" : "Default";

            if (disposition == PopupDisposition.OpenPopupWindow)
            {
                var popup = new PopupBrowserWindow(
                    _environmentService,
                    _faviconCache,
                    _blockerService,
                    _privacyService,
                    _downloadManager,
                    _settings,
                    _loggerFactory,
                    isPriv,
                    profileName,
                    _settings.Theme,
                    args.WindowFeatures,
                    openInMainTabCallback: url => DispatcherQueue.TryEnqueue(async () =>
                    {
                        var promoted = ViewModel.TabManager.CreateTab(
                            url: url,
                            title: url,
                            activate: true,
                            spaceId: openerTab.SpaceId,
                            isPrivate: isPriv);
                        await NavigateTabAsync(promoted.Id, url);
                    }),
                    externalProtocolCallback: PromptExternalUriAsync,
                    nestedNewWindowCallback: (senderPopupHost, nestedArgs) =>
                        HandleNewWindowRequested(openerTab, senderPopupHost, nestedArgs));

                popup.Closed += (_, _) => _childPopups.Remove(popup);
                _childPopups.Add(popup);

                var popupCore = await popup.PrepareNewWindowCoreAsync();
                if (_isClosed || popupCore is null)
                {
                    try { popup.Close(); } catch { }
                    args.Handled = true;
                    return;
                }

                TotalPopupsOpenedCount++;
                args.NewWindow = popupCore;
                args.Handled = true;
                return;
            }

            // Open as a native tab while preserving window.opener & window.close()
            var childTab = ViewModel.TabManager.CreateTab(
                url: args.Uri,
                title: args.Uri,
                activate: false,
                spaceId: openerTab.SpaceId,
                isPrivate: isPriv);
            childTab.LifecycleState = TabLifecycleState.Active;
            _blankNewWindowTabs.Add(childTab.Id);
            _pendingDownloadTabOpeners[childTab.Id] = openerTab.Id;

            var childHost = GetOrCreateTabHost(childTab);
            await childHost.EnsureInitializedAsync();
            if (_isClosed || childHost.Core is null)
            {
                _blankNewWindowTabs.Remove(childTab.Id);
                _pendingDownloadTabOpeners.Remove(childTab.Id);
                ViewModel.TabManager.RemoveTabWithoutRecordingHistory(childTab.Id);
                args.Handled = true;
                return;
            }

            TotalPopupsOpenedCount++;
            args.NewWindow = childHost.Core;
            args.Handled = true;
            ViewModel.TabManager.SelectTab(childTab.Id);
            ApplySplitLayout();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed completing NewWindowRequested for {Target}",
                LogSanitizer.SanitizeUrlForLog(args.Uri, _sessionContext.IsPrivateWindow || openerTab.IsPrivate));
            args.Handled = true;
        }
        finally
        {
            try { deferral.Complete(); } catch { }
        }
    }

    private async Task OpenTargetInBestDispositionAsync(string uri, bool preferTabFallback = false)
    {
        _ = preferTabFallback;
        var activeSpace = ViewModel.TabManager.ActiveSpaceId;
        var created = ViewModel.TabManager.CreateTab(
            url: uri,
            title: uri,
            activate: true,
            spaceId: activeSpace,
            isPrivate: _sessionContext.IsPrivateWindow);
        await NavigateTabAsync(created.Id, uri);
    }

    public async Task<BrowserTabModel> ReceiveMovedTabAsync(
        string url,
        string title,
        string? faviconUrl,
        double zoomFactor,
        bool isPinned,
        bool isBlank,
        bool replaceSingleBlankTab)
    {
        BrowserTabModel destTab;
        if (replaceSingleBlankTab &&
            ViewModel.TabManager.Tabs.Count == 1 &&
            ViewModel.TabManager.Tabs[0].IsBlankStartPage &&
            !isPinned)
        {
            destTab = ViewModel.TabManager.Tabs[0];
            destTab.Url = url;
            destTab.Title = string.IsNullOrWhiteSpace(title) ? "New Tab" : title;
            destTab.FaviconUrl = faviconUrl;
            destTab.ZoomFactor = zoomFactor;
            ViewModel.TabManager.SelectTab(destTab.Id);
            ViewModel.Sidebar.RefreshFromManager();
        }
        else
        {
            destTab = ViewModel.TabManager.CreateTab(
                url: url,
                title: title,
                activate: true,
                isPinned: isPinned,
                isPrivate: _sessionContext.IsPrivateWindow);
            destTab.FaviconUrl = faviconUrl;
            destTab.ZoomFactor = zoomFactor;
        }

        if (!isBlank && !string.IsNullOrWhiteSpace(url))
        {
            await NavigateTabAsync(destTab.Id, url);
            if (Math.Abs(zoomFactor - 1.0) > 0.01 && _tabHosts.TryGetValue(destTab.Id, out var h))
            {
                await h.SetZoomFactorAsync(zoomFactor);
            }
        }

        return destTab;
    }

    private void OnTabHostStateChanged(WebView2TabHost host)
    {
        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == host.TabId);
        if (tab is null) return;

        bool wasLoading = tab.IsLoading;
        if (!wasLoading && host.IsLoading)
        {
            tab.LastErrorText = null;
        }

        tab.Url = string.IsNullOrWhiteSpace(host.CurrentUrl) ? tab.Url : host.CurrentUrl;
        tab.Title = string.IsNullOrWhiteSpace(host.Title) ? "New Tab" : host.Title;
        tab.IsLoading = host.IsLoading;
        tab.CanGoBack = host.CanGoBack;
        tab.CanGoForward = host.CanGoForward;
        tab.IsAudioPlaying = host.IsAudioPlaying;
        tab.IsMuted = host.IsMuted;
        tab.ZoomFactor = host.ZoomFactor;

        if (SecurityNavigationPolicy.NormalizeOrigin(tab.Url) is { } curOrigin &&
            (!_lastAppliedZoomOrigins.TryGetValue(tab.Id, out var prevZoomOrigin) ||
             !string.Equals(prevZoomOrigin, curOrigin, StringComparison.OrdinalIgnoreCase)))
        {
            _lastAppliedZoomOrigins[tab.Id] = curOrigin;
            double originZoom = ResolveDesiredZoomForUrl(tab.Url, tab.IsPrivate || _sessionContext.IsPrivateWindow);
            if (Math.Abs(host.ZoomFactor - originZoom) > 0.01)
            {
                _ = host.SetZoomFactorAsync(originZoom);
                tab.ZoomFactor = originZoom;
            }
        }

        if (!host.IsLoading &&
            string.IsNullOrEmpty(tab.LastErrorText) &&
            !string.IsNullOrWhiteSpace(host.CurrentUrl) &&
            !host.CurrentUrl.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase))
        {
            _blankNewWindowTabs.Remove(tab.Id);
            _pendingDownloadTabOpeners.Remove(tab.Id);
        }

        if (wasLoading && !host.IsLoading && !tab.IsPrivate && !_sessionContext.IsPrivateWindow && string.IsNullOrEmpty(tab.LastErrorText))
        {
            try
            {
                _historyStore.RecordVisit(tab.Url, tab.Title);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed persisting history visit for {Target}",
                    LogSanitizer.SanitizeUrlForLog(tab.Url, tab.IsPrivate || _sessionContext.IsPrivateWindow));
            }
            _sessionContext.SessionPersistence?.ScheduleSave();
        }

        ViewModel.Sidebar.UpdateTabPropertiesInPlace(tab.Id);

        if (ViewModel.FocusedTargetTab?.Id == tab.Id)
        {
            SyncAddressBarAndChrome(tab, host);
        }
    }

    private async void SyncActiveTabDisplay()
    {
        var active = ViewModel.TabManager.ActiveTab;
        if (active is null) return;

        if (ViewModel.IsReaderModeOpen)
        {
            ViewModel.IsReaderModeOpen = false;
        }

        if (ViewModel.SplitView.IsEnabled && ViewModel.SplitView.SecondaryTabId != active.Id)
        {
            ViewModel.SplitView.Enable(active.Id, ViewModel.SplitView.SecondaryTabId ?? active.Id, ViewModel.SplitView.Orientation);
        }

        _tabHosts.TryGetValue(active.Id, out var host);

        if (host is null && !active.IsBlankStartPage)
        {
            ViewModel.SyncFromActiveTab(active, null, _isAddressBoxFocused);
            await NavigateTabAsync(active.Id, active.Url);
            RestoreFocusToActiveTabContent();
            return;
        }

        if (host is not null)
        {
            bool wasSuspended = host.IsSuspended || active.LifecycleState == TabLifecycleState.Suspended;
            host.ResumeIfSuspended();
            active.LifecycleState = TabLifecycleState.Active;
            if (wasSuspended)
            {
                _ = _lifecycleCoordinator.RestoreNormalPowerForTabAsync(host, active.Url);
                double desiredOnResume = ResolveDesiredZoomForUrl(active.Url, active.IsPrivate || _sessionContext.IsPrivateWindow);
                if (Math.Abs(host.ZoomFactor - desiredOnResume) > 0.01 || Math.Abs(active.ZoomFactor - desiredOnResume) > 0.01 ||
                    !(active.IsPrivate || _sessionContext.IsPrivateWindow) || !active.HasCustomZoom)
                {
                    await host.SetZoomFactorAsync(desiredOnResume);
                    active.ZoomFactor = desiredOnResume;
                }
            }
        }

        ApplySplitLayout();

        var focused = ViewModel.FocusedTargetTab ?? active;
        _tabHosts.TryGetValue(focused.Id, out var focusedHost);
        SyncAddressBarAndChrome(focused, focusedHost);
        RestoreFocusToActiveTabContent();
    }

    private void SyncAddressBarAndChrome(BrowserTabModel tab, WebView2TabHost? host)
    {
        ViewModel.SyncFromActiveTab(tab, host, _isAddressBoxFocused);
        ReloadIcon.Glyph = tab.IsLoading ? "\uE711" : "\uE72C";

        if (AppWindow is { } appWindow)
        {
            var suffix = _sessionContext.IsPrivateWindow ? " — Mew (Private)" : " — Mew";
            appWindow.Title = string.IsNullOrWhiteSpace(tab.Title) || tab.IsBlankStartPage
                ? (_sessionContext.IsPrivateWindow ? "Mew (Private)" : "Mew")
                : $"{tab.Title}{suffix}";
        }
    }

    private async Task EnsureSplitPaneLoadedAsync(Guid tabId)
    {
        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is not null && !tab.IsBlankStartPage && !_tabHosts.ContainsKey(tab.Id))
        {
            await NavigateTabAsync(tab.Id, tab.Url);
        }
        else if (_tabHosts.TryGetValue(tabId, out var h))
        {
            h.ResumeIfSuspended();
        }
        ApplySplitLayout();
    }

    private void SyncHostMemoryModeForVisibility(Guid tabId, WebView2TabHost host, bool isVisible)
    {
        if (isVisible)
        {
            host.SetLowMemoryMode(false);
            return;
        }

        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        bool keepNormal = tab is { IsAudioPlaying: true } or { IsLoading: true } ||
                          (_tabActiveDownloadCounts.TryGetValue(tabId, out int dlCount) && dlCount > 0);
        if (!keepNormal)
        {
            host.SetLowMemoryMode(true);
        }
    }

    private void ApplySplitLayout()
    {
        var split = ViewModel.SplitView;
        if (!split.IsEnabled || split.PrimaryTabId is not { } pId || split.SecondaryTabId is not { } sId)
        {
            SplitColPrimary.Width = new GridLength(1, GridUnitType.Star);
            SplitColDivider.Width = new GridLength(0);
            SplitColSecondary.Width = new GridLength(0);
            SplitRowPrimary.Height = new GridLength(1, GridUnitType.Star);
            SplitRowDivider.Height = new GridLength(0);
            SplitRowSecondary.Height = new GridLength(0);
            SplitDividerBar.Visibility = Visibility.Collapsed;

            var activeId = ViewModel.TabManager.ActiveTab?.Id;
            foreach (var (id, host) in _tabHosts)
            {
                if (host.Control is { } ctrl)
                {
                    bool visible = activeId == id && !(ViewModel.TabManager.ActiveTab?.IsBlankStartPage ?? true);
                    ctrl.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                    Grid.SetColumn(ctrl, 0);
                    Grid.SetColumnSpan(ctrl, 3);
                    Grid.SetRow(ctrl, 0);
                    Grid.SetRowSpan(ctrl, 3);
                    SyncHostMemoryModeForVisibility(id, host, visible);
                }
            }
            return;
        }

        var ratio = split.PrimaryRatio;
        SplitDividerBar.Visibility = Visibility.Visible;

        if (split.Orientation == SplitOrientation.Horizontal)
        {
            SplitColPrimary.Width = new GridLength(ratio, GridUnitType.Star);
            SplitColDivider.Width = new GridLength(5);
            SplitColSecondary.Width = new GridLength(1.0 - ratio, GridUnitType.Star);
            SplitRowPrimary.Height = new GridLength(1, GridUnitType.Star);
            SplitRowDivider.Height = new GridLength(0);
            SplitRowSecondary.Height = new GridLength(0);

            Grid.SetColumn(SplitDividerBar, 1);
            Grid.SetColumnSpan(SplitDividerBar, 1);
            Grid.SetRow(SplitDividerBar, 0);
            Grid.SetRowSpan(SplitDividerBar, 3);

            Grid.SetColumn(SplitPrimaryFocusBar, 0);
            Grid.SetRow(SplitPrimaryFocusBar, 0);
            Grid.SetColumn(SplitSecondaryFocusBar, 2);
            Grid.SetRow(SplitSecondaryFocusBar, 0);
        }
        else
        {
            SplitColPrimary.Width = new GridLength(1, GridUnitType.Star);
            SplitColDivider.Width = new GridLength(0);
            SplitColSecondary.Width = new GridLength(0);
            SplitRowPrimary.Height = new GridLength(ratio, GridUnitType.Star);
            SplitRowDivider.Height = new GridLength(5);
            SplitRowSecondary.Height = new GridLength(1.0 - ratio, GridUnitType.Star);

            Grid.SetColumn(SplitDividerBar, 0);
            Grid.SetColumnSpan(SplitDividerBar, 3);
            Grid.SetRow(SplitDividerBar, 1);
            Grid.SetRowSpan(SplitDividerBar, 1);

            Grid.SetColumn(SplitPrimaryFocusBar, 0);
            Grid.SetRow(SplitPrimaryFocusBar, 0);
            Grid.SetColumn(SplitSecondaryFocusBar, 0);
            Grid.SetRow(SplitSecondaryFocusBar, 2);
        }

        foreach (var (id, host) in _tabHosts)
        {
            if (host.Control is not { } ctrl) continue;

            if (id == pId)
            {
                ctrl.Visibility = Visibility.Visible;
                Grid.SetColumn(ctrl, 0);
                Grid.SetColumnSpan(ctrl, 1);
                Grid.SetRow(ctrl, 0);
                Grid.SetRowSpan(ctrl, 1);
                SyncHostMemoryModeForVisibility(id, host, isVisible: true);
            }
            else if (id == sId)
            {
                ctrl.Visibility = Visibility.Visible;
                if (split.Orientation == SplitOrientation.Horizontal)
                {
                    Grid.SetColumn(ctrl, 2);
                    Grid.SetColumnSpan(ctrl, 1);
                    Grid.SetRow(ctrl, 0);
                    Grid.SetRowSpan(ctrl, 1);
                }
                else
                {
                    Grid.SetColumn(ctrl, 0);
                    Grid.SetColumnSpan(ctrl, 1);
                    Grid.SetRow(ctrl, 2);
                    Grid.SetRowSpan(ctrl, 1);
                }
                SyncHostMemoryModeForVisibility(id, host, isVisible: true);
            }
            else
            {
                ctrl.Visibility = Visibility.Collapsed;
                SyncHostMemoryModeForVisibility(id, host, isVisible: false);
            }
        }
    }

    private void UpdateSplitPaneButtonStyles()
    {
        if (FocusPrimaryPaneBtn is null || FocusSecondaryPaneBtn is null) return;
        if (TryGetThemeResource("AccentBrush", out var accentRes) &&
            TryGetThemeResource("HairlineBorderBrush", out var hairlineRes) &&
            accentRes is Brush accent &&
            hairlineRes is Brush hairline)
        {
            FocusPrimaryPaneBtn.BorderBrush = ViewModel.IsPrimaryPaneFocused ? accent : hairline;
            FocusSecondaryPaneBtn.BorderBrush = ViewModel.IsSecondaryPaneFocused ? accent : hairline;
        }
    }

    private void FocusPrimaryPaneBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SplitView.SetFocusedPane(SplitPaneFocus.Primary);
        if (ViewModel.FocusedTargetTab is { } t)
        {
            _tabHosts.TryGetValue(t.Id, out var h);
            SyncAddressBarAndChrome(t, h);
        }
        RestoreFocusToActiveTabContent();
    }

    private void FocusSecondaryPaneBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SplitView.SetFocusedPane(SplitPaneFocus.Secondary);
        if (ViewModel.FocusedTargetTab is { } t)
        {
            _tabHosts.TryGetValue(t.Id, out var h);
            SyncAddressBarAndChrome(t, h);
        }
        RestoreFocusToActiveTabContent();
    }

    private void SplitDividerBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingSplitter = true;
        _splitterStartRatio = ViewModel.SplitView.PrimaryRatio;
        var pt = e.GetCurrentPoint(WebViewContainer).Position;
        _splitterStartPos = ViewModel.SplitView.Orientation == SplitOrientation.Horizontal ? pt.X : pt.Y;
        SplitDividerBar.CapturePointer(e.Pointer);
    }

    private void SplitDividerBar_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingSplitter) return;
        var pt = e.GetCurrentPoint(WebViewContainer).Position;
        double total = ViewModel.SplitView.Orientation == SplitOrientation.Horizontal
            ? Math.Max(1, WebViewContainer.ActualWidth)
            : Math.Max(1, WebViewContainer.ActualHeight);
        double pos = ViewModel.SplitView.Orientation == SplitOrientation.Horizontal ? pt.X : pt.Y;
        double delta = (pos - _splitterStartPos) / total;
        ViewModel.SplitView.SetRatio(_splitterStartRatio + delta);
    }

    private void SplitDividerBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingSplitter = false;
        SplitDividerBar.ReleasePointerCapture(e.Pointer);
    }

    private async Task ToggleReaderModeAsync()
    {
        if (ViewModel.IsReaderModeOpen)
        {
            ViewModel.IsReaderModeOpen = false;
            return;
        }

        if (ViewModel.FocusedTargetTab is not { IsBlankStartPage: false } tab ||
            !_tabHosts.TryGetValue(tab.Id, out var host))
        {
            return;
        }

        var rawJson = await host.ExecuteScriptRawAsync(ArticleExtractorScript.Script);
        var parsed = ReaderHtmlBuilder.ParseExtractedJson(rawJson);
        if (parsed is null || parsed.Blocks.Count == 0)
        {
            return;
        }

        _currentReaderArticle = parsed;
        ViewModel.IsReaderModeOpen = true;
        await RenderCurrentReaderArticleAsync();
    }

    private async Task RenderCurrentReaderArticleAsync()
    {
        if (_currentReaderArticle is null || _isClosed || !ViewModel.IsReaderModeOpen) return;

        await _readerInitLock.WaitAsync();
        try
        {
            if (_isClosed || !ViewModel.IsReaderModeOpen || _currentReaderArticle is null)
            {
                return;
            }

            if (_readerWebView is null)
            {
                var reader = new WebView2
                {
                    DefaultBackgroundColor = ColorHelper.FromArgb(255, 18, 20, 24)
                };
                ReaderWebViewSlot.Children.Add(reader);
                try
                {
                    var env = await _environmentService.GetOrCreateEnvironmentAsync();
                    if (_isClosed || !ViewModel.IsReaderModeOpen)
                    {
                        ReaderWebViewSlot.Children.Remove(reader);
                        reader.Close();
                        return;
                    }
                    await reader.EnsureCoreWebView2Async(env);
                    if (_isClosed || !ViewModel.IsReaderModeOpen)
                    {
                        ReaderWebViewSlot.Children.Remove(reader);
                        reader.Close();
                        return;
                    }
                    reader.CoreWebView2.Settings.IsScriptEnabled = false;
                    _readerWebView = reader;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Reader Mode WebView2 initialization failed");
                    ReaderWebViewSlot.Children.Remove(reader);
                    try { reader.Close(); } catch { }
                    ViewModel.IsReaderModeOpen = false;
                    return;
                }
            }

            var html = ReaderHtmlBuilder.BuildReaderHtml(
                _currentReaderArticle,
                ViewModel.ReaderFontSize,
                ViewModel.IsReaderDarkTheme);
            _readerWebView?.NavigateToString(html);
        }
        finally
        {
            _readerInitLock.Release();
        }
    }

    private void CloseReaderWebView()
    {
        if (_readerWebView is not null)
        {
            ReaderWebViewSlot.Children.Remove(_readerWebView);
            try { _readerWebView.Close(); } catch { }
            _readerWebView = null;
        }
        _currentReaderArticle = null;
    }

    private void DisposeTabHost(Guid tabId)
    {
        _lastAppliedZoomOrigins.Remove(tabId);
        _tabActiveDownloadCounts.Remove(tabId);
        _deferredCloseAfterDownloadTabs.Remove(tabId);
        _pendingDownloadTabOpeners.Remove(tabId);
        _blankNewWindowTabs.Remove(tabId);

        if (_tabHosts.Remove(tabId, out var host))
        {
            if (host.Control is { } ctrl)
            {
                WebViewContainer.Children.Remove(ctrl);
            }
            host.Dispose();
            _lifecycleCoordinator.SyncTimerState();
            ProcessMemoryProfiler.ScheduleGentleHostTrim();
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange && sender.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State == OverlappedPresenterState.Minimized)
            {
                foreach (var (id, host) in _tabHosts)
                {
                    SyncHostMemoryModeForVisibility(id, host, isVisible: false);
                }
                ProcessMemoryProfiler.ScheduleGentleHostTrim();
            }
            else
            {
                var visibleIds = GetVisibleTabIds();
                foreach (var vid in visibleIds)
                {
                    if (_tabHosts.TryGetValue(vid, out var host) && host.Control?.Visibility == Visibility.Visible)
                    {
                        host.SetLowMemoryMode(false);
                    }
                }
            }
        }

        if (!_persistWindowPlacement || _isClosed) return;
        if (!args.DidPositionChange && !args.DidSizeChange && !args.DidPresenterChange) return;
        if (ViewModel.IsFullScreen) return;
        if (sender.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) return;

        _placementDebouncer.Schedule(() =>
        {
            SaveCurrentWindowPlacement();
            return Task.CompletedTask;
        });
    }

    private void SaveCurrentWindowPlacement()
    {
        if (!_persistWindowPlacement || AppWindow is null || ViewModel.IsFullScreen) return;
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized)
        {
            return;
        }

        try
        {
            bool isMax = AppWindow.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Maximized;
            if (isMax)
            {
                var existing = _settingsStore.LoadWindowPlacement();
                if (existing is { Width: > 0, Height: > 0 })
                {
                    _settingsStore.SaveWindowPlacement(existing with { IsMaximized = true });
                    return;
                }
            }

            var pos = AppWindow.Position;
            var size = AppWindow.Size;
            if (size.Width > 0 && size.Height > 0)
            {
                _settingsStore.SaveWindowPlacement(new WindowPlacementState(pos.X, pos.Y, size.Width, size.Height, isMax));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed persisting window placement");
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_confirmedClose && !_isCloseConfirmationPending)
        {
            string? confirmTitle = null;
            string? confirmBody = null;
            string? confirmAction = null;

            if (_settings.ConfirmCloseMultipleTabs && ViewModel.TabManager.Tabs.Count > 1)
            {
                confirmTitle = $"Close {ViewModel.TabManager.Tabs.Count} tabs?";
                confirmBody = "This window currently has multiple open tabs.";
                confirmAction = "Close Window";
            }
            else if (!_sessionContext.IsPrivateWindow && _openWindowCountProvider() <= 1 && _downloadManager.HasActiveDownloads(privateOnly: false))
            {
                confirmTitle = "Downloads in progress";
                confirmBody = "One or more downloads are still running. Closing Mew will cancel them.";
                confirmAction = "Exit Mew";
            }
            else if (_sessionContext.IsPrivateWindow && _downloadManager.HasActiveDownloads(privateOnly: true))
            {
                confirmTitle = "Private downloads in progress";
                confirmBody = "Closing this Private window will cancel active private downloads.";
                confirmAction = "Close Private Window";
            }

            if (confirmTitle is not null)
            {
                args.Cancel = true;
                _isCloseConfirmationPending = true;
                var dialog = new ContentDialog
                {
                    Title = confirmTitle,
                    Content = confirmBody,
                    PrimaryButtonText = confirmAction,
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close
                };
                var res = await ShowModalDialogAsync(dialog);
                _isCloseConfirmationPending = false;
                if (res == ContentDialogResult.Primary)
                {
                    _confirmedClose = true;
                    Close();
                }
                return;
            }
        }

        if (!_sessionContext.IsPrivateWindow || _privateCleanupCompleted)
        {
            return;
        }

        args.Cancel = true;
        _privateCleanupCompleted = true;
        _isClosed = true;
        _downloadManager.CancelInProgressDownloads(privateOnly: true);

        try
        {
            var anyCore = _tabHosts.Values.Select(h => h.Core).FirstOrDefault(c => c is not null);
            await Task.WhenAny(_privacyService.DisposePrivateProfileAsync(anyCore), Task.Delay(1500));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error during private window cleanup on closing");
        }
        finally
        {
            Close();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _placementDebouncer.Dispose();
        SaveCurrentWindowPlacement();
        _placementHelper.Dispose();

        if (AppWindow is { } appWin)
        {
            appWin.Changed -= OnAppWindowChanged;
            appWin.Closing -= OnAppWindowClosing;
        }

        ViewModel.PropertyChanged -= OnViewModelOverlayPropertyChanged;
        _downloadManager.DownloadCompleted -= OnDownloadCompleted;
        if (!_sessionContext.IsPrivateWindow && _openWindowCountProvider() <= 1)
        {
            _downloadManager.CancelInProgressDownloads(privateOnly: false);
        }
        ViewModel.Sidebar.Dispose();
        _sessionContext.SessionPersistence?.SaveNow();
        _sessionContext.SessionPersistence?.Dispose();
        _lifecycleCoordinator.Dispose();
        CloseReaderWebView();

        foreach (var popup in _childPopups.ToList())
        {
            try { popup.Close(); } catch { }
        }
        _childPopups.Clear();

        if (_settingsWindow is { } settingsWin)
        {
            _settingsWindow = null;
            try { settingsWin.Close(); } catch { }
        }

        if (_sessionContext.IsPrivateWindow)
        {
            _privacyService.ClearPrivatePermissions($"Private_{_sessionContext.WindowId:N}");
            _privateSessionAllowedPopupOrigins.Clear();
        }

        _lastCompletedDownload = null;
        _currentReaderArticle = null;
        _preOverlayFocus = null;
        _lastBlockedPopupUri = null;
        _lastBlockedPopupOrigin = null;

        foreach (var host in _tabHosts.Values)
        {
            host.Dispose();
        }
        _tabHosts.Clear();
        _lastAppliedZoomOrigins.Clear();
        _tabActiveDownloadCounts.Clear();
        _deferredCloseAfterDownloadTabs.Clear();
        _pendingDownloadTabOpeners.Clear();
        _blankNewWindowTabs.Clear();
    }

    private IReadOnlySet<Guid> GetVisibleTabIds()
    {
        var set = new HashSet<Guid>();
        if (ViewModel.TabManager.ActiveTab is { } active)
        {
            set.Add(active.Id);
        }
        if (ViewModel.SplitView.IsEnabled)
        {
            if (ViewModel.SplitView.PrimaryTabId is { } p) set.Add(p);
            if (ViewModel.SplitView.SecondaryTabId is { } s) set.Add(s);
        }
        return set;
    }

    public Task<ContentDialogResult> ShowModalDialogAsync(ContentDialog dialog)
        => ShowModalDialogCoreAsync(dialog, waitIfBusy: false);

    public Task<ContentDialogResult> ShowModalDialogQueuedAsync(ContentDialog dialog)
        => ShowModalDialogCoreAsync(dialog, waitIfBusy: true);

    private async Task<ContentDialogResult> ShowModalDialogCoreAsync(ContentDialog dialog, bool waitIfBusy)
    {
        if (_isClosed || Content?.XamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        if (waitIfBusy)
        {
            await _dialogGate.WaitAsync();
            if (_isClosed || Content?.XamlRoot is null)
            {
                _dialogGate.Release();
                return ContentDialogResult.None;
            }
        }
        else if (!await _dialogGate.WaitAsync(0))
        {
            return ContentDialogResult.None;
        }

        var prevFocus = FocusManager.GetFocusedElement(Content.XamlRoot) as Control;
        ViewModel.IsSuggestionsOpen = false;
        if (ViewModel.IsCommandPaletteOpen)
        {
            ViewModel.CloseCommandPaletteCommand.Execute(null);
        }

        _activeModalDialogCount++;
        try
        {
            dialog.XamlRoot = Content.XamlRoot;
            dialog.RequestedTheme = RootGrid.RequestedTheme;
            double maxW = Math.Max(320, Content.XamlRoot.Size.Width - 36);
            dialog.MaxWidth = Math.Min(dialog.MaxWidth > 0 && !double.IsInfinity(dialog.MaxWidth) ? dialog.MaxWidth : 600, maxW);
            return await dialog.ShowAsync();
        }
        finally
        {
            _activeModalDialogCount--;
            _dialogGate.Release();
            if (!_isClosed)
            {
                if (prevFocus is not null && prevFocus.IsLoaded)
                {
                    prevFocus.Focus(FocusState.Programmatic);
                }
                else
                {
                    RestoreFocusToActiveTabContent();
                }
            }
        }
    }

    private async Task ShowPerformanceDialogAsync()
    {
        var dialog = new PerformanceDialog(_memoryProfiler, _lifecycleCoordinator, () => _tabHosts.Count);
        await ShowModalDialogAsync(dialog);
    }

    private void OnDownloadCompleted(DownloadItemViewModel item)
    {
        if (_isClosed || (item.IsPrivate && !_sessionContext.IsPrivateWindow))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            _lastCompletedDownload = item;
            if (_settings.ShowDownloadNotifications)
            {
                ViewModel.DownloadToastMessage = $"{item.FileName} saved cleanly.";
                ViewModel.IsDownloadToastOpen = true;
            }
        });
    }

    private async Task OpenActiveTabSourceAsync()
    {
        var tab = ViewModel.FocusedTargetTab;
        if (tab is null || tab.IsBlankStartPage) return;

        var rawUrl = _tabHosts.TryGetValue(tab.Id, out var host) && !string.IsNullOrWhiteSpace(host.CurrentUrl)
            ? host.CurrentUrl
            : tab.Url;
        if (string.IsNullOrWhiteSpace(rawUrl) || rawUrl.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "file")
        {
            var srcUrl = "view-source:" + uri.AbsoluteUri;
            var srcTab = ViewModel.TabManager.CreateTab(
                url: srcUrl,
                title: $"Source · {uri.Host}",
                activate: false,
                spaceId: tab.SpaceId,
                isPrivate: _sessionContext.IsPrivateWindow);
            var navTask = NavigateTabAsync(srcTab.Id, srcUrl);
            ViewModel.TabManager.SelectTab(srcTab.Id);
            await navTask;
        }
    }

    private async void BookmarkBarItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url } && !string.IsNullOrWhiteSpace(url))
        {
            await ViewModel.SubmitAddressAsync(url);
        }
    }

    private async void BackgroundLink_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url } && !string.IsNullOrWhiteSpace(url))
        {
            var pt = e.GetCurrentPoint(null);
            if (pt.Properties.IsMiddleButtonPressed)
            {
                e.Handled = true;
                var bgTab = ViewModel.TabManager.CreateTab(
                    url: url,
                    title: url,
                    activate: false,
                    isPrivate: _sessionContext.IsPrivateWindow);
                await NavigateTabAsync(bgTab.Id, url);
            }
        }
    }

    private double ResolveDesiredZoomForUrl(string? url, bool isPrivate)
        => SiteZoomStore.ResolveDesiredZoomForTab(url, isPrivate, _siteZoomStore, _settings.DefaultZoomFactor);

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems) ||
            e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (_isClosed) return;
        try
        {
            if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var item in items)
                {
                    if (item is Windows.Storage.StorageFile file)
                    {
                        var ext = Path.GetExtension(file.Path).ToLowerInvariant();
                        if (ext is ".html" or ".htm" or ".pdf" or ".svg" or ".txt" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".xml" or ".json")
                        {
                            var fileUri = new Uri(file.Path).AbsoluteUri;
                            var created = ViewModel.TabManager.CreateTab(
                                url: fileUri,
                                title: file.Name,
                                activate: true,
                                isPrivate: _sessionContext.IsPrivateWindow);
                            await NavigateTabAsync(created.Id, fileUri);
                        }
                    }
                }
                return;
            }

            if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink))
            {
                var link = await e.DataView.GetWebLinkAsync();
                if (link.Scheme is "http" or "https")
                {
                    var created = ViewModel.TabManager.CreateTab(
                        url: link.AbsoluteUri,
                        title: link.Host,
                        activate: true,
                        isPrivate: _sessionContext.IsPrivateWindow);
                    await NavigateTabAsync(created.Id, link.AbsoluteUri);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Drop open failed");
        }
    }

    private async Task ShowLibraryDialogAsync(string section)
    {
        var dialog = new LibraryDialog(
            _bookmarkStore,
            _historyStore,
            _downloadManager,
            async url =>
            {
                var created = ViewModel.TabManager.CreateTab(url: url, title: url, activate: true, isPrivate: _sessionContext.IsPrivateWindow);
                await NavigateTabAsync(created.Id, url);
            },
            section,
            _sessionContext.IsPrivateWindow,
            retryDownloadCallback: async url =>
            {
                var activeId = ViewModel.TabManager.ActiveTab?.Id ?? Guid.Empty;
                var dlTab = ViewModel.TabManager.CreateTab(url: url, title: url, activate: false, isPrivate: _sessionContext.IsPrivateWindow);
                _blankNewWindowTabs.Add(dlTab.Id);
                if (activeId != Guid.Empty)
                {
                    _pendingDownloadTabOpeners[dlTab.Id] = activeId;
                }
                await NavigateTabAsync(dlTab.Id, url);
            },
            onBookmarksChangedCallback: () =>
            {
                ViewModel.RefreshBookmarksBar();
            },
            ownerHwnd: WinRT.Interop.WindowNative.GetWindowHandle(this));
        await ShowModalDialogAsync(dialog);
        ViewModel.RefreshBookmarksBar();
    }

    private async Task ShowPrivacyDialogAsync(bool focusClearData = false)
    {
        var tab = ViewModel.FocusedTargetTab;
        WebView2TabHost? host = null;
        if (tab is not null)
        {
            _tabHosts.TryGetValue(tab.Id, out host);
        }

        var dialog = new PrivacyDialog(
            _settings,
            _settingsStore,
            _filterEngine,
            _filterUpdater,
            _adBlockStore,
            _permissionStore,
            _privacyService,
            host?.Core,
            tab?.Url,
            host?.BlockedRequestCount ?? 0,
            focusClearData);
        await ShowModalDialogAsync(dialog);
        ViewModel.RefreshSiteShieldState(tab, host);
    }

    public void ApplyExternalSettingsUpdate()
    {
        if (_isClosed) return;
        ApplyTheme(_settings.Theme);
        _settingsWindow?.ApplyTheme(_settings.Theme);
        MotionSystem.ForceReducedMotion = _settings.ReducedAnimationsOverride;
        ViewModel.TabManager.OpenNewTabsAtEnd = _settings.OpenNewTabsAtEnd;
        ViewModel.RefreshToolbarPreferences();
        if (ViewModel.ShowBookmarksBar) ViewModel.RefreshBookmarksBar();
        ViewModel.Sidebar.ApplySettings();
        ViewModel.RefreshQuickPins();
        ViewModel.ReaderFontSize = _settings.ReaderFontSize;
        ViewModel.IsReaderDarkTheme = _settings.ReaderDarkBackground;
        if (ViewModel.IsReaderModeOpen)
        {
            _ = RenderCurrentReaderArticleAsync();
        }
        _lifecycleCoordinator.SyncTimerState();
        ViewModel.RefreshShortcutHints();
        DispatcherQueue.TryEnqueue(UpdateTitleBarPassthroughRegions);
        SiteZoomStore.PropagateDefaultZoomToTabs(
            ViewModel.TabManager.Tabs,
            _sessionContext.IsPrivateWindow,
            _siteZoomStore,
            _settings.DefaultZoomFactor,
            id => _tabHosts.ContainsKey(id),
            (tab, desiredZoom) =>
            {
                if (_tabHosts.TryGetValue(tab.Id, out var host))
                {
                    if (tab.LifecycleState == TabLifecycleState.Suspended || host.IsSuspended)
                    {
                        host.InitializeDefaultZoomFactor(desiredZoom);
                        tab.ZoomFactor = desiredZoom;
                    }
                    else if (Math.Abs(host.ZoomFactor - desiredZoom) > 0.01)
                    {
                        _ = host.SetZoomFactorAsync(desiredZoom);
                        tab.ZoomFactor = desiredZoom;
                    }
                }
            });
        var focusedTab = ViewModel.FocusedTargetTab;
        var focusedHost = focusedTab is not null && _tabHosts.TryGetValue(focusedTab.Id, out var fh) ? fh : null;
        ViewModel.RefreshSiteShieldState(focusedTab, focusedHost);
        foreach (var popup in _childPopups.ToList())
        {
            popup.ApplyExternalSettingsUpdate();
        }
    }

    public async Task<string> ShowSafeModeRecoveryPromptAsync(int crashStreak)
    {
        if (_isClosed || Content?.XamlRoot is null) return "normal";

        var dialog = new ContentDialog
        {
            Title = "Mew Startup Recovery",
            Content = $"Mew closed unexpectedly during startup {crashStreak} times in a row.\n\nChoose how to proceed without losing your bookmarks or history:",
            PrimaryButtonText = "Safe Mode (Start Clean)",
            SecondaryButtonText = "Reset Session Tabs",
            CloseButtonText = "Restore Session",
            DefaultButton = ContentDialogButton.Primary
        };

        var result = await ShowModalDialogAsync(dialog);
        return result switch
        {
            ContentDialogResult.Primary => "safe",
            ContentDialogResult.Secondary => "reset-session",
            _ => "normal"
        };
    }

    private async Task<CoreWebView2Profile?> GetOrEnsureNormalProfileForExtensionsAsync()
    {
        if (_sessionContext.IsPrivateWindow)
        {
            return null;
        }

        foreach (var host in _tabHosts.Values)
        {
            if (host.Core?.Profile is { } existingProfile)
            {
                return existingProfile;
            }
        }

        var tab = ViewModel.TabManager.Tabs.FirstOrDefault(t => !t.IsPrivate);
        if (tab is null) return null;
        var createdHost = GetOrCreateTabHost(tab);
        await createdHost.EnsureInitializedAsync();
        return createdHost.Core?.Profile;
    }

    internal SettingsWindow CreateSettingsWindowForVerification(string initialSection = "general")
        => new(
            _settings,
            _settingsStore,
            () =>
            {
                if (_sessionContext.Coordinator?.BroadcastSettingsChanged is { } broadcast)
                    broadcast();
                else
                    ApplyExternalSettingsUpdate();
            },
            _sessionContext.Coordinator?.BackupDatabaseBeforeUpdate,
            _sessionContext.Coordinator?.RequestGracefulShutdownForUpdate,
            null,
            GetOrEnsureNormalProfileForExtensionsAsync,
            () => { _ = ShowPrivacyDialogAsync(focusClearData: false); },
            initialSection,
            _sessionContext.IsPrivateWindow);

    private Task ShowSettingsDialogAsync(string initialSection = "general")
    {
        if (_isClosed) return Task.CompletedTask;

        if (_settingsWindow is not null)
        {
            _settingsWindow.SelectSection(initialSection, animate: true);
            _settingsWindow.Activate();
            return Task.CompletedTask;
        }

        var win = CreateSettingsWindowForVerification(initialSection);
        _settingsWindow = win;
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, win))
            {
                _settingsWindow = null;
            }
        };
        win.Activate();
        return Task.CompletedTask;
    }

    private async Task PromptExternalUriAsync(string externalUri)
    {
        if (_isClosed || Content?.XamlRoot is null || !Uri.TryCreate(externalUri, UriKind.Absolute, out var uri)) return;
        if (SecurityNavigationPolicy.IsBlockedExternalScheme(uri.Scheme))
        {
            _logger.LogWarning("Blocked potentially unsafe external scheme launch attempt: {Scheme}", uri.Scheme);
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "Open external link?",
            Content = $"Allow this site to open \"{uri.Scheme}:\" link?\n{externalUri}",
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await ShowModalDialogQueuedAsync(dialog) == ContentDialogResult.Primary)
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private void UpdateTitleBarPassthroughRegions()
    {
        if (AppWindow is null || Content?.XamlRoot is null) return;
        try
        {
            var scale = Content.XamlRoot.RasterizationScale;
            var titleBar = AppWindow.TitleBar;
            if (titleBar.RightInset > 0)
            {
                RightCaptionInsetColumn.Width = new GridLength(titleBar.RightInset / scale);
            }

            var rects = new List<RectInt32>();
            AddElementRect(NavButtonsPanel, scale, rects);
            AddElementRect(AddressBarBorder, scale, rects);
            AddElementRect(RightToolbarPanel, scale, rects);

            var nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed updating title bar passthrough regions");
        }
    }

    private static void AddElementRect(FrameworkElement element, double scale, List<RectInt32> rects)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return;
        GeneralTransform transform = element.TransformToVisual(null);
        Rect bounds = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        rects.Add(new RectInt32(
            (int)Math.Floor(bounds.X * scale),
            (int)Math.Floor(bounds.Y * scale),
            (int)Math.Ceiling(bounds.Width * scale),
            (int)Math.Ceiling(bounds.Height * scale)));
    }

    private void PositionSuggestionsOverlay()
    {
        if (AddressBarBorder is null || ContentOverlayGrid is null || SuggestionsOverlay is null) return;
        if (AddressBarBorder.ActualWidth <= 0 || ContentOverlayGrid.ActualWidth <= 0) return;
        try
        {
            var pt = AddressBarBorder.TransformToVisual(ContentOverlayGrid).TransformPoint(new Point(0, 0));
            double availableW = Math.Max(260, ContentOverlayGrid.ActualWidth - 16);
            double desiredW = Math.Clamp(AddressBarBorder.ActualWidth, 260, availableW);
            double left = Math.Clamp(pt.X, 8, Math.Max(8, ContentOverlayGrid.ActualWidth - desiredW - 8));
            SuggestionsOverlay.Width = desiredW;
            SuggestionsOverlay.Margin = new Thickness(left, 4, 8, 0);
        }
        catch
        {
        }
    }

    private void StartPageOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep &&
            !IsDescendantOfButtonOrEditable(dep))
        {
            StartSearchBox.Focus(FocusState.Programmatic);
        }
    }

    private static bool IsDescendantOfButtonOrEditable(DependencyObject? dep)
    {
        while (dep is not null)
        {
            if (dep is Button or TextBox or GridViewItem)
            {
                return true;
            }
            dep = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }

    private void DismissSuggestionsAndRestoreAddress()
    {
        ViewModel.IsSuggestionsOpen = false;
        _isAddressBoxFocused = false;
        UpdateAddressBarVisualState();
        if (ViewModel.FocusedTargetTab is { } tab)
        {
            _tabHosts.TryGetValue(tab.Id, out var host);
            ViewModel.SyncFromActiveTab(tab, host, isAddressBarFocused: false);
        }
        RestoreFocusToActiveTabContent();
    }

    private async void AddressBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down && ViewModel.IsSuggestionsOpen && ViewModel.Suggestions.Count > 0)
        {
            e.Handled = true;
            SuggestionsList.SelectedIndex = Math.Min(ViewModel.Suggestions.Count - 1, SuggestionsList.SelectedIndex + 1);
            SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
            return;
        }
        if (e.Key == VirtualKey.Up && ViewModel.IsSuggestionsOpen && ViewModel.Suggestions.Count > 0)
        {
            e.Handled = true;
            SuggestionsList.SelectedIndex = Math.Max(0, SuggestionsList.SelectedIndex - 1);
            SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            _isAddressBoxFocused = false;
            UpdateAddressBarVisualState();
            if (ViewModel.IsSuggestionsOpen && SuggestionsList.SelectedItem is OmniboxSuggestion selected)
            {
                await ViewModel.ActivateSuggestionAsync(selected);
            }
            else
            {
                await ViewModel.SubmitAddressAsync();
            }

            RestoreFocusToActiveTabContent();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            DismissSuggestionsAndRestoreAddress();
        }
    }

    private void AddressBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isAddressBoxFocused)
        {
            ViewModel.UpdateSuggestions(AddressBox.Text);
            SuggestionsList.SelectedIndex = -1;
        }
    }

    private void AddressBarBorder_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isAddressBoxPointerOver = true;
        UpdateAddressBarVisualState();
    }

    private void AddressBarBorder_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isAddressBoxPointerOver = false;
        UpdateAddressBarVisualState();
    }

    private void AddressBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _isAddressBoxFocused = true;
        if (!AddressBox.Text.StartsWith("? ", StringComparison.Ordinal))
        {
            AddressBox.SelectAll();
        }
        UpdateAddressBarVisualState();
    }

    private void AddressBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _isAddressBoxFocused = false;
        UpdateAddressBarVisualState();

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed || _isAddressBoxFocused || Content?.XamlRoot is null) return;
            var focused = FocusManager.GetFocusedElement(Content.XamlRoot) as DependencyObject;
            if (IsDescendantOf(focused, SuggestionsOverlay))
            {
                return;
            }
            ViewModel.IsSuggestionsOpen = false;
        });
    }

    private void UpdateAddressBarVisualState()
    {
        if (AddressBarBorder is null) return;
        string bgKey = _isAddressBoxFocused
            ? "AddressBarFocusBrush"
            : _isAddressBoxPointerOver ? "AddressBarHoverBrush" : "AddressBarBackgroundBrush";
        string borderKey = _isAddressBoxFocused ? "FocusBorderBrush" : "HairlineBorderBrush";

        if (TryGetThemeResource(bgKey, out var bgObj) && bgObj is Brush bg)
        {
            AddressBarBorder.Background = bg;
        }
        if (TryGetThemeResource(borderKey, out var borderObj) && borderObj is Brush brd)
        {
            AddressBarBorder.BorderBrush = brd;
        }
    }

    private bool TryGetThemeResource(string key, out object? value)
    {
        if (RootGrid.Resources.TryGetValue(key, out value)) return true;
        if (Application.Current.Resources.TryGetValue(key, out value)) return true;
        value = null;
        return false;
    }

    private static bool IsDescendantOf(DependencyObject? candidate, DependencyObject ancestor)
    {
        var current = candidate;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private async void SuggestionsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OmniboxSuggestion suggestion)
        {
            _isAddressBoxFocused = false;
            UpdateAddressBarVisualState();
            await ViewModel.ActivateSuggestionAsync(suggestion);
            RestoreFocusToActiveTabContent();
        }
    }

    private async void StartSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            var query = StartSearchBox.Text;
            StartSearchBox.Text = string.Empty;
            await ViewModel.SubmitAddressAsync(query);
        }
    }

    private void FindTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter || e.Key == VirtualKey.F3)
        {
            e.Handled = true;
            bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (shift)
                ViewModel.FindPreviousCommand.Execute(null);
            else
                ViewModel.FindNextCommand.Execute(null);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CloseFindBarCommand.Execute(null);
        }
    }

    private void BrowserMenuFlyout_Opening(object sender, object e)
    {
        ViewModel.IsSuggestionsOpen = false;
        ViewModel.RefreshShortcutHints();
    }

    private void MenuCloseTab_Click(object sender, RoutedEventArgs e)
        => _ = HandleCtrlWCloseAsync();

    private void MenuStartPage_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.FocusedTargetTab is { } tab)
        {
            DisposeTabHost(tab.Id);
            tab.Url = string.Empty;
            tab.Title = "New Tab";
            tab.LastErrorText = null;
            tab.CanGoBack = false;
            tab.CanGoForward = false;
            tab.LifecycleState = TabLifecycleState.Unloaded;
            ViewModel.ClearError();
            ViewModel.Sidebar.RefreshFromManager();
            SyncActiveTabDisplay();
        }
    }

    private async void AddQuickPinBtn_Click(object sender, RoutedEventArgs e)
    {
        await PromptQuickPinDialogAsync(existing: null);
    }

    private async void QuickPinsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QuickPinItemViewModel pin && !string.IsNullOrWhiteSpace(pin.Url))
        {
            await ViewModel.SubmitAddressAsync(pin.Url);
        }
    }

    private void QuickPin_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: QuickPinItemViewModel pin } &&
            e.GetCurrentPoint(null).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed)
        {
            e.Handled = true;
            var created = ViewModel.TabManager.CreateTab(
                url: pin.Url,
                title: pin.Title,
                activate: true,
                isPrivate: _sessionContext.IsPrivateWindow);
            _ = NavigateTabAsync(created.Id, pin.Url);
        }
    }

    private void QuickPin_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: QuickPinItemViewModel pin } fe) return;
        e.Handled = true;

        int index = ViewModel.QuickPins.IndexOf(pin);
        var flyout = new MenuFlyout();

        var openNewTab = new MenuFlyoutItem { Text = "Open in New Tab", Icon = new FontIcon { Glyph = "\uE8A7" } };
        openNewTab.Click += (_, _) =>
        {
            var created = ViewModel.TabManager.CreateTab(url: pin.Url, title: pin.Title, activate: true, isPrivate: _sessionContext.IsPrivateWindow);
            _ = NavigateTabAsync(created.Id, pin.Url);
        };
        flyout.Items.Add(openNewTab);

        var editItem = new MenuFlyoutItem { Text = "Edit Shortcut...", Icon = new FontIcon { Glyph = "\uE70F" } };
        editItem.Click += async (_, _) => await PromptQuickPinDialogAsync(pin);
        flyout.Items.Add(editItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        if (index > 0)
        {
            var moveLeft = new MenuFlyoutItem { Text = "Move Left", Icon = new FontIcon { Glyph = "\uE72B" } };
            moveLeft.Click += (_, _) => ViewModel.MoveQuickPin(pin.Id, -1);
            flyout.Items.Add(moveLeft);
        }
        if (index >= 0 && index < ViewModel.QuickPins.Count - 1)
        {
            var moveRight = new MenuFlyoutItem { Text = "Move Right", Icon = new FontIcon { Glyph = "\uE72A" } };
            moveRight.Click += (_, _) => ViewModel.MoveQuickPin(pin.Id, 1);
            flyout.Items.Add(moveRight);
        }

        var removeItem = new MenuFlyoutItem { Text = "Remove", Icon = new FontIcon { Glyph = "\uE74D" } };
        removeItem.Click += (_, _) => ViewModel.RemoveQuickPin(pin.Id);
        flyout.Items.Add(removeItem);

        flyout.ShowAt(fe, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(fe) });
    }

    private async Task PromptQuickPinDialogAsync(QuickPinItemViewModel? existing)
    {
        var titleBox = new TextBox
        {
            Header = "Name",
            PlaceholderText = "e.g. GitHub",
            Text = existing?.Title ?? string.Empty
        };
        var urlBox = new TextBox
        {
            Header = "URL",
            PlaceholderText = "https://example.com",
            Text = existing?.Url ?? string.Empty
        };
        var errorText = new TextBlock
        {
            Foreground = new SolidColorBrush(ColorHelper.FromArgb(255, 224, 96, 96)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 320 };
        panel.Children.Add(titleBox);
        panel.Children.Add(urlBox);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = existing is null ? "Add Shortcut" : "Edit Shortcut",
            Content = panel,
            PrimaryButtonText = existing is null ? "Add" : "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            string? err;
            bool ok = existing is null
                ? ViewModel.TryAddQuickPin(titleBox.Text, urlBox.Text, out err)
                : ViewModel.TryEditQuickPin(existing.Id, titleBox.Text, urlBox.Text, out err);
            if (!ok)
            {
                args.Cancel = true;
                errorText.Text = err ?? "Invalid shortcut.";
                errorText.Visibility = Visibility.Visible;
            }
        };

        await ShowModalDialogAsync(dialog);
    }

    private void Toolbar_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src &&
            (IsDescendantOf(src, AddressBarBorder) || src is TextBox))
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();

        void AddToolbarToggle(string label, Func<bool> getter, Action<bool> setter)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = label,
                IsChecked = getter()
            };
            item.Click += async (_, _) =>
            {
                setter(item.IsChecked);
                await _settingsStore.SaveAsync(_settings);
                if (_sessionContext.Coordinator?.BroadcastSettingsChanged is { } broadcast)
                    broadcast();
                else
                    ApplyExternalSettingsUpdate();
            };
            flyout.Items.Add(item);
        }

        AddToolbarToggle("Show Home button", () => _settings.ShowHomeButtonOnToolbar, v => _settings.ShowHomeButtonOnToolbar = v);
        AddToolbarToggle("Show Sidebar button", () => _settings.ShowSidebarButtonOnToolbar, v => _settings.ShowSidebarButtonOnToolbar = v);
        AddToolbarToggle("Show Bookmarks button", () => _settings.ShowBookmarksButtonOnToolbar, v => _settings.ShowBookmarksButtonOnToolbar = v);
        AddToolbarToggle("Show History button", () => _settings.ShowHistoryButtonOnToolbar, v => _settings.ShowHistoryButtonOnToolbar = v);
        AddToolbarToggle("Show Downloads button", () => _settings.ShowDownloadsButtonOnToolbar, v => _settings.ShowDownloadsButtonOnToolbar = v);
        AddToolbarToggle("Show Split View button", () => _settings.ShowSplitViewButtonOnToolbar, v => _settings.ShowSplitViewButtonOnToolbar = v);
        AddToolbarToggle("Show Bookmarks bar", () => _settings.ShowBookmarksBar, v => _settings.ShowBookmarksBar = v);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var customiseItem = new MenuFlyoutItem { Text = "Customise Toolbar...", Icon = new FontIcon { Glyph = "\uE713" } };
        customiseItem.Click += async (_, _) => await ShowSettingsDialogAsync("appearance");
        flyout.Items.Add(customiseItem);

        var restoreItem = new MenuFlyoutItem { Text = "Restore Default Toolbar", Icon = new FontIcon { Glyph = "\uE777" } };
        restoreItem.Click += async (_, _) =>
        {
            _settings.RestoreDefaultToolbar();
            await _settingsStore.SaveAsync(_settings);
            if (_sessionContext.Coordinator?.BroadcastSettingsChanged is { } broadcast)
                broadcast();
            else
                ApplyExternalSettingsUpdate();
        };
        flyout.Items.Add(restoreItem);

        flyout.ShowAt(TitleBarGrid, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(TitleBarGrid) });
    }

    private void SiteShieldFlyout_Opening(object sender, object e)
    {
        ViewModel.IsSuggestionsOpen = false;
        var tab = ViewModel.FocusedTargetTab;
        WebView2TabHost? host = null;
        if (tab is not null)
        {
            _tabHosts.TryGetValue(tab.Id, out host);
        }
        ViewModel.RefreshSiteShieldState(tab, host);
    }

    private void SiteShieldMorePrivacy_Click(object sender, RoutedEventArgs e)
    {
        SiteShieldFlyout.Hide();
        ViewModel.OpenPrivacyDialogCommand.Execute(null);
    }

    private void CommandPaletteBackdrop_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Equals(e.OriginalSource, CommandPaletteOverlay))
        {
            ViewModel.CloseCommandPaletteCommand.Execute(null);
        }
    }

    private void CommandPaletteOverlay_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CloseCommandPaletteCommand.Execute(null);
        }
    }

    private void CommandPaletteInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CloseCommandPaletteCommand.Execute(null);
            return;
        }

        if (e.Key == VirtualKey.Down && ViewModel.PaletteItems.Count > 0)
        {
            e.Handled = true;
            CommandPaletteList.SelectedIndex = Math.Min(ViewModel.PaletteItems.Count - 1, CommandPaletteList.SelectedIndex + 1);
            CommandPaletteList.ScrollIntoView(CommandPaletteList.SelectedItem);
            return;
        }

        if (e.Key == VirtualKey.Up && ViewModel.PaletteItems.Count > 0)
        {
            e.Handled = true;
            CommandPaletteList.SelectedIndex = Math.Max(0, CommandPaletteList.SelectedIndex - 1);
            CommandPaletteList.ScrollIntoView(CommandPaletteList.SelectedItem);
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            var selected = CommandPaletteList.SelectedItem as CommandPaletteEntry
                ?? ViewModel.PaletteItems.FirstOrDefault();
            if (selected is not null)
            {
                ViewModel.ExecutePaletteEntry(selected);
            }
        }
    }

    private void CommandPaletteList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CommandPaletteEntry entry)
        {
            ViewModel.ExecutePaletteEntry(entry);
        }
    }
}
