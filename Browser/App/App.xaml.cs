using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Browser.App;

public partial class App : Application
{
    private readonly Stopwatch _startupStopwatch = Stopwatch.StartNew();
    private readonly List<MainWindow> _openWindows = [];
    private ServiceProvider? _serviceProvider;
    private MainWindow? _mainWindow;
    private bool _wasCrashRecovered;
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        var verifyArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-suite=", StringComparison.OrdinalIgnoreCase));
        var auditArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--audit-suite=", StringComparison.OrdinalIgnoreCase));
        bool isVerifyMode = verifyArg is not null || auditArg is not null;
        string? launchTarget = ExtractLaunchTargetUri(cmdArgs);

        string? verifyDataDir = isVerifyMode
            ? Path.Combine(Path.GetTempPath(), $"MewBrowserVerify_{Environment.ProcessId}")
            : null;
        var paths = new AppPaths(verifyDataDir);
        paths.EnsureDirectoriesExist();

        string profileHash = ComputeShortHash(paths.BaseDataDirectory);
        string mutexName = $@"Local\MewBrowserInstance_{profileHash}";
        string pipeName = $"MewBrowserPipe_{profileHash}";

        if (!isVerifyMode)
        {
            _instanceMutex = new Mutex(initiallyOwned: true, mutexName, out bool isPrimaryInstance);
            if (!isPrimaryInstance)
            {
                await ForwardActivationToExistingInstanceAsync(pipeName, launchTarget);
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Environment.Exit(0);
                return;
            }
        }

        var services = new ServiceCollection();
        ConfigureServices(services, paths);
        _serviceProvider = services.BuildServiceProvider();

        var db = _serviceProvider.GetRequiredService<SqliteDatabase>();
        _wasCrashRecovered = !isVerifyMode && (File.Exists(paths.CrashLockFilePath) || db.WasDatabaseRecovered);
        File.WriteAllText(paths.CrashLockFilePath, DateTimeOffset.UtcNow.ToString("O"));

        _serviceProvider.GetRequiredService<FilterListUpdater>().InitializeFromCacheOrBuiltIn();
        _serviceProvider.GetRequiredService<SessionPersistenceService>().RestoreSession();
        _serviceProvider.GetRequiredService<DownloadManagerService>().LoadRecent();

        _mainWindow = CreateBrowserWindow(isPrivateWindow: false, wasCrashRecovered: _wasCrashRecovered);
        _mainWindow.Closed += (_, _) =>
        {
            try
            {
                _pipeCts?.Cancel();
            }
            catch
            {
            }

            try
            {
                if (_instanceMutex is not null)
                {
                    _instanceMutex.ReleaseMutex();
                    _instanceMutex.Dispose();
                    _instanceMutex = null;
                }
            }
            catch
            {
            }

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

            if (isVerifyMode && verifyDataDir is not null)
            {
                try
                {
                    if (Directory.Exists(verifyDataDir))
                    {
                        Directory.Delete(verifyDataDir, recursive: true);
                    }
                }
                catch
                {
                }
            }
        };

        _mainWindow.Activate();
        _ = _mainWindow.ViewModel.Sidebar.PreloadDiskFaviconsAsync();
        _mainWindow.ViewModel.RefreshQuickPins();

        if (!isVerifyMode)
        {
            _pipeCts = new CancellationTokenSource();
            _ = Task.Run(() => RunSingleInstancePipeLoopAsync(pipeName, _pipeCts.Token));
        }

        var activationMs = _startupStopwatch.ElapsedMilliseconds;
        var logger = _serviceProvider.GetRequiredService<ILogger<App>>();
        logger.LogInformation("MainWindow activated in {ElapsedMs} ms (CrashRecovered={Recovered})",
            activationMs, _wasCrashRecovered);

        if (auditArg is not null)
        {
            var outPath = auditArg["--audit-suite=".Length..].Trim('"');
            await LiveVerificationRunner.RunAuditSuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: true),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                paths,
                activationMs,
                outPath);
        }
        else if (verifyArg is not null)
        {
            var outPath = verifyArg["--verify-suite=".Length..].Trim('"');
            await LiveVerificationRunner.RunAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: true),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                paths,
                activationMs,
                outPath);
        }
        else if (!string.IsNullOrWhiteSpace(launchTarget))
        {
            await OpenTargetInWindowAsync(_mainWindow, launchTarget, reuseBlankActiveTab: true);
        }
    }

    private static string? ExtractLaunchTargetUri(string[] cmdArgs)
    {
        var candidate = cmdArgs.Skip(1).FirstOrDefault(a =>
            !a.StartsWith("--", StringComparison.Ordinal) &&
            (Uri.TryCreate(a, UriKind.Absolute, out _) || File.Exists(a)));

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        var normalized = File.Exists(candidate)
            ? new Uri(Path.GetFullPath(candidate)).AbsoluteUri
            : candidate.Trim();

        return IsAllowedExternalLaunchUri(normalized) ? normalized : null;
    }

    private static bool IsAllowedExternalLaunchUri(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 4096)
        {
            return false;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme is "http" or "https")
        {
            return true;
        }

        if (uri.Scheme == "file")
        {
            var ext = Path.GetExtension(uri.LocalPath);
            return ext.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".htm", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".svg", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static async Task OpenTargetInWindowAsync(MainWindow window, string targetUri, bool reuseBlankActiveTab)
    {
        if (!reuseBlankActiveTab || window.ViewModel.TabManager.ActiveTab is { IsBlankStartPage: false })
        {
            window.ViewModel.TabManager.CreateTab(url: targetUri, title: targetUri, activate: true);
        }
        await window.ViewModel.SubmitAddressAsync(targetUri);
    }

    private static async Task ForwardActivationToExistingInstanceAsync(string pipeName, string? targetUri)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            await client.ConnectAsync(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteLineAsync(string.IsNullOrWhiteSpace(targetUri) ? "__ACTIVATE__" : targetUri);
            await writer.FlushAsync();
        }
        catch
        {
        }
    }

    private async Task RunSingleInstancePipeLoopAsync(string pipeName, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var message = (await reader.ReadLineAsync(ct))?.Trim();

                if (_mainWindow is { } win && !string.IsNullOrWhiteSpace(message))
                {
                    bool isActivateOnly = string.Equals(message, "__ACTIVATE__", StringComparison.Ordinal);
                    if (!isActivateOnly && !IsAllowedExternalLaunchUri(message))
                    {
                        continue;
                    }

                    win.DispatcherQueue.TryEnqueue(async () =>
                    {
                        if (win.AppWindow?.Presenter is OverlappedPresenter presenter &&
                            presenter.State == OverlappedPresenterState.Minimized)
                        {
                            presenter.Restore();
                        }

                        win.Activate();
                        if (!isActivateOnly)
                        {
                            await OpenTargetInWindowAsync(win, message, reuseBlankActiveTab: false);
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    private static string ComputeShortHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(bytes.AsSpan(0, 8));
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

    private static void ConfigureServices(IServiceCollection services, AppPaths paths)
    {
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
