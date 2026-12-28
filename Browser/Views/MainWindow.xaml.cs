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
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Browser.Views;

public sealed partial class MainWindow : Window
{
    private readonly WindowSessionContext _sessionContext;
    private readonly IWebView2EnvironmentService _environmentService;
    private readonly FaviconCacheService _faviconCache;
    private readonly ProcessMemoryProfiler _memoryProfiler;
    private readonly BrowserSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly HistoryStore _historyStore;
    private readonly BookmarkStore _bookmarkStore;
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
    private readonly Dictionary<Guid, WebView2TabHost> _tabHosts = new();
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private readonly Debouncer _placementDebouncer = new(TimeSpan.FromMilliseconds(600));
    private readonly WindowPlacementHelper _placementHelper;

    private WebView2? _readerWebView;
    private ExtractedArticle? _currentReaderArticle;
    private WeakReference<Control>? _preOverlayFocus;
    private bool _isAddressBoxFocused;
    private bool _isAddressBoxPointerOver;
    private bool _isDraggingSplitter;
    private double _splitterStartPos;
    private double _splitterStartRatio;
    private bool _isClosed;
    private bool _privateCleanupCompleted;
    private bool _dpiHooked;
    private bool _wasMaximizedBeforeFullScreen;
    private int _activeModalDialogCount;

    public MainWindowViewModel ViewModel { get; }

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
        ILoggerFactory loggerFactory)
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
        TitleBarGrid.SizeChanged += (_, _) => UpdateTitleBarPassthroughRegions();
        RootGrid.Loaded += (_, _) =>
        {
            if (!_dpiHooked && Content?.XamlRoot is { } root)
            {
                _dpiHooked = true;
                root.Changed += (_, _) => UpdateTitleBarPassthroughRegions();
            }
            UpdateTitleBarPassthroughRegions();
            RestoreFocusToActiveTabContent();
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
    public IWebView2EnvironmentService EnvironmentService => _environmentService;
    public double WindowRasterizationScale => _placementHelper.CurrentScale;

    public bool SimulateShellCommandForVerification(BrowserShortcutCommand command)
    {
        ExecuteShortcutCommand(command);
        return true;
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
        var elementTheme = mode switch
        {
            AppThemeMode.Light => ElementTheme.Light,
            AppThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        RootGrid.RequestedTheme = elementTheme;
        bool effectiveLight = elementTheme == ElementTheme.Light ||
                              (elementTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Light);

        if (AppWindow is { TitleBar: { } titleBar })
        {
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = effectiveLight
                ? ColorHelper.FromArgb(255, 35, 38, 46)
                : ColorHelper.FromArgb(255, 220, 224, 232);
            titleBar.ButtonHoverBackgroundColor = effectiveLight
                ? ColorHelper.FromArgb(255, 226, 230, 238)
                : ColorHelper.FromArgb(255, 35, 39, 48);
            titleBar.ButtonHoverForegroundColor = effectiveLight ? Colors.Black : Colors.White;
            titleBar.ButtonPressedBackgroundColor = effectiveLight
                ? ColorHelper.FromArgb(255, 210, 215, 226)
                : ColorHelper.FromArgb(255, 42, 47, 58);
        }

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
        ViewModel.BackRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.GoBack(); };
        ViewModel.ForwardRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.GoForward(); };
        ViewModel.ReloadRequested += async id =>
        {
            if (_tabHosts.TryGetValue(id, out var h))
            {
                h.Reload();
            }
            else if (ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == id) is { IsBlankStartPage: false } tab)
            {
                await NavigateTabAsync(tab.Id, tab.Url);
            }
        };
        ViewModel.HardReloadRequested += async id =>
        {
            if (_tabHosts.TryGetValue(id, out var h))
            {
                await h.HardReloadAsync();
            }
            else if (ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == id) is { IsBlankStartPage: false } tab)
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
                UpdateAnimatedOverlay(SuggestionsOverlay, ViewModel.IsSuggestionsOpen, slideOffsetY: -6, MotionSystem.HoverDurationMs);
                break;

            case nameof(MainWindowViewModel.HasError):
                UpdateAnimatedOverlay(ErrorOverlay, ViewModel.HasError, slideOffsetY: 0, MotionSystem.HoverDurationMs);
                break;

            case nameof(MainWindowViewModel.IsReaderModeOpen):
                UpdateAnimatedOverlay(ReaderOverlay, ViewModel.IsReaderModeOpen, slideOffsetY: 0, MotionSystem.OverlayDurationMs);
                if (!ViewModel.IsReaderModeOpen)
                {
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

    private static ShortcutModifiers GetCurrentModifiers()
    {
        var mods = ShortcutModifiers.None;
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            mods |= ShortcutModifiers.Control;
        }
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            mods |= ShortcutModifiers.Shift;
        }
        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            mods |= ShortcutModifiers.Alt;
        }
        return mods;
    }

    private ShortcutFocusContext GetCurrentShortcutFocusContext()
    {
        if (_activeModalDialogCount > 0)
        {
            return ShortcutFocusContext.ModalDialogOpen;
        }

        if (Content?.XamlRoot is { } root)
        {
            if (VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0)
            {
                return ShortcutFocusContext.PopupMenuOpen;
            }

            var focused = FocusManager.GetFocusedElement(root);
            if (ReferenceEquals(focused, FindTextBox))
            {
                return ShortcutFocusContext.FindBarInput;
            }
            if (focused is TextBox or PasswordBox or RichEditBox)
            {
                return ShortcutFocusContext.ShellTextInput;
            }
        }

        return ShortcutFocusContext.WebPage;
    }

    private void ExecuteShortcutCommand(BrowserShortcutCommand command)
    {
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
                if (ViewModel.TabManager.Tabs.Count == 1 &&
                    ViewModel.TabManager.ActiveTab is { IsBlankStartPage: true } &&
                    _openWindowCountProvider() > 1)
                {
                    Close();
                }
                else
                {
                    ViewModel.CloseActiveTabCommand.Execute(null);
                }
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
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or
            VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or
            VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or
            VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        if (_activeModalDialogCount > 0 ||
            (Content?.XamlRoot is { } root && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0))
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            if (ViewModel.IsCommandPaletteOpen)
            {
                e.Handled = true;
                ViewModel.CloseCommandPaletteCommand.Execute(null);
                return;
            }

            if (ViewModel.IsSuggestionsOpen)
            {
                e.Handled = true;
                DismissSuggestionsAndRestoreAddress();
                return;
            }

            if (ViewModel.IsFindBarOpen)
            {
                e.Handled = true;
                ViewModel.CloseFindBarCommand.Execute(null);
                return;
            }

            if (ViewModel.IsReaderModeOpen)
            {
                e.Handled = true;
                ViewModel.IsReaderModeOpen = false;
                return;
            }

            if (ViewModel.IsLoading && ViewModel.FocusedTargetTab is { } tab && _tabHosts.TryGetValue(tab.Id, out var h))
            {
                e.Handled = true;
                h.Stop();
            }
            return;
        }

        var mods = GetCurrentModifiers();
        var context = GetCurrentShortcutFocusContext();
        var cmd = ShortcutRegistry.Resolve((int)e.Key, mods, context, _settings.CommandPaletteShortcut);
        if (cmd != BrowserShortcutCommand.None)
        {
            e.Handled = true;
            ExecuteShortcutCommand(cmd);
        }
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

    private void FocusAddressBar()
    {
        EnsureNotFullScreenForOmnibox();
        AddressBox.Focus(FocusState.Programmatic);
        AddressBox.SelectAll();
    }

    private void FocusSearchBar()
    {
        EnsureNotFullScreenForOmnibox();
        _isAddressBoxFocused = true;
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
            : $"Space_{tab.SpaceId:N}";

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
            () => _settings.CommandPaletteShortcut);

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
        host.NewWindowRequested += (_, uri) => DispatcherQueue.TryEnqueue(async () =>
        {
            var created = ViewModel.TabManager.CreateTab(
                url: uri,
                title: uri,
                activate: true,
                spaceId: tab.SpaceId,
                isPrivate: isPriv);
            await NavigateTabAsync(created.Id, uri);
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
            _downloadManager.HandleDownloadStarting(dlArgs, DispatcherQueue, isPriv);
        };
        host.ExternalProtocolRequested += (_, externalUri) => DispatcherQueue.TryEnqueue(async () =>
        {
            await PromptExternalUriAsync(externalUri);
        });
        host.FindMatchCountChanged += (_, activeIdx, total) => DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.FindStatusText = total == 0 ? "0 / 0" : $"{activeIdx + 1} / {total}";
        });
        host.ShellShortcutPressed += (_, k, mods) => DispatcherQueue.TryEnqueue(() =>
        {
            var context = GetCurrentShortcutFocusContext();
            var cmd = ShortcutRegistry.Resolve((int)k, mods, context, _settings.CommandPaletteShortcut);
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

        var control = host.EnsureControlCreated();
        bool effectiveLight = RootGrid.RequestedTheme == ElementTheme.Light ||
                              (RootGrid.RequestedTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Light);
        host.SetThemeBackground(effectiveLight);
        control.Visibility = Visibility.Collapsed;
        WebViewContainer.Children.Add(control);
        _tabHosts[tab.Id] = host;
        return host;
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

        if (wasLoading && !host.IsLoading && !tab.IsPrivate && !_sessionContext.IsPrivateWindow && string.IsNullOrEmpty(tab.LastErrorText))
        {
            _historyStore.RecordVisit(tab.Url, tab.Title);
            _sessionContext.SessionPersistence?.ScheduleSave();
        }

        ViewModel.Sidebar.RefreshFromManager();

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
            }
            else
            {
                ctrl.Visibility = Visibility.Collapsed;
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
        if (_currentReaderArticle is null) return;

        if (_readerWebView is null)
        {
            _readerWebView = new WebView2
            {
                DefaultBackgroundColor = ColorHelper.FromArgb(255, 18, 20, 24)
            };
            ReaderWebViewSlot.Children.Add(_readerWebView);
            var env = await _environmentService.GetOrCreateEnvironmentAsync();
            await _readerWebView.EnsureCoreWebView2Async(env);
            _readerWebView.CoreWebView2.Settings.IsScriptEnabled = false;
        }

        var html = ReaderHtmlBuilder.BuildReaderHtml(
            _currentReaderArticle,
            ViewModel.ReaderFontSize,
            ViewModel.IsReaderDarkTheme);
        _readerWebView.NavigateToString(html);
    }

    private void DisposeTabHost(Guid tabId)
    {
        if (_tabHosts.Remove(tabId, out var host))
        {
            if (host.Control is { } ctrl)
            {
                WebViewContainer.Children.Remove(ctrl);
            }
            host.Dispose();
            _lifecycleCoordinator.SyncTimerState();
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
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
        if (!_sessionContext.IsPrivateWindow || _privateCleanupCompleted)
        {
            return;
        }

        args.Cancel = true;
        _privateCleanupCompleted = true;
        _isClosed = true;
        _downloadManager.CancelInProgressDownloads();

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
        _sessionContext.SessionPersistence?.SaveNow();
        _sessionContext.SessionPersistence?.Dispose();
        _lifecycleCoordinator.Dispose();
        _readerWebView?.Close();

        foreach (var host in _tabHosts.Values)
        {
            host.Dispose();
        }
        _tabHosts.Clear();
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

    public async Task<ContentDialogResult> ShowModalDialogAsync(ContentDialog dialog)
    {
        if (_isClosed || Content?.XamlRoot is null || !await _dialogGate.WaitAsync(0))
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
            section);
        await ShowModalDialogAsync(dialog);
        ViewModel.RefreshQuickPins();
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
        ViewModel.RefreshQuickPins();
    }

    private async Task ShowSettingsDialogAsync()
    {
        var dialog = new SettingsDialog(_settings);
        if (await ShowModalDialogAsync(dialog) == ContentDialogResult.Primary)
        {
            await _settingsStore.SaveAsync(_settings);
            ApplyTheme(_settings.Theme);
            _lifecycleCoordinator.SyncTimerState();
            ViewModel.RefreshShortcutHints();
        }
    }

    private static readonly HashSet<string> BlockedExternalSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "ms-msdt", "search-ms", "shell", "smb", "jnlp", "hta", "javascript", "vbscript", "data"
    };

    private async Task PromptExternalUriAsync(string externalUri)
    {
        if (_isClosed || Content?.XamlRoot is null || !Uri.TryCreate(externalUri, UriKind.Absolute, out var uri)) return;
        if (BlockedExternalSchemes.Contains(uri.Scheme))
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
        if (await ShowModalDialogAsync(dialog) == ContentDialogResult.Primary)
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

    private void MenuStartPage_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.FocusedTargetTab is { } tab)
        {
            DisposeTabHost(tab.Id);
            tab.Url = string.Empty;
            tab.Title = "New Tab";
            tab.CanGoBack = false;
            tab.CanGoForward = false;
            tab.LifecycleState = TabLifecycleState.Unloaded;
            ViewModel.Sidebar.RefreshFromManager();
            SyncActiveTabDisplay();
        }
    }

    private async void QuickPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url } && !string.IsNullOrWhiteSpace(url))
        {
            await ViewModel.SubmitAddressAsync(url);
        }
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
