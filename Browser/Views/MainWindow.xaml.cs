using System;
using System.Collections.Generic;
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
using Browser.Downloads;
using Browser.Privacy;
using Browser.Services;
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
using Windows.System;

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
    private readonly Action _openPrivateWindowAction;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<MainWindow> _logger;
    private readonly Dictionary<Guid, WebView2TabHost> _tabHosts = new();

    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private WebView2? _readerWebView;
    private ExtractedArticle? _currentReaderArticle;
    private bool _isAddressBoxFocused;
    private bool _isDraggingSplitter;
    private double _splitterStartPos;
    private double _splitterStartRatio;
    private bool _isClosed;
    private bool _privateCleanupCompleted;
    private bool _dpiHooked;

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
        Action openPrivateWindowAction,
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
        _openPrivateWindowAction = openPrivateWindowAction;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<MainWindow>();

        InitializeComponent();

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

        SidebarView.Bind(ViewModel.Sidebar);
        ConfigureWindowChrome();
        WireViewModelAndTabEvents();
        RegisterKeyboardAccelerators();

        ApplyTheme(_settings.Theme);
        TitleBarGrid.SizeChanged += (_, _) => UpdateTitleBarPassthroughRegions();
        RootGrid.Loaded += (_, _) =>
        {
            if (!_dpiHooked && Content?.XamlRoot is { } root)
            {
                _dpiHooked = true;
                root.Changed += (_, _) => UpdateTitleBarPassthroughRegions();
                UpdateTitleBarPassthroughRegions();
            }
        };
        if (AppWindow is { } appWin)
        {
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
            using var cts = new System.Threading.CancellationTokenSource(timeoutMs);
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

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragTitleBar);

        if (AppWindow is { } appWindow)
        {
            appWindow.Resize(new SizeInt32(1340, 860));
            appWindow.Title = _sessionContext.IsPrivateWindow ? "Mew (Private)" : "Mew";

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mew.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            if (appWindow.TitleBar.RightInset > 0 && Content?.XamlRoot is { } root)
            {
                RightCaptionInsetColumn.Width = new GridLength(appWindow.TitleBar.RightInset / root.RasterizationScale);
            }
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
        ViewModel.StopRequested += id => { if (_tabHosts.TryGetValue(id, out var h)) h.Stop(); };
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
        ViewModel.SplitLayoutChanged += () => DispatcherQueue.TryEnqueue(ApplySplitLayout);
        ViewModel.NewPrivateWindowRequested += () => _openPrivateWindowAction();
        ViewModel.OpenPrivacyDialogRequested += async () => await ShowPrivacyDialogAsync();
        ViewModel.OpenSettingsDialogRequested += async () => await ShowSettingsDialogAsync();
        ViewModel.FocusAddressBarRequested += FocusAddressBar;
        ViewModel.OpenCommandPaletteRequested += () =>
        {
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
        };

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

    private void RegisterKeyboardAccelerators()
    {
        AddAccelerator(VirtualKey.K, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.L, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.D, VirtualKeyModifiers.Menu);
        AddAccelerator(VirtualKey.D, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.R, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.R, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu);
        AddAccelerator(VirtualKey.F5, VirtualKeyModifiers.None);
        AddAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu);
        AddAccelerator(VirtualKey.Right, VirtualKeyModifiers.Menu);
        AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.N, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator(VirtualKey.W, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator(VirtualKey.D, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator(VirtualKey.B, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.F, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.H, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.J, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.O, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator(VirtualKey.Delete, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator((VirtualKey)188, VirtualKeyModifiers.Control); // Ctrl+,
        AddAccelerator((VirtualKey)220, VirtualKeyModifiers.Control); // Ctrl+\
        AddAccelerator(VirtualKey.Tab, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.Tab, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        AddAccelerator(VirtualKey.PageDown, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.PageUp, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.F11, VirtualKeyModifiers.None);
        AddAccelerator(VirtualKey.Add, VirtualKeyModifiers.Control);
        AddAccelerator((VirtualKey)187, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.Subtract, VirtualKeyModifiers.Control);
        AddAccelerator((VirtualKey)189, VirtualKeyModifiers.Control);
        AddAccelerator(VirtualKey.Number0, VirtualKeyModifiers.Control);

        for (int i = 0; i < 9; i++)
        {
            AddAccelerator((VirtualKey)((int)VirtualKey.Number1 + i), VirtualKeyModifiers.Control);
        }
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        var accel = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accel.Invoked += (_, args) =>
        {
            args.Handled = true;
            HandleShellShortcut(key, modifiers);
        };
        RootGrid.KeyboardAccelerators.Add(accel);
    }

    private void HandleShellShortcut(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        if (ViewModel.IsCommandPaletteOpen && !(modifiers == VirtualKeyModifiers.Control && key == VirtualKey.K))
        {
            ViewModel.CloseCommandPaletteCommand.Execute(null);
        }

        if (modifiers == VirtualKeyModifiers.Control)
        {
            switch (key)
            {
                case VirtualKey.K:
                    ViewModel.OpenCommandPaletteCommand.Execute(null);
                    return;
                case VirtualKey.L:
                    FocusAddressBar();
                    return;
                case VirtualKey.D:
                    ViewModel.ToggleBookmarkCommand.Execute(null);
                    return;
                case VirtualKey.R:
                    ViewModel.ReloadOrStopCommand.Execute(null);
                    return;
                case VirtualKey.T:
                    ViewModel.OpenNewTabCommand.Execute(null);
                    StartSearchBox.Text = string.Empty;
                    StartSearchBox.Focus(FocusState.Programmatic);
                    return;
                case VirtualKey.W:
                    ViewModel.CloseActiveTabCommand.Execute(null);
                    return;
                case VirtualKey.B:
                    ViewModel.Sidebar.ToggleExpandedCommand.Execute(null);
                    return;
                case VirtualKey.F:
                    ViewModel.OpenFindBarCommand.Execute(null);
                    FindTextBox.Focus(FocusState.Programmatic);
                    FindTextBox.SelectAll();
                    return;
                case VirtualKey.H:
                    _ = ShowLibraryDialogAsync("history");
                    return;
                case VirtualKey.J:
                    _ = ShowLibraryDialogAsync("downloads");
                    return;
                case (VirtualKey)188:
                    _ = ShowSettingsDialogAsync();
                    return;
                case (VirtualKey)220:
                    ViewModel.ToggleSplitWithNewTabCommand.Execute(null);
                    return;
                case VirtualKey.Tab:
                case VirtualKey.PageDown:
                    ViewModel.TabManager.SelectNextTab();
                    return;
                case VirtualKey.Add:
                case (VirtualKey)187:
                    ViewModel.ZoomInCommand.Execute(null);
                    return;
                case VirtualKey.Subtract:
                case (VirtualKey)189:
                    ViewModel.ZoomOutCommand.Execute(null);
                    return;
                case VirtualKey.Number0:
                    ViewModel.ZoomResetCommand.Execute(null);
                    return;
                case >= VirtualKey.Number1 and <= VirtualKey.Number8:
                    ViewModel.TabManager.SelectTabByIndex((int)key - (int)VirtualKey.Number1);
                    return;
                case VirtualKey.Number9:
                    ViewModel.TabManager.SelectTabByIndex(int.MaxValue);
                    return;
            }
        }
        else if (modifiers == (VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift))
        {
            switch (key)
            {
                case VirtualKey.N:
                    _openPrivateWindowAction();
                    return;
                case VirtualKey.T:
                    ViewModel.ReopenClosedTabCommand.Execute(null);
                    return;
                case VirtualKey.D:
                    ViewModel.DuplicateActiveTabCommand.Execute(null);
                    return;
                case VirtualKey.O:
                    _ = ShowLibraryDialogAsync("bookmarks");
                    return;
                case VirtualKey.Delete:
                    _ = ShowPrivacyDialogAsync();
                    return;
                case VirtualKey.Tab:
                case VirtualKey.PageUp:
                    ViewModel.TabManager.SelectPreviousTab();
                    return;
            }
        }
        else if (modifiers == VirtualKeyModifiers.Menu)
        {
            switch (key)
            {
                case VirtualKey.D:
                    FocusAddressBar();
                    return;
                case VirtualKey.Left:
                    ViewModel.GoBackCommand.Execute(null);
                    return;
                case VirtualKey.Right:
                    ViewModel.GoForwardCommand.Execute(null);
                    return;
            }
        }
        else if (modifiers == (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu) && key == VirtualKey.R)
        {
            ViewModel.ToggleReaderModeCommand.Execute(null);
        }
        else if (modifiers == VirtualKeyModifiers.None && key is VirtualKey.F5 or VirtualKey.F11)
        {
            if (key == VirtualKey.F5)
                ViewModel.ReloadOrStopCommand.Execute(null);
            else
                ViewModel.ToggleFullScreenCommand.Execute(null);
        }
    }

    private void FocusAddressBar()
    {
        if (ViewModel.IsFullScreen)
        {
            ViewModel.ToggleFullScreenCommand.Execute(null);
        }

        AddressBox.Focus(FocusState.Programmatic);
        AddressBox.SelectAll();
    }

    private void SetWindowFullScreen(bool fullScreen)
    {
        if (AppWindow is null) return;
        AppWindow.SetPresenter(fullScreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        TitleBarRow.Height = fullScreen ? new GridLength(0) : new GridLength(44);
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
            profileName);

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
        host.ShellShortcutPressed += (_, k, mods) => DispatcherQueue.TryEnqueue(() => HandleShellShortcut(k, mods));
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

    private void FocusPrimaryPaneBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SplitView.SetFocusedPane(SplitPaneFocus.Primary);
        if (ViewModel.FocusedTargetTab is { } t)
        {
            _tabHosts.TryGetValue(t.Id, out var h);
            SyncAddressBarAndChrome(t, h);
        }
    }

    private void FocusSecondaryPaneBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SplitView.SetFocusedPane(SplitPaneFocus.Secondary);
        if (ViewModel.FocusedTargetTab is { } t)
        {
            _tabHosts.TryGetValue(t.Id, out var h);
            SyncAddressBarAndChrome(t, h);
        }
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

    private async Task ShowPerformanceDialogAsync()
    {
        if (_isClosed || Content?.XamlRoot is null || !await _dialogGate.WaitAsync(0)) return;
        try
        {
            var dialog = new PerformanceDialog(_memoryProfiler, _lifecycleCoordinator, () => _tabHosts.Count)
            {
                XamlRoot = Content.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme
            };
            await dialog.ShowAsync();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private async Task ShowLibraryDialogAsync(string section)
    {
        if (_isClosed || Content?.XamlRoot is null || !await _dialogGate.WaitAsync(0)) return;
        try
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
                section)
            {
                XamlRoot = Content.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme
            };
            await dialog.ShowAsync();
            ViewModel.RefreshQuickPins();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private async Task ShowPrivacyDialogAsync()
    {
        if (_isClosed || Content?.XamlRoot is null || !await _dialogGate.WaitAsync(0)) return;
        try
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
                host?.BlockedRequestCount ?? 0)
            {
                XamlRoot = Content.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme
            };
            await dialog.ShowAsync();
            ViewModel.RefreshSiteShieldState(tab, host);
            ViewModel.RefreshQuickPins();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private async Task ShowSettingsDialogAsync()
    {
        if (_isClosed || Content?.XamlRoot is null || !await _dialogGate.WaitAsync(0)) return;
        try
        {
            var dialog = new SettingsDialog(_settings)
            {
                XamlRoot = Content.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await _settingsStore.SaveAsync(_settings);
                ApplyTheme(_settings.Theme);
                _lifecycleCoordinator.SyncTimerState();
            }
        }
        finally
        {
            _dialogGate.Release();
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

        if (!await _dialogGate.WaitAsync(0)) return;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Open external link?",
                Content = $"Allow this site to open \"{uri.Scheme}:\" link?\n{externalUri}",
                PrimaryButtonText = "Open",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await Launcher.LaunchUriAsync(uri);
            }
        }
        finally
        {
            _dialogGate.Release();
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

    private async void AddressBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down && ViewModel.IsSuggestionsOpen && ViewModel.Suggestions.Count > 0)
        {
            e.Handled = true;
            SuggestionsList.SelectedIndex = Math.Min(ViewModel.Suggestions.Count - 1, SuggestionsList.SelectedIndex + 1);
            return;
        }
        if (e.Key == VirtualKey.Up && ViewModel.IsSuggestionsOpen && ViewModel.Suggestions.Count > 0)
        {
            e.Handled = true;
            SuggestionsList.SelectedIndex = Math.Max(0, SuggestionsList.SelectedIndex - 1);
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            if (ViewModel.IsSuggestionsOpen && SuggestionsList.SelectedItem is OmniboxSuggestion selected)
            {
                await ViewModel.ActivateSuggestionAsync(selected);
            }
            else
            {
                await ViewModel.SubmitAddressAsync();
            }

            if (ViewModel.FocusedTargetTab is { } tab &&
                _tabHosts.TryGetValue(tab.Id, out var host) &&
                host.Control is not null)
            {
                host.Control.Focus(FocusState.Programmatic);
            }
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.IsSuggestionsOpen = false;
            _isAddressBoxFocused = false;
            if (ViewModel.FocusedTargetTab is { } tab)
            {
                _tabHosts.TryGetValue(tab.Id, out var host);
                ViewModel.SyncFromActiveTab(tab, host, isAddressBarFocused: false);
            }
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

    private void AddressBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _isAddressBoxFocused = true;
        AddressBox.SelectAll();
        AddressBarBorder.Background = (Brush)Application.Current.Resources["AddressBarFocusBrush"];
    }

    private async void AddressBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _isAddressBoxFocused = false;
        AddressBarBorder.Background = (Brush)Application.Current.Resources["AddressBarBackgroundBrush"];
        await Task.Delay(120);
        if (!_isAddressBoxFocused)
        {
            ViewModel.IsSuggestionsOpen = false;
        }
    }

    private async void SuggestionsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OmniboxSuggestion suggestion)
        {
            await ViewModel.ActivateSuggestionAsync(suggestion);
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
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.FindNextCommand.Execute(null);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.CloseFindBarCommand.Execute(null);
        }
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
            return;
        }

        if (e.Key == VirtualKey.Up && ViewModel.PaletteItems.Count > 0)
        {
            e.Handled = true;
            CommandPaletteList.SelectedIndex = Math.Max(0, CommandPaletteList.SelectedIndex - 1);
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
