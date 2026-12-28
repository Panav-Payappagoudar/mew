using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Browser.AdBlocking;
using Browser.BrowserEngine;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Downloads;
using Browser.Privacy;
using Browser.Services;
using Browser.ViewModels;
using Browser.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Browser.App;

public partial class App : Application
{
    private readonly Stopwatch _startupStopwatch = Stopwatch.StartNew();
    private readonly List<MainWindow> _openWindows = [];
    private ServiceProvider? _serviceProvider;
    private MainWindow? _mainWindow;
    private bool _wasCrashRecovered;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var paths = _serviceProvider.GetRequiredService<AppPaths>();
        _wasCrashRecovered = File.Exists(paths.CrashLockFilePath);
        File.WriteAllText(paths.CrashLockFilePath, DateTimeOffset.UtcNow.ToString("O"));

        _serviceProvider.GetRequiredService<FilterListUpdater>().InitializeFromCacheOrBuiltIn();
        _serviceProvider.GetRequiredService<SessionPersistenceService>().RestoreSession();
        _serviceProvider.GetRequiredService<DownloadManagerService>().LoadRecent();

        _mainWindow = CreateBrowserWindow(isPrivateWindow: false, wasCrashRecovered: _wasCrashRecovered);
        _mainWindow.Closed += (_, _) =>
        {
            try
            {
                if (File.Exists(paths.CrashLockFilePath))
                {
                    File.Delete(paths.CrashLockFilePath);
                }
            }
            catch
            {
            }
        };
        _mainWindow.Activate();
        _ = _mainWindow.ViewModel.Sidebar.PreloadDiskFaviconsAsync();
        _mainWindow.ViewModel.RefreshQuickPins();

        var activationMs = _startupStopwatch.ElapsedMilliseconds;
        var logger = _serviceProvider.GetRequiredService<ILogger<App>>();
        logger.LogInformation("MainWindow activated in {ElapsedMs} ms (CrashRecovered={Recovered})",
            activationMs, _wasCrashRecovered);

        var cmdArgs = Environment.GetCommandLineArgs();
        var verifyArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-suite=", StringComparison.OrdinalIgnoreCase));
        if (verifyArg is not null)
        {
            var outPath = verifyArg["--verify-suite=".Length..].Trim('"');
            await LiveVerificationRunner.RunAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: true),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                activationMs,
                outPath);
        }
        else
        {
            var launchTarget = cmdArgs.Skip(1).FirstOrDefault(a =>
                !a.StartsWith("--", StringComparison.Ordinal) &&
                (Uri.TryCreate(a, UriKind.Absolute, out _) || File.Exists(a)));

            if (!string.IsNullOrWhiteSpace(launchTarget))
            {
                var uriTarget = File.Exists(launchTarget)
                    ? new Uri(Path.GetFullPath(launchTarget)).AbsoluteUri
                    : launchTarget;
                if (_mainWindow.ViewModel.TabManager.ActiveTab is { IsBlankStartPage: false })
                {
                    _mainWindow.ViewModel.TabManager.CreateTab(url: uriTarget, title: uriTarget, activate: true);
                }
                await _mainWindow.ViewModel.SubmitAddressAsync(uriTarget);
            }
        }
    }

    public MainWindow CreateBrowserWindow(bool isPrivateWindow, bool wasCrashRecovered = false)
    {
        var sp = _serviceProvider ?? throw new InvalidOperationException("DI container not initialized");
        var settings = sp.GetRequiredService<BrowserSettings>();
        var bookmarks = sp.GetRequiredService<BookmarkStore>();
        var history = sp.GetRequiredService<HistoryStore>();
        var faviconCache = sp.GetRequiredService<FaviconCacheService>();
        var downloadManager = sp.GetRequiredService<DownloadManagerService>();
        var filterEngine = sp.GetRequiredService<FilterEngine>();
        var adBlockStore = sp.GetRequiredService<AdBlockStore>();
        var permissionStore = sp.GetRequiredService<SitePermissionStore>();

        WindowSessionContext ctx;
        if (isPrivateWindow)
        {
            var privTabs = new TabManager();
            var privSpaces = new WorkspaceManager(privTabs);
            var privSplit = new SplitViewState();
            ctx = new WindowSessionContext(true, false, settings, bookmarks, history, privTabs, privSpaces, privSplit, faviconCache, downloadManager, null);
        }
        else
        {
            ctx = new WindowSessionContext(
                false,
                wasCrashRecovered,
                settings,
                bookmarks,
                history,
                sp.GetRequiredService<ITabManager>(),
                sp.GetRequiredService<WorkspaceManager>(),
                sp.GetRequiredService<SplitViewState>(),
                faviconCache,
                downloadManager,
                sp.GetRequiredService<SessionPersistenceService>());
        }

        var vm = new MainWindowViewModel(
            settings,
            bookmarks,
            history,
            filterEngine,
            adBlockStore,
            permissionStore,
            ctx);
        var window = new MainWindow(
            ctx,
            vm,
            sp.GetRequiredService<IWebView2EnvironmentService>(),
            faviconCache,
            new ProcessMemoryProfiler(sp.GetRequiredService<IWebView2EnvironmentService>(), ctx.TabManager),
            settings,
            sp.GetRequiredService<SettingsStore>(),
            history,
            bookmarks,
            filterEngine,
            sp.GetRequiredService<FilterListUpdater>(),
            adBlockStore,
            permissionStore,
            sp.GetRequiredService<WebResourceBlockerService>(),
            sp.GetRequiredService<PrivacyService>(),
            downloadManager,
            () => OpenNewPrivateWindow(),
            sp.GetRequiredService<ILoggerFactory>());

        _openWindows.Add(window);
        window.Closed += (_, _) => _openWindows.Remove(window);
        return window;
    }

    private void OpenNewPrivateWindow()
    {
        var w = CreateBrowserWindow(isPrivateWindow: true);
        w.Activate();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        var paths = new AppPaths();
        paths.EnsureDirectoriesExist();
        services.AddSingleton(paths);

        var db = new SqliteDatabase(paths.DatabasePath);
        db.EnsureSchema();
        services.AddSingleton(db);

        var settingsStore = new SettingsStore(db);
        var settings = settingsStore.Load();
        services.AddSingleton(settingsStore);
        services.AddSingleton(settings);

        services.AddSingleton<BookmarkStore>();
        services.AddSingleton<HistoryStore>();
        services.AddSingleton<DownloadStore>();
        services.AddSingleton<WorkspaceStore>();
        services.AddSingleton<SessionStore>();
        services.AddSingleton<ClosedTabStore>();
        services.AddSingleton<AdBlockStore>();
        services.AddSingleton<SitePermissionStore>();

        services.AddSingleton<FilterEngine>();
        services.AddSingleton<FilterListUpdater>();
        services.AddSingleton<WebResourceBlockerService>();
        services.AddSingleton<PrivacyService>();

        var loggerProvider = new RingFileLoggerProvider(paths.LogsDirectory);
        services.AddSingleton(loggerProvider);
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(loggerProvider);
        });

        services.AddSingleton<IWebView2EnvironmentService, WebView2EnvironmentService>();
        services.AddSingleton<FaviconCacheService>();
        services.AddSingleton<ITabManager, TabManager>();
        services.AddSingleton<WorkspaceManager>();
        services.AddSingleton<SplitViewState>();
        services.AddSingleton<DownloadManagerService>();
        services.AddSingleton<SessionPersistenceService>();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            var paths = _serviceProvider?.GetService<AppPaths>() ?? new AppPaths();
            Directory.CreateDirectory(paths.LogsDirectory);
            var logFile = Path.Combine(paths.LogsDirectory, "crash.log");
            File.AppendAllText(logFile, $"[{DateTimeOffset.Now:O}] {e.Exception}\n");
        }
        catch
        {
        }
    }
}
