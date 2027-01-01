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
using Browser.Core.Utilities;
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
    private MainWindow? _lastFocusedNormalWindow;
    private AppPaths? _appPaths;
    private string? _verifyDataDir;
    private bool _isVerifyMode;
    private bool _preserveVerifyDataDir;
    private bool _wasCrashRecovered;
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;
    private bool _shutdownCompleted;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await OnLaunchedCoreAsync(args);
        }
        catch (Exception ex)
        {
            try
            {
                var dir = _appPaths?.LogsDirectory ?? Path.Combine(Path.GetTempPath(), "MewCrash");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTimeOffset.Now:O}] ONLAUNCHED: {LogSanitizer.SanitizeTextForLog(ex.ToString())}\n");
            }
            catch { }
            throw;
        }
    }

    private async Task OnLaunchedCoreAsync(LaunchActivatedEventArgs args)
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        var verifyArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-suite=", StringComparison.OrdinalIgnoreCase));
        var auditArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--audit-suite=", StringComparison.OrdinalIgnoreCase));
        var uxAuditArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--ux-audit=", StringComparison.OrdinalIgnoreCase));
        var stage1Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--stage1-stability=", StringComparison.OrdinalIgnoreCase));
        var stage2Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--stage2-oauth-window=", StringComparison.OrdinalIgnoreCase));
        var stage3Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--stage3-library-session=", StringComparison.OrdinalIgnoreCase));
        var stage4Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--stage4-security-privacy=", StringComparison.OrdinalIgnoreCase));
        var stage6Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--stage6-polish=", StringComparison.OrdinalIgnoreCase));
        var m1Arg = cmdArgs.FirstOrDefault(a => a.StartsWith("--m1-security=", StringComparison.OrdinalIgnoreCase));
        var masterUiArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-master-ui=", StringComparison.OrdinalIgnoreCase));
        var masterUiRestartArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-master-ui-restart=", StringComparison.OrdinalIgnoreCase));
        var verifyDirArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--verify-data-dir=", StringComparison.OrdinalIgnoreCase));
        bool isVerifyMode = verifyArg is not null || auditArg is not null || uxAuditArg is not null || stage1Arg is not null || stage2Arg is not null || stage3Arg is not null || stage4Arg is not null || stage6Arg is not null || m1Arg is not null || masterUiArg is not null || masterUiRestartArg is not null;
        string? launchTarget = ExtractLaunchTargetUri(cmdArgs);

        _isVerifyMode = isVerifyMode;
        if (verifyDirArg is not null)
        {
            _verifyDataDir = verifyDirArg["--verify-data-dir=".Length..].Trim('"');
            _preserveVerifyDataDir = true;
        }
        else
        {
            _verifyDataDir = isVerifyMode
                ? Path.Combine(Path.GetTempPath(), $"MewBrowserVerify_{Environment.ProcessId}")
                : null;
        }
        var paths = new AppPaths(_verifyDataDir);
        _appPaths = paths;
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
        StartupRecoveryAssessment recovery = default;
        if (!isVerifyMode)
        {
            recovery = StartupRecoveryPolicy.AssessAndRecordStartup(paths, db.WasDatabaseRecovered);
            _wasCrashRecovered = recovery.WasUncleanShutdown;
        }
        else
        {
            _wasCrashRecovered = false;
        }

        _serviceProvider.GetRequiredService<FilterListUpdater>().InitializeFromCacheOrBuiltIn();
        _serviceProvider.GetRequiredService<DownloadManagerService>().LoadRecent();

        _mainWindow = CreateBrowserWindow(
            isPrivateWindow: false,
            isPrimarySessionWindow: true,
            wasCrashRecovered: _wasCrashRecovered,
            deferSessionRestore: recovery.ShouldPromptSafeMode);
        _lastFocusedNormalWindow = _mainWindow;

        _mainWindow.Activate();
        if (recovery.ShouldPromptSafeMode)
        {
            var choice = await _mainWindow.ShowSafeModeRecoveryPromptAsync(recovery.ConsecutiveStartupCount - 1);
            if (choice == "safe")
            {
                _serviceProvider.GetRequiredService<BrowserSettings>().AdBlockingEnabled = false;
                _mainWindow.ApplyExternalSettingsUpdate();
            }
            else if (choice == "reset-session")
            {
                StartupRecoveryPolicy.BackupAndResetSessionTabsOnly(
                    db,
                    paths,
                    _serviceProvider.GetRequiredService<SessionStore>());
            }
            else
            {
                _mainWindow.SessionContext.SessionPersistence?.RestoreSession();
            }
        }

        if (!isVerifyMode)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(6000);
                if (!_shutdownCompleted)
                {
                    StartupRecoveryPolicy.MarkHealthyStartup(paths);
                }
            });
        }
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

        if (masterUiArg is not null)
        {
            var outPath = masterUiArg["--verify-master-ui=".Length..].Trim('"');
            await LiveVerificationRunner.RunMasterUiVerificationAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                () => CreateBrowserWindow(isPrivateWindow: true),
                _openWindows,
                _serviceProvider.GetRequiredService<BrowserSettings>(),
                _serviceProvider.GetRequiredService<SettingsStore>(),
                _serviceProvider.GetRequiredService<QuickPinStore>(),
                _serviceProvider.GetRequiredService<BookmarkStore>(),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                _serviceProvider.GetRequiredService<DownloadStore>(),
                _serviceProvider.GetRequiredService<Browser.Downloads.DownloadManagerService>(),
                _serviceProvider.GetRequiredService<FaviconCacheService>(),
                _serviceProvider.GetRequiredService<Browser.Core.AdBlocking.FilterEngine>(),
                _serviceProvider.GetRequiredService<Browser.Core.AdBlocking.FilterListUpdater>(),
                _serviceProvider.GetRequiredService<AdBlockStore>(),
                _serviceProvider.GetRequiredService<SitePermissionStore>(),
                _serviceProvider.GetRequiredService<Browser.Privacy.PrivacyService>(),
                outPath);
        }
        else if (masterUiRestartArg is not null)
        {
            var outPath = masterUiRestartArg["--verify-master-ui-restart=".Length..].Trim('"');
            await LiveVerificationRunner.RunMasterUiRestartCheckAsync(
                _mainWindow,
                _serviceProvider.GetRequiredService<BrowserSettings>(),
                _serviceProvider.GetRequiredService<QuickPinStore>(),
                outPath);
        }
        else if (m1Arg is not null)
        {
            var outPath = m1Arg["--m1-security=".Length..].Trim('"');
            await LiveVerificationRunner.RunM1SecuritySuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                () => CreateBrowserWindow(isPrivateWindow: true),
                _serviceProvider.GetRequiredService<BrowserSettings>(),
                _serviceProvider.GetRequiredService<SitePermissionStore>(),
                paths,
                _serviceProvider.GetRequiredService<ILogger<App>>(),
                outPath);
        }
        else if (stage6Arg is not null)
        {
            var outPath = stage6Arg["--stage6-polish=".Length..].Trim('"');
            await LiveVerificationRunner.RunStage6DailyDriverSuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                _serviceProvider.GetRequiredService<BrowserSettings>(),
                _serviceProvider.GetRequiredService<SettingsStore>(),
                _serviceProvider.GetRequiredService<WorkspaceStore>(),
                _serviceProvider.GetRequiredService<SessionStore>(),
                _serviceProvider.GetRequiredService<ClosedTabStore>(),
                _serviceProvider.GetRequiredService<ILogger<SessionPersistenceService>>(),
                outPath);
        }
        else if (stage4Arg is not null)
        {
            var outPath = stage4Arg["--stage4-security-privacy=".Length..].Trim('"');
            await LiveVerificationRunner.RunStage4SecurityAndPrivacySuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: true),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                _serviceProvider.GetRequiredService<DownloadStore>(),
                _serviceProvider.GetRequiredService<ClosedTabStore>(),
                _serviceProvider.GetRequiredService<SitePermissionStore>(),
                paths,
                outPath);
        }
        else if (stage3Arg is not null)
        {
            var outPath = stage3Arg["--stage3-library-session=".Length..].Trim('"');
            await LiveVerificationRunner.RunStage3LibraryAndSessionSuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: true),
                db,
                _serviceProvider.GetRequiredService<BrowserSettings>(),
                _serviceProvider.GetRequiredService<SettingsStore>(),
                _serviceProvider.GetRequiredService<BookmarkStore>(),
                _serviceProvider.GetRequiredService<HistoryStore>(),
                _serviceProvider.GetRequiredService<DownloadStore>(),
                _serviceProvider.GetRequiredService<WorkspaceStore>(),
                _serviceProvider.GetRequiredService<SessionStore>(),
                _serviceProvider.GetRequiredService<ClosedTabStore>(),
                _serviceProvider.GetRequiredService<ILogger<SessionPersistenceService>>(),
                outPath);
        }
        else if (stage2Arg is not null)
        {
            var outPath = stage2Arg["--stage2-oauth-window=".Length..].Trim('"');
            await LiveVerificationRunner.RunStage2OAuthAndWindowSuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                () => CreateBrowserWindow(isPrivateWindow: true),
                (srcWinId, tabId, dstWinId) => MoveTabToWindowAsync(srcWinId, tabId, dstWinId),
                _openWindows,
                outPath);
        }
        else if (stage1Arg is not null)
        {
            var outPath = stage1Arg["--stage1-stability=".Length..].Trim('"');
            await LiveVerificationRunner.RunStage1StabilitySuiteAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                () => CreateBrowserWindow(isPrivateWindow: true),
                _openWindows,
                db,
                outPath);
        }
        else if (uxAuditArg is not null)
        {
            var outPath = uxAuditArg["--ux-audit=".Length..].Trim('"');
            await LiveVerificationRunner.RunUxOverhaulAuditAsync(
                _mainWindow,
                () => CreateBrowserWindow(isPrivateWindow: false),
                () => CreateBrowserWindow(isPrivateWindow: true),
                _openWindows,
                activationMs,
                outPath);
        }
        else if (auditArg is not null)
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

                var targetWindow = _lastFocusedNormalWindow ?? _mainWindow ?? _openWindows.FirstOrDefault();
                if (targetWindow is { } win && !string.IsNullOrWhiteSpace(message))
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

    public MainWindow CreateBrowserWindow(
        bool isPrivateWindow,
        bool isPrimarySessionWindow = false,
        bool wasCrashRecovered = false,
        bool deferSessionRestore = false)
    {
        var sp = _serviceProvider ?? throw new InvalidOperationException("DI container not initialized");
        var settings = sp.GetRequiredService<BrowserSettings>();
        var settingsStore = sp.GetRequiredService<SettingsStore>();
        var bookmarks = sp.GetRequiredService<BookmarkStore>();
        var history = sp.GetRequiredService<HistoryStore>();
        var faviconCache = sp.GetRequiredService<FaviconCacheService>();
        var downloadManager = sp.GetRequiredService<DownloadManagerService>();
        var filterEngine = sp.GetRequiredService<FilterEngine>();
        var adBlockStore = sp.GetRequiredService<AdBlockStore>();
        var permissionStore = sp.GetRequiredService<SitePermissionStore>();

        var tabManager = new TabManager
        {
            OpenNewTabsAtEnd = settings.OpenNewTabsAtEnd
        };
        var workspaceManager = new WorkspaceManager(tabManager);
        var splitView = new SplitViewState();

        SessionPersistenceService? sessionPersistence = null;
        if (!isPrivateWindow)
        {
            sessionPersistence = new SessionPersistenceService(
                settingsStore,
                sp.GetRequiredService<WorkspaceStore>(),
                sp.GetRequiredService<SessionStore>(),
                sp.GetRequiredService<ClosedTabStore>(),
                tabManager,
                workspaceManager,
                settings,
                sp.GetRequiredService<ILogger<SessionPersistenceService>>(),
                CollectMultiWindowSessionSnapshot);

            if (isPrimarySessionWindow && !deferSessionRestore)
            {
                sessionPersistence.RestoreSession();
            }
            else
            {
                sessionPersistence.AttachSecondaryWindow();
            }
        }

        var coordinator = new WindowCoordinationCallbacks(
            GetTransferTargets,
            MoveTabToWindowAsync,
            SearchOtherWindowTabs,
            FocusTabInWindow,
            BroadcastSettingsChanged,
            BackupDatabaseBeforeUpdate,
            RequestGracefulShutdownForUpdate);

        var ctx = new WindowSessionContext(
            isPrivateWindow,
            wasCrashRecovered,
            settings,
            bookmarks,
            history,
            tabManager,
            workspaceManager,
            splitView,
            faviconCache,
            downloadManager,
            sessionPersistence,
            coordinator);

        var vm = new MainWindowViewModel(
            settings,
            bookmarks,
            history,
            filterEngine,
            adBlockStore,
            permissionStore,
            ctx,
            sp.GetRequiredService<QuickPinStore>(),
            faviconCache);

        int windowIndex = _openWindows.Count;
        bool persistBounds = !isPrivateWindow && !_isVerifyMode;
        var window = new MainWindow(
            ctx,
            vm,
            sp.GetRequiredService<IWebView2EnvironmentService>(),
            faviconCache,
            new ProcessMemoryProfiler(sp.GetRequiredService<IWebView2EnvironmentService>(), ctx.TabManager),
            settings,
            settingsStore,
            history,
            bookmarks,
            filterEngine,
            sp.GetRequiredService<FilterListUpdater>(),
            adBlockStore,
            permissionStore,
            sp.GetRequiredService<WebResourceBlockerService>(),
            sp.GetRequiredService<PrivacyService>(),
            downloadManager,
            () => OpenAdditionalWindow(isPrivate: false),
            () => OpenAdditionalWindow(isPrivate: true),
            () => _openWindows.Count,
            persistBounds,
            windowIndex,
            sp.GetRequiredService<ILoggerFactory>(),
            sp.GetRequiredService<SiteZoomStore>());

        _openWindows.Add(window);
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated && !isPrivateWindow)
            {
                _lastFocusedNormalWindow = window;
            }
        };
        window.Closed += (_, _) => OnBrowserWindowClosed(window);
        return window;
    }

    private void OnBrowserWindowClosed(MainWindow closedWindow)
    {
        _openWindows.Remove(closedWindow);

        if (ReferenceEquals(_lastFocusedNormalWindow, closedWindow))
        {
            _lastFocusedNormalWindow = _openWindows.LastOrDefault(w => !w.ViewModel.IsPrivateWindow) ?? _openWindows.LastOrDefault();
        }
        if (ReferenceEquals(_mainWindow, closedWindow))
        {
            _mainWindow = _openWindows.FirstOrDefault(w => !w.ViewModel.IsPrivateWindow) ?? _openWindows.FirstOrDefault();
        }

        if (!closedWindow.ViewModel.IsPrivateWindow)
        {
            var remainingNormal = _openWindows.FirstOrDefault(w => !w.ViewModel.IsPrivateWindow && !w.IsClosed);
            remainingNormal?.SessionContext.SessionPersistence?.SaveNow();
        }

        if (_openWindows.Count == 0)
        {
            ShutdownApplicationResources();
        }
        else
        {
            ProcessMemoryProfiler.ScheduleGentleHostTrim();
        }
    }

    private MultiWindowSessionSnapshot? CollectMultiWindowSessionSnapshot()
    {
        var openNormal = _openWindows
            .Where(w => !w.ViewModel.IsPrivateWindow && !w.IsClosed)
            .ToList();
        if (openNormal.Count <= 1)
        {
            return null;
        }

        var spaces = new List<SpaceModel>();
        var groups = new List<TabGroupModel>();
        var tabs = new List<BrowserTabModel>();
        var seenSpaceIds = new HashSet<Guid>();
        var seenGroupIds = new HashSet<Guid>();
        var seenTabIds = new HashSet<Guid>();

        var primary = openNormal.FirstOrDefault(w => ReferenceEquals(w, _lastFocusedNormalWindow)) ?? openNormal[0];
        Guid activeSpaceId = primary.SessionContext.WorkspaceManager.ActiveSpace.Id;

        foreach (var win in openNormal)
        {
            win.SessionContext.WorkspaceManager.ActiveSpace.ActiveTabId = win.ViewModel.TabManager.ActiveTab?.Id;
            bool isFirstWin = ReferenceEquals(win, openNormal[0]);
            var winTabs = win.ViewModel.TabManager.Tabs;
            if (!isFirstWin && winTabs.Count == 1 && winTabs[0].IsBlankStartPage)
            {
                continue;
            }

            foreach (var sp in win.SessionContext.WorkspaceManager.Spaces)
            {
                if (seenSpaceIds.Add(sp.Id)) spaces.Add(sp);
            }
            foreach (var grp in win.ViewModel.TabManager.Groups)
            {
                if (seenGroupIds.Add(grp.Id)) groups.Add(grp);
            }
            foreach (var tab in winTabs)
            {
                if (!tab.IsPrivate && seenTabIds.Add(tab.Id)) tabs.Add(tab);
            }
        }

        return tabs.Count > 0 ? new MultiWindowSessionSnapshot(spaces, groups, tabs, activeSpaceId) : null;
    }

    private void ShutdownApplicationResources()
    {
        if (_shutdownCompleted) return;
        _shutdownCompleted = true;

        try { _pipeCts?.Cancel(); } catch { }

        try
        {
            if (_instanceMutex is not null)
            {
                _instanceMutex.ReleaseMutex();
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
        }
        catch { }

        if (_appPaths is not null)
        {
            StartupRecoveryPolicy.ClearOnCleanShutdown(_appPaths);
        }

        if (_isVerifyMode && _verifyDataDir is not null && !_preserveVerifyDataDir)
        {
            try
            {
                if (Directory.Exists(_verifyDataDir))
                {
                    Directory.Delete(_verifyDataDir, recursive: true);
                }
            }
            catch { }
        }

        try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); } catch { }
        try { _serviceProvider?.Dispose(); } catch { }
        _serviceProvider = null;
    }

    private void OpenAdditionalWindow(bool isPrivate)
    {
        var w = CreateBrowserWindow(isPrivateWindow: isPrivate, isPrimarySessionWindow: false);
        w.Activate();
    }

    private void BroadcastSettingsChanged()
    {
        foreach (var win in _openWindows.ToList())
        {
            if (!win.IsClosed)
            {
                win.ApplyExternalSettingsUpdate();
            }
        }
    }

    private string? BackupDatabaseBeforeUpdate(string versionTag)
    {
        var db = _serviceProvider?.GetService<SqliteDatabase>();
        if (db is null || _appPaths is null) return null;
        var cleanVer = string.Concat(versionTag.Trim().TrimStart('v', 'V').Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'));
        if (string.IsNullOrWhiteSpace(cleanVer)) cleanVer = "backup";
        var backupPath = $"{_appPaths.DatabasePath}.bak.preupdate.{cleanVer}";
        if (!db.BackupToFile(backupPath) || !SqliteDatabase.VerifyDatabaseIntegrity(backupPath))
        {
            try { if (File.Exists(backupPath)) File.Delete(backupPath); } catch { }
            return null;
        }
        return backupPath;
    }

    private void RequestGracefulShutdownForUpdate()
    {
        foreach (var win in _openWindows.ToList())
        {
            if (!win.IsClosed)
            {
                win.DispatcherQueue.TryEnqueue(() =>
                {
                    try { win.Close(); } catch { }
                });
            }
        }
    }

    private IReadOnlyList<WindowTargetInfo> GetTransferTargets(Guid sourceWindowId, bool sourceIsPrivate)
    {
        var list = new List<WindowTargetInfo>();
        int idx = 1;
        foreach (var win in _openWindows)
        {
            if (win.SessionContext.WindowId == sourceWindowId ||
                win.ViewModel.IsPrivateWindow != sourceIsPrivate)
            {
                idx++;
                continue;
            }

            var activeTitle = win.ViewModel.TabManager.ActiveTab?.Title;
            var label = string.IsNullOrWhiteSpace(activeTitle)
                ? $"Window {idx} ({win.ViewModel.TabManager.Tabs.Count} tabs)"
                : $"Window {idx}: {activeTitle}";
            list.Add(new WindowTargetInfo(win.SessionContext.WindowId, label, win.ViewModel.IsPrivateWindow));
            idx++;
        }
        return list;
    }

    private IReadOnlyList<Browser.Core.Navigation.OmniboxSuggestion> SearchOtherWindowTabs(
        Guid sourceWindowId,
        bool sourceIsPrivate,
        string query)
    {
        var list = new List<Browser.Core.Navigation.OmniboxSuggestion>();
        int winNum = 1;
        foreach (var win in _openWindows)
        {
            if (win.SessionContext.WindowId == sourceWindowId ||
                win.ViewModel.IsPrivateWindow != sourceIsPrivate)
            {
                winNum++;
                continue;
            }

            foreach (var tab in win.ViewModel.TabManager.Tabs)
            {
                if (tab.IsBlankStartPage) continue;
                if (string.IsNullOrWhiteSpace(query) ||
                    tab.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    tab.Url.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new Browser.Core.Navigation.OmniboxSuggestion(
                        Browser.Core.Navigation.SuggestionKind.OpenTab,
                        tab.Title,
                        tab.Url,
                        $"Switch to Window {winNum}",
                        tab.Id,
                        win.SessionContext.WindowId));
                }
            }
            winNum++;
        }
        return list;
    }

    private void FocusTabInWindow(Guid targetWindowId, Guid targetTabId)
    {
        var win = _openWindows.FirstOrDefault(w => w.SessionContext.WindowId == targetWindowId);
        if (win is null) return;

        win.DispatcherQueue.TryEnqueue(() =>
        {
            if (win.AppWindow?.Presenter is OverlappedPresenter p &&
                p.State == OverlappedPresenterState.Minimized)
            {
                p.Restore();
            }

            var tab = win.ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == targetTabId);
            if (tab is not null)
            {
                if (tab.SpaceId != win.ViewModel.TabManager.ActiveSpaceId)
                {
                    win.SessionContext.WorkspaceManager.SwitchSpace(tab.SpaceId);
                }
                win.ViewModel.TabManager.SelectTab(tab.Id);
            }
            win.Activate();
        });
    }

    private Task MoveTabToWindowAsync(Guid sourceWindowId, Guid tabId, Guid? targetWindowId)
    {
        var sourceWin = _openWindows.FirstOrDefault(w => w.SessionContext.WindowId == sourceWindowId);
        if (sourceWin is null) return Task.CompletedTask;

        var tab = sourceWin.ViewModel.TabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is null) return Task.CompletedTask;

        bool sourcePrivate = sourceWin.ViewModel.IsPrivateWindow || tab.IsPrivate;
        MainWindow? destWin = targetWindowId is { } tid
            ? _openWindows.FirstOrDefault(w => w.SessionContext.WindowId == tid)
            : null;

        if (destWin is not null && destWin.ViewModel.IsPrivateWindow != sourcePrivate)
        {
            // Enforce strict Private <-> Normal isolation boundary
            return Task.CompletedTask;
        }

        string url = sourceWin.TryGetTabHost(tabId)?.CurrentUrl is { Length: > 0 } liveUrl ? liveUrl : tab.Url;
        string title = tab.Title;
        string? favicon = tab.FaviconUrl;
        double zoom = tab.ZoomFactor;
        bool isPinned = tab.IsPinned;
        bool isBlank = tab.IsBlankStartPage;

        bool createdNewWindow = destWin is null;
        destWin ??= CreateBrowserWindow(isPrivateWindow: sourcePrivate, isPrimarySessionWindow: false);

        sourceWin.ViewModel.TabManager.RemoveTabWithoutRecordingHistory(tabId);

        if (destWin.AppWindow?.Presenter is OverlappedPresenter p &&
            p.State == OverlappedPresenterState.Minimized)
        {
            p.Restore();
        }
        destWin.Activate();

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        destWin.DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await destWin.ReceiveMovedTabAsync(url, title, favicon, zoom, isPinned, isBlank, replaceSingleBlankTab: createdNewWindow);
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    private static void ConfigureServices(IServiceCollection services, AppPaths paths)
    {
        services.AddSingleton(paths);

        var db = new SqliteDatabase(paths.DatabasePath, AppDatabaseMigrations.All);
        try
        {
            db.EnsureSchema();
        }
        catch (DatabaseMigrationException ex)
        {
            ShowMigrationFailureNotice(paths, ex);
            Environment.Exit(2);
            return;
        }
        services.AddSingleton(db);

        var settingsStore = new SettingsStore(db);
        var settings = settingsStore.Load();
        Browser.UI.MotionSystem.ForceReducedMotion = settings.ReducedAnimationsOverride;
        services.AddSingleton(settingsStore);
        services.AddSingleton(settings);

        services.AddSingleton<BookmarkStore>();
        services.AddSingleton<QuickPinStore>();
        services.AddSingleton<HistoryStore>();
        services.AddSingleton<DownloadStore>();
        services.AddSingleton<WorkspaceStore>();
        services.AddSingleton<SessionStore>();
        services.AddSingleton<ClosedTabStore>();
        services.AddSingleton<AdBlockStore>();
        services.AddSingleton<SitePermissionStore>();
        services.AddSingleton<SiteZoomStore>();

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
            var paths = _appPaths ?? _serviceProvider?.GetService<AppPaths>() ?? new AppPaths();
            Directory.CreateDirectory(paths.LogsDirectory);
            var logFile = Path.Combine(paths.LogsDirectory, "crash.log");
            File.AppendAllText(logFile, $"[{DateTimeOffset.Now:O}] UNHANDLED: {LogSanitizer.SanitizeTextForLog(e.Exception.ToString())}\n");
        }
        catch
        {
        }
    }

    private static void ShowMigrationFailureNotice(AppPaths paths, DatabaseMigrationException ex)
    {
        try
        {
            Directory.CreateDirectory(paths.LogsDirectory);
            File.AppendAllText(
                Path.Combine(paths.LogsDirectory, "crash.log"),
                $"[{DateTimeOffset.Now:O}] DB_MIGRATION_FAILED: {LogSanitizer.SanitizeTextForLog(ex.Message)}\n");
        }
        catch
        {
        }

        var backupNote = string.IsNullOrWhiteSpace(ex.BackupPath)
            ? "No backup file was created before failure."
            : $"Pre-migration backup preserved at:\n{ex.BackupPath}";

        var msg =
            "Mew Browser could not safely upgrade your profile database and stopped without deleting or overwriting any data.\n\n" +
            $"Existing database preserved at:\n{paths.DatabasePath}\n\n" +
            $"{backupNote}\n\n" +
            $"Details: {ex.InnerException?.Message ?? ex.Message}";

        NativeMessageBox(IntPtr.Zero, msg, "Mew Browser — Profile Upgrade Halted", 0x00000010u /* MB_ICONERROR */);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int NativeMessageBox(IntPtr hWnd, string text, string caption, uint type);
}
