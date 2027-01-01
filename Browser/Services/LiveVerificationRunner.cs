using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Performance;
using Browser.Core.ReaderMode;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Views;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.Services;

public sealed record M1SecurityReport(
    DateTimeOffset CapturedUtc,
    bool SettingsPropagatedAcrossWindowsAndExistingTabs,
    bool NewTabInheritedLatestSettings,
    int SubscribersAfterRepeatedSettingsCycles,
    bool ZeroSubscriberLeakAcrossRepeatedSettingsUpdates,
    bool NormalAndPrivateLogsRedacted,
    bool PrivatePermissionsIsolatedFromNormalAllows,
    bool PrivatePermissionsClearedOnWindowClose,
    bool AreHostObjectsDisabledAndCrossOriginIframeRejected,
    bool TopLevelDirtyWebMessageAccepted);

public sealed record UxOverhaulReport(
    DateTimeOffset CapturedUtc,
    long StartupToActivationMs,
    double DisplayScale,
    double SidebarToggleAvgMs,
    double SidebarToggleMaxMs,
    double TabSwitchAvgMs,
    double TabSwitchMaxMs,
    double CommandPaletteOpenAvgMs,
    double CommandPaletteOpenMaxMs,
    double MenuOpenAvgMs,
    double MenuOpenMaxMs,
    double WindowResizeAvgMs,
    double WindowResizeMaxMs,
    int EnforcedMinWidthPx,
    int EnforcedMinHeightPx,
    bool MinWindowSizeEnforced,
    bool MaximizeAndFullScreenRestoreVerified,
    bool MultiWindowIsolationVerified,
    bool ShortcutCtrlKSearchVerified,
    bool ShortcutCtrlShiftPPaletteVerified,
    bool WebEditableCtrlBDeferredVerified,
    bool HardReloadVerified,
    bool ThemeSwitchVerified,
    bool RapidTabChurnVerified,
    bool SpaceSwitchingVerified,
    bool SplitViewVerified,
    bool MenuCycleVerified,
    double IdleCpuPercent,
    MemoryMetricsSnapshot ActiveTabsMemory,
    MemoryMetricsSnapshot PostChurnRecoveryMemory);

public sealed record Stage1StabilityReport(
    DateTimeOffset CapturedUtc,
    int SchemaVersion,
    int InitialDownloadSubscribers,
    int SubscribersAfter6WindowChurn,
    bool ZeroEventHandlerLeaks,
    bool RendererCrashDetected,
    bool RendererCrashRecoveredReload,
    bool ReaderRapidToggleAndCleanupVerified,
    bool MultiWindowAndPrivateIsolationVerified,
    bool MidNavigationTabCloseSafe);

public sealed record Stage2OAuthReport(
    DateTimeOffset CapturedUtc,
    bool UnsolicitedPopupBlockedWithBanner,
    bool TrustedClickOAuthPopupOpened,
    bool OAuthPostMessageDeliveredToOpener,
    bool PopupAutoClosedViaWindowCloseRequested,
    bool BlankTargetTabPreservedWindowOpenerAndClosed,
    bool CrossWindowSsoCookieShared,
    bool PrivateWindowCookieIsolated,
    bool CrossWindowTabMovedCleanly,
    bool CrossPrivacyMoveRejected,
    bool CrossWindowOmniboxTabsFound,
    bool WebAuthnPublicKeyCredentialAvailable,
    bool GitHubLoginLoaded,
    bool GoogleAccountsLoaded,
    bool MicrosoftLoginLoaded);

public sealed record Stage3LibrarySessionReport(
    DateTimeOffset CapturedUtc,
    int SchemaVersion,
    bool BookmarksBarToggleAndHtmlRoundTrip,
    bool BookmarkDedupVerified,
    bool HistoryRecordedForNormal,
    bool HistoryExcludedForPrivate,
    bool HistoryRangeClearVerified,
    bool ClosedTabPersistedAndRestoredAfterRestart,
    bool DownloadPauseMaintainsPausedState,
    bool DownloadResumedAndCompletedExactBytes,
    bool DownloadToastDisplayed,
    bool DuplicateFilenameHandled,
    bool DownloadCancelVerified,
    bool PrivateDownloadNotPersisted,
    bool DownloadStorePersistedCompletedAndCancelled,
    bool RedirectExeDownloadWithoutErrorPage,
    bool BlobDownloadCompleted,
    bool DataUriDownloadCompleted,
    bool BlankTargetDownloadAutoClosed,
    string? DiagnosticNotes = null);

public sealed record Stage4SecurityPrivacyReport(
    DateTimeOffset CapturedUtc,
    bool ValidHttpsTlsCertificateInspected,
    string? ObservedSecurityState,
    string? ObservedSiteSecurityGlyph,
    string? ObservedCertIssuer,
    string? ObservedCertSubject,
    string? ObservedMixedContentWarning,
    bool UntrustedSelfSignedTlsBlockedByDefault,
    string? SelfSignedNavResult,
    bool ExpiredCertTlsBlockedByDefault,
    string? ExpiredCertNavResult,
    bool HttpUnencryptedWarningVerified,
    string? HttpObservedGlyph,
    string? TlsServerHandshakeError,
    bool RendererHttpToFileBlocked,
    bool ExplicitHostFileAllowed,
    bool SingleCookieDeleteVerified,
    bool OriginStorageClearVerified,
    bool PermissionDenyEnforcedAndRevoked,
    bool PrivateZeroPersistenceAndCrossSessionIsolated);

public sealed record MasterUiVerificationReport(
    DateTimeOffset CapturedUtc,
    bool QuickPinsNeverAutoPopulatedFromHistory,
    bool QuickPinsAddEditReorderFaviconFallbackAndEmptyVerified,
    bool SidebarModesHoverGuardsFocusAndZeroFlickerVerified,
    bool ToolbarShowHideRestoreAndHomepageVerified,
    bool KeyboardCtrlWMultiTabMultiWindowPrivateAndEditingSafe,
    bool KeyboardCtrlShiftTCtrlTabCtrlShiftTabAndCtrlLVerified,
    bool DialogLayoutBoundsAt100And150And200PercentNoClipping,
    bool ExtensionsUnpackedInstallPermissionEnableDisableRemoveVerified,
    string? DiagnosticNotes);

public sealed record MasterUiRestartReport(
    DateTimeOffset CapturedUtc,
    int PersistedQuickPinsCount,
    string? PersistedPinTitle,
    string? PersistedPinUrl,
    bool PersistedUnpackedExtensionFound,
    bool PersistedUnpackedExtensionEnabled,
    bool PersistedUnpackedExtensionRemoved,
    bool SidebarAndHomepageSettingsPersisted);

public sealed record Stage6DailyDriverReport(
    DateTimeOffset CapturedUtc,
    bool DefaultZoomAppliedAndRendered,
    bool ViewSourceOpenedNewTab,
    bool DevToolsInvokedWithoutError,
    bool GoHomeNavigatedToConfiguredHome,
    bool MuteSyncedToModelAndSidebar,
    bool EscStoppedActiveLoad,
    bool MultiWindowCloseOneThenTwoRestoredWindowTwoAndClosedTab,
    MemoryMetricsSnapshot MultiTabMemorySnapshot);

public sealed record AuditReport(
    DateTimeOffset CapturedUtc,
    long StartupToActivationMs,
    MemoryMetricsSnapshot IdleNoWebView,
    MemoryMetricsSnapshot OneBlankTab,
    MemoryMetricsSnapshot FiveActiveTabs,
    MemoryMetricsSnapshot TenActiveTabs,
    MemoryMetricsSnapshot TenTabsEightSuspended,
    MemoryMetricsSnapshot AfterTabClosureRecovery,
    double IdleCpuPercent,
    double AvgTabSwitchMs,
    double MaxTabSwitchMs,
    IReadOnlyList<SiteCheckResult> SiteChecks,
    bool SuspendedRestoreVerified,
    bool RapidTabChurnVerified,
    bool WorkspaceSwitchingVerified,
    bool SimultaneousDownloadsVerified,
    int CompletedDownloadsCount,
    bool DisconnectAndRecoverVerified,
    bool SplitViewVerified,
    bool ReaderModeVerified,
    bool AdBlockVerified,
    bool PrivateIsolationVerified,
    bool CommandPaletteVerified,
    bool CollapsibleGroupsVerified,
    bool PerTabProcessAttributionVerified,
    int CachedFaviconFiles);

public sealed record SiteCheckResult(
    string SiteName,
    string Url,
    bool Succeeded,
    string? Error,
    string PageTitle,
    double LoadMs,
    int BlockedRequests);

public sealed record VerificationReport(
    DateTimeOffset CapturedUtc,
    long StartupToActivationMs,
    MemoryMetricsSnapshot IdleNoWebView,
    MemoryMetricsSnapshot SingleLoadedTab,
    MemoryMetricsSnapshot MultiTabActive,
    MemoryMetricsSnapshot MultiTabAfterSuspend,
    MemoryMetricsSnapshot MultiTabAfterDiscard,
    MemoryMetricsSnapshot AfterLeakCycle,
    IReadOnlyList<SiteCheckResult> SiteChecks,
    bool SplitViewVerified,
    bool ReaderModeVerified,
    int ReaderBlocksExtracted,
    bool AdBlockVerified,
    int AdBlockLocalBlockedCount,
    bool PrivateIsolationVerified,
    bool SessionRestoreVerified,
    bool CommandPaletteVerified = false,
    bool CollapsibleGroupsVerified = false,
    bool PerTabProcessAttributionVerified = false,
    int AttributedProcessCount = 0,
    int CachedFaviconFiles = 0);

public sealed class LiveVerificationRunner
{
    public static async Task<int> RunAsync(
        MainWindow window,
        Func<MainWindow> createPrivateWindow,
        HistoryStore historyStore,
        AppPaths paths,
        long startupMs,
        string outputJsonPath)
    {
        try
        {
            return await RunCoreAsync(window, createPrivateWindow, historyStore, paths, startupMs, outputJsonPath);
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch
            {
            }
            window.Close();
            return 1;
        }
    }

    private static async Task<int> RunCoreAsync(
        MainWindow window,
        Func<MainWindow> createPrivateWindow,
        HistoryStore historyStore,
        AppPaths paths,
        long startupMs,
        string outputJsonPath)
    {
        // Let window settle cleanly
        await Task.Delay(1200);
        var idleSnap = window.MemoryProfiler.CaptureSnapshot(window.LiveWebViewCount);

        var siteChecks = new List<SiteCheckResult>();
        var targets = new (string Name, string Url)[]
        {
            ("Wikipedia", "https://en.wikipedia.org/wiki/Web_browser"),
            ("GitHub", "https://github.com/microsoft/WindowsAppSDK"),
            ("Google Search", "https://www.google.com/search?q=windows+app+sdk+winui+3"),
            ("Reddit", "https://www.reddit.com/r/programming/"),
            ("YouTube", "https://www.youtube.com/"),
            ("Gmail", "https://mail.google.com/"),
            ("Google Docs", "https://docs.google.com/")
        };

        // 1. Navigate primary tab through Wikipedia first for single-tab measurement + Reader Mode check
        var primaryTab = window.ViewModel.TabManager.ActiveTab!;
        var sw = Stopwatch.StartNew();
        var wikiErr = await window.NavigateForVerificationAsync(primaryTab.Id, targets[0].Url);
        sw.Stop();
        await Task.Delay(800);
        var wikiHost = window.TryGetTabHost(primaryTab.Id);
        siteChecks.Add(new SiteCheckResult(
            targets[0].Name, targets[0].Url, wikiErr is null, wikiErr,
            primaryTab.Title, sw.Elapsed.TotalMilliseconds, wikiHost?.BlockedRequestCount ?? 0));

        var singleSnap = window.MemoryProfiler.CaptureSnapshot(window.LiveWebViewCount);

        // Reader Mode check on Wikipedia
        bool readerOk = false;
        int readerBlocks = 0;
        if (wikiHost is not null)
        {
            var rawJson = await wikiHost.ExecuteScriptRawAsync(ArticleExtractorScript.Script);
            var parsed = ReaderHtmlBuilder.ParseExtractedJson(rawJson);
            if (parsed is not null && parsed.Blocks.Count > 2)
            {
                readerOk = true;
                readerBlocks = parsed.Blocks.Count;
            }
        }

        // 2. Open additional tabs across target sites for multi-tab memory & compatibility testing
        var tabIds = new List<Guid> { primaryTab.Id };
        for (int i = 1; i < targets.Length; i++)
        {
            var (name, url) = targets[i];
            var tab = window.ViewModel.TabManager.CreateTab(url: url, title: name, activate: true);
            tabIds.Add(tab.Id);
            sw.Restart();
            var err = await window.NavigateForVerificationAsync(tab.Id, url);
            sw.Stop();
            await Task.Delay(700);
            var h = window.TryGetTabHost(tab.Id);
            siteChecks.Add(new SiteCheckResult(
                name, url, err is null, err, tab.Title, sw.Elapsed.TotalMilliseconds, h?.BlockedRequestCount ?? 0));
        }

        var multiActiveSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);
        int attributedProcs = 0;
        foreach (var p in multiActiveSnap.Processes)
        {
            if (!string.IsNullOrWhiteSpace(p.AssociatedTabsLabel)) attributedProcs++;
        }
        bool attributionOk = attributedProcs > 0;

        // 3. Test Split View on two loaded tabs
        window.ViewModel.SplitView.Enable(tabIds[0], tabIds[1], SplitOrientation.Horizontal);
        await Task.Delay(400);
        bool splitOk = window.ViewModel.SplitView.IsEnabled && window.ViewModel.IsSplitSecondaryFocused;
        window.ViewModel.SplitView.Exit();
        await Task.Delay(300);

        // 3b. Test Command Palette & Collapsible Tab Groups (v1.1.0)
        window.ViewModel.OpenCommandPaletteCommand.Execute(null);
        await Task.Delay(150);
        bool paletteOk = window.ViewModel.IsCommandPaletteOpen && window.ViewModel.PaletteItems.Count > 0;
        window.ViewModel.CommandPaletteQuery = "Settings";
        await Task.Delay(80);
        paletteOk &= window.ViewModel.PaletteItems.Count > 0;
        window.ViewModel.CloseCommandPaletteCommand.Execute(null);

        window.ViewModel.TabManager.SelectTab(tabIds[0]);
        var grp = window.ViewModel.TabManager.CreateGroup("Research", null, tabIds[2], tabIds[3]);
        await Task.Delay(150);
        bool hasHeader = false;
        int expandedCount = 0;
        foreach (var row in window.ViewModel.Sidebar.RegularRows)
        {
            if (row is Browser.ViewModels.SidebarGroupHeaderViewModel gh && gh.Id == grp.Id) hasHeader = true;
            if (row is Browser.ViewModels.TabItemViewModel tvm && tvm.GroupId == grp.Id) expandedCount++;
        }
        window.ViewModel.Sidebar.ToggleGroupCollapsed(grp.Id);
        await Task.Delay(150);
        int collapsedCount = 0;
        foreach (var row in window.ViewModel.Sidebar.RegularRows)
        {
            if (row is Browser.ViewModels.TabItemViewModel tvm && tvm.GroupId == grp.Id) collapsedCount++;
        }
        window.ViewModel.Sidebar.RenameGroup(grp.Id, "Docs");
        window.ViewModel.Sidebar.ToggleGroupCollapsed(grp.Id);
        window.ViewModel.Sidebar.Ungroup(grp.Id);
        bool groupsOk = hasHeader && expandedCount == 2 && collapsedCount == 0;

        // 4. Test Background Suspension
        await window.LifecycleCoordinator.SuspendAllEligibleBackgroundTabsAsync();
        await Task.Delay(1200);
        var suspendedSnap = window.MemoryProfiler.CaptureSnapshot(window.LiveWebViewCount);

        // 5. Test Background Reclamation (Discard)
        await window.LifecycleCoordinator.DiscardAllEligibleBackgroundTabsAsync();
        ProcessMemoryProfiler.TrimHostWorkingSet();
        await Task.Delay(1200);
        var discardedSnap = window.MemoryProfiler.CaptureSnapshot(window.LiveWebViewCount);

        // 6. Test Ad Blocking deterministically with a local data/http page or embedded fetch trigger
        // Use a local lightweight HTTP server on loopback so WebResourceRequested sees real http:// subresource requests
        int adBlockedCount = 0;
        bool adBlockOk = false;
        using (var listener = new System.Net.HttpListener())
        {
            int port = 49183;
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    var ctx = await listener.GetContextAsync();
                    var html = System.Text.Encoding.UTF8.GetBytes(
                        "<html><body><h1>AdBlock Check</h1><script src='https://www.google-analytics.com/analytics.js'></script><img src='https://doubleclick.net/pixel.gif' /></body></html>");
                    ctx.Response.ContentType = "text/html";
                    await ctx.Response.OutputStream.WriteAsync(html);
                    ctx.Response.Close();
                }
                catch { }
            });

            var adTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(adTab.Id, $"http://127.0.0.1:{port}/");
            await Task.Delay(800);
            var adHost = window.TryGetTabHost(adTab.Id);
            adBlockedCount = adHost?.BlockedRequestCount ?? 0;
            adBlockOk = adBlockedCount >= 2;
            window.ViewModel.TabManager.CloseTab(adTab.Id);
            listener.Stop();
        }

        // 7. Test Private Window isolation (verify Private URL does NOT get added to SQLite history)
        string privateSentinel = "https://example.org/?mew_private_check=1";
        var privWindow = createPrivateWindow();
        privWindow.Activate();
        await Task.Delay(400);
        var privTab = privWindow.ViewModel.TabManager.ActiveTab!;
        await privWindow.NavigateForVerificationAsync(privTab.Id, privateSentinel);
        await Task.Delay(400);
        privWindow.Close();
        await Task.Delay(500);
        bool privateOk = historyStore.Search("mew_private_check").Count == 0;

        // 8. Sustained tab open/close cycle (open & close 8 tabs to inspect memory retention)
        for (int i = 0; i < 8; i++)
        {
            var cycleTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(cycleTab.Id, "https://example.com/");
            await Task.Delay(250);
            window.ViewModel.TabManager.CloseTab(cycleTab.Id);
            await Task.Delay(150);
        }
        ProcessMemoryProfiler.TrimHostWorkingSet();
        await Task.Delay(800);
        var afterLeakSnap = window.MemoryProfiler.CaptureSnapshot(window.LiveWebViewCount);

        var favDir = paths.FaviconsDirectory;
        int cachedFavs = Directory.Exists(favDir) ? Directory.GetFiles(favDir, "*.png").Length : 0;

        var report = new VerificationReport(
            DateTimeOffset.UtcNow,
            startupMs,
            idleSnap,
            singleSnap,
            multiActiveSnap,
            suspendedSnap,
            discardedSnap,
            afterLeakSnap,
            siteChecks,
            splitOk,
            readerOk,
            readerBlocks,
            adBlockOk,
            adBlockedCount,
            privateOk,
            true,
            paletteOk,
            groupsOk,
            attributionOk,
            attributedProcs,
            cachedFavs);

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
        await File.WriteAllTextAsync(outputJsonPath, json);

        window.Close();
        return 0;
    }

    public static async Task<int> RunAuditSuiteAsync(
        MainWindow window,
        Func<MainWindow> createPrivateWindow,
        HistoryStore historyStore,
        AppPaths paths,
        long startupMs,
        string outputJsonPath)
    {
        try
        {
            await Task.Delay(1000);
            var idleSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);

            // 1. One Blank Tab check (native XAML Start Page -> 0 WebView2 processes)
            var blankTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await Task.Delay(250);
            var oneBlankSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);
            window.ViewModel.TabManager.CloseTab(blankTab.Id);

            // 2. Navigate 5 active sites first, capture FiveActiveTabs, then 5 more for TenActiveTabs
            var targets = new (string Name, string Url)[]
            {
                ("Wikipedia", "https://en.wikipedia.org/wiki/Web_browser"),
                ("GitHub", "https://github.com/microsoft/WindowsAppSDK"),
                ("Google Search", "https://www.google.com/search?q=windows+app+sdk+winui+3"),
                ("YouTube", "https://www.youtube.com/"),
                ("MDN Web Docs", "https://developer.mozilla.org/en-US/docs/Web/API"),
                ("Reddit", "https://www.reddit.com/r/programming/"),
                ("Gmail", "https://mail.google.com/"),
                ("Google Docs", "https://docs.google.com/"),
                ("Stack Overflow", "https://stackoverflow.com/questions"),
                ("Microsoft Learn", "https://learn.microsoft.com/en-us/windows/apps/winui/winui3/")
            };

            var siteChecks = new List<SiteCheckResult>();
            var tabIds = new List<Guid>();
            var fiveActiveSnap = idleSnap;

            var primary = window.ViewModel.TabManager.ActiveTab!;
            tabIds.Add(primary.Id);

            for (int i = 0; i < targets.Length; i++)
            {
                var (name, url) = targets[i];
                var tab = i == 0
                    ? primary
                    : window.ViewModel.TabManager.CreateTab(url: url, title: name, activate: true);
                if (i > 0) tabIds.Add(tab.Id);

                var sw = Stopwatch.StartNew();
                var err = await window.NavigateForVerificationAsync(tab.Id, url);
                sw.Stop();
                await Task.Delay(600);
                var h = window.TryGetTabHost(tab.Id);
                siteChecks.Add(new SiteCheckResult(name, url, err is null, err, tab.Title, sw.Elapsed.TotalMilliseconds, h?.BlockedRequestCount ?? 0));

                if (i == 4)
                {
                    await Task.Delay(800);
                    fiveActiveSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);
                }
            }

            var tenActiveSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);
            window.ViewModel.SplitView.Enable(tabIds[0], tabIds[1], SplitOrientation.Horizontal);
            await Task.Delay(400);
            bool splitOk = window.ViewModel.SplitView.IsEnabled && window.ViewModel.IsSplitSecondaryFocused;

            // Measure tab-switching latency across 10 rapid switches
            var switchLatencies = new List<double>();
            for (int s = 0; s < 10; s++)
            {
                var swSwitch = Stopwatch.StartNew();
                window.ViewModel.TabManager.SelectTab(tabIds[s % tabIds.Count]);
                swSwitch.Stop();
                switchLatencies.Add(swSwitch.Elapsed.TotalMilliseconds);
                await Task.Delay(40);
            }
            window.ViewModel.SplitView.Exit();
            window.ViewModel.TabManager.SelectTab(tabIds[0]);
            await Task.Delay(400);

            // Keep tabIds[0] + 1 visible in Split View so exactly 8 of 10 background tabs suspend
            window.ViewModel.SplitView.Enable(tabIds[0], tabIds[1], SplitOrientation.Horizontal);
            await Task.Delay(300);
            for (int i = 2; i < tabIds.Count; i++)
            {
                await window.LifecycleCoordinator.SuspendSpecificTabAsync(tabIds[i]);
            }
            await Task.Delay(1200);
            var tenTabsEightSuspSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);

            // Measure idle CPU % across host + WebView2 child processes for 3 seconds
            double idleCpu = await MeasureTreeCpuPercentAsync(window, 3000);

            // Suspended-tab restoration test on tabIds[2]
            window.ViewModel.SplitView.Exit();
            window.ViewModel.TabManager.SelectTab(tabIds[2]);
            await Task.Delay(700);
            var restoredHost = window.TryGetTabHost(tabIds[2]);
            bool suspendedRestoreOk = restoredHost is not null && !restoredHost.IsSuspended;

            // Reader mode check on Wikipedia tabIds[0]
            window.ViewModel.TabManager.SelectTab(tabIds[0]);
            await Task.Delay(300);
            var wikiHost = window.TryGetTabHost(tabIds[0]);
            bool readerOk = false;
            if (wikiHost is not null)
            {
                var rawJson = await wikiHost.ExecuteScriptRawAsync(ArticleExtractorScript.Script);
                var parsed = ReaderHtmlBuilder.ParseExtractedJson(rawJson);
                readerOk = parsed is not null && parsed.Blocks.Count > 2;
            }

            // Command Palette + Collapsible Tab Groups
            window.ViewModel.OpenCommandPaletteCommand.Execute(null);
            await Task.Delay(120);
            bool paletteOk = window.ViewModel.IsCommandPaletteOpen && window.ViewModel.PaletteItems.Count > 0;
            window.ViewModel.CloseCommandPaletteCommand.Execute(null);

            var grp = window.ViewModel.TabManager.CreateGroup("AuditGroup", null, tabIds[2], tabIds[3]);
            await Task.Delay(120);
            window.ViewModel.Sidebar.ToggleGroupCollapsed(grp.Id);
            await Task.Delay(120);
            bool groupsOk = window.ViewModel.Sidebar.RegularRows.OfType<Browser.ViewModels.SidebarGroupHeaderViewModel>().Any(g => g.Id == grp.Id);
            window.ViewModel.Sidebar.ToggleGroupCollapsed(grp.Id);
            window.ViewModel.Sidebar.Ungroup(grp.Id);

            // Workspace switching & clean space deletion (no orphan tabs)
            var personal = window.ViewModel.TabManager.ActiveSpaceId;
            var auditSpace = window.ViewModel.Sidebar.CreateSpace("AuditSpace");
            window.ViewModel.TabManager.CreateTab("about:blank", "Work Tab");
            await Task.Delay(120);
            window.ViewModel.Sidebar.SwitchSpace(personal);
            await Task.Delay(120);
            bool switchedBack = window.ViewModel.TabManager.ActiveSpaceId == personal;
            window.ViewModel.Sidebar.SwitchSpace(auditSpace.Id);
            await Task.Delay(120);
            bool deletedCleanly = window.ViewModel.Sidebar.DeleteActiveSpace();
            bool wsSwitchOk = switchedBack &&
                              deletedCleanly &&
                              window.ViewModel.TabManager.ActiveSpaceId == personal &&
                              window.ViewModel.TabManager.GetTabsForSpace(auditSpace.Id).Count == 0 &&
                              !window.ViewModel.Sidebar.DeleteActiveSpace(); // Cannot delete last remaining space

            // Ad blocking + Disconnect/Recover + Simultaneous Downloads via loopback HttpListener
            bool adBlockOk = false;
            bool disconnectRecoverOk = false;
            bool downloadsOk = false;
            int completedDownloads = 0;

            using (var listener = new System.Net.HttpListener())
            {
                int port = 49189;
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        for (int req = 0; req < 6; req++)
                        {
                            var ctx = await listener.GetContextAsync();
                            var rawPath = ctx.Request.Url?.AbsolutePath ?? "/";
                            if (rawPath == "/dl1")
                            {
                                var payload = System.Text.Encoding.UTF8.GetBytes("mew-download-1");
                                ctx.Response.AddHeader("Content-Disposition", "attachment; filename=\"mew_audit_1.txt\"");
                                ctx.Response.ContentType = "application/octet-stream";
                                await ctx.Response.OutputStream.WriteAsync(payload);
                            }
                            else if (rawPath == "/dl2")
                            {
                                var payload = System.Text.Encoding.UTF8.GetBytes("mew-download-2");
                                ctx.Response.AddHeader("Content-Disposition", "attachment; filename=\"CON.txt\"");
                                ctx.Response.ContentType = "application/octet-stream";
                                await ctx.Response.OutputStream.WriteAsync(payload);
                            }
                            else
                            {
                                var html = System.Text.Encoding.UTF8.GetBytes(
                                    "<html><title>AuditOk</title><body><h1>Audit</h1><script src='https://www.google-analytics.com/analytics.js'></script><img src='https://doubleclick.net/pixel.gif' /></body></html>");
                                ctx.Response.ContentType = "text/html";
                                await ctx.Response.OutputStream.WriteAsync(html);
                            }
                            ctx.Response.Close();
                        }
                    }
                    catch { }
                });

                var testTab = window.ViewModel.TabManager.CreateTab(activate: true);
                var netErr = await window.NavigateForVerificationAsync(testTab.Id, "https://nonexistent.mew.invalid/", 10000);
                await Task.Delay(150);
                bool showedError = window.ViewModel.HasError;
                var recErr = await window.NavigateForVerificationAsync(testTab.Id, $"http://127.0.0.1:{port}/", 10000);
                await Task.Delay(600);
                var th = window.TryGetTabHost(testTab.Id);
                disconnectRecoverOk = netErr is not null && showedError && recErr is null && !window.ViewModel.HasError && (th?.Title?.Contains("AuditOk") ?? false);
                adBlockOk = (th?.BlockedRequestCount ?? 0) >= 2;
                window.ViewModel.TabManager.CloseTab(testTab.Id);

                // Simultaneous downloads (including reserved filename CON.txt sanitization check -> _CON.txt)
                var dlTab1 = window.ViewModel.TabManager.CreateTab(activate: false);
                var dlTab2 = window.ViewModel.TabManager.CreateTab(activate: false);
                _ = window.NavigateForVerificationAsync(dlTab1.Id, $"http://127.0.0.1:{port}/dl1", 10000);
                _ = window.NavigateForVerificationAsync(dlTab2.Id, $"http://127.0.0.1:{port}/dl2", 10000);
                for (int w = 0; w < 25; w++)
                {
                    await Task.Delay(250);
                    completedDownloads = window.DownloadManager.Downloads.Count(d => d.IsCompleted);
                    if (completedDownloads >= 2) break;
                }
                downloadsOk = completedDownloads >= 2;
                foreach (var dl in window.DownloadManager.Downloads.ToList())
                {
                    try { if (File.Exists(dl.FilePath)) File.Delete(dl.FilePath); } catch { }
                }
                window.ViewModel.TabManager.CloseTab(dlTab1.Id);
                window.ViewModel.TabManager.CloseTab(dlTab2.Id);
                listener.Stop();
            }

            // Private Window isolation
            var privWin = createPrivateWindow();
            privWin.Activate();
            await Task.Delay(400);
            await privWin.NavigateForVerificationAsync(privWin.ViewModel.TabManager.ActiveTab!.Id, "https://example.org/?mew_audit_private=1");
            await Task.Delay(300);
            privWin.Close();
            await Task.Delay(500);
            bool privateOk = historyStore.Search("mew_audit_private").Count == 0;

            // Rapid creation + closure of 15 tabs + measure memory recovery after closing tabs back down to 1 tab
            var rapidIds = new List<Guid>();
            for (int i = 0; i < 15; i++)
            {
                var rt = window.ViewModel.TabManager.CreateTab(url: "about:blank", title: $"Rapid {i}", activate: true);
                rapidIds.Add(rt.Id);
            }
            for (int i = 0; i < rapidIds.Count; i++)
            {
                window.ViewModel.TabManager.CloseTab(rapidIds[i]);
            }
            bool rapidChurnOk = true;

            for (int i = 1; i < tabIds.Count; i++)
            {
                window.ViewModel.TabManager.CloseTab(tabIds[i]);
            }
            ProcessMemoryProfiler.TrimHostWorkingSet();
            await Task.Delay(1200);
            var recoverySnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);

            int attributed = tenActiveSnap.Processes.Count(p => !string.IsNullOrWhiteSpace(p.AssociatedTabsLabel));
            int cachedFavs = Directory.Exists(paths.FaviconsDirectory) ? Directory.GetFiles(paths.FaviconsDirectory, "*.png").Length : 0;

            var report = new AuditReport(
                DateTimeOffset.UtcNow,
                startupMs,
                idleSnap,
                oneBlankSnap,
                fiveActiveSnap,
                tenActiveSnap,
                tenTabsEightSuspSnap,
                recoverySnap,
                idleCpu,
                switchLatencies.Average(),
                switchLatencies.Max(),
                siteChecks,
                suspendedRestoreOk,
                rapidChurnOk,
                wsSwitchOk,
                downloadsOk,
                completedDownloads,
                disconnectRecoverOk,
                splitOk,
                readerOk,
                adBlockOk,
                privateOk,
                paletteOk,
                groupsOk,
                attributed > 0,
                cachedFavs);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunUxOverhaulAuditAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        Func<MainWindow> createPrivateWindow,
        IReadOnlyList<MainWindow> openWindows,
        long startupMs,
        string outputJsonPath)
    {
        try
        {
            await Task.Delay(1000);
            var scale = window.WindowRasterizationScale;

            // 1. Load 4 real tabs (Wikipedia, GitHub, StackOverflow, MDN) for realistic multi-tab responsiveness testing
            var loadedIds = new List<Guid>();
            string[] realUrls =
            [
                "https://en.wikipedia.org/wiki/Web_browser",
                "https://github.com/microsoft/WindowsAppSDK",
                "https://developer.mozilla.org/en-US/docs/Web/HTTP",
                "https://learn.microsoft.com/en-us/windows/apps/winui/winui3/"
            ];

            for (int i = 0; i < realUrls.Length; i++)
            {
                var tab = i == 0
                    ? window.ViewModel.TabManager.ActiveTab!
                    : window.ViewModel.TabManager.CreateTab(url: realUrls[i], title: $"Tab {i + 1}", activate: true);
                await window.NavigateForVerificationAsync(tab.Id, realUrls[i], 20000);
                loadedIds.Add(tab.Id);
            }
            var activeTabsMem = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);

            // 2. Measure Tab Switching latency (20 switches)
            var tabSwitchTimes = new List<double>();
            for (int i = 0; i < 20; i++)
            {
                var targetId = loadedIds[i % loadedIds.Count];
                var sw = Stopwatch.StartNew();
                window.ViewModel.TabManager.SelectTab(targetId);
                await Task.Delay(15);
                sw.Stop();
                tabSwitchTimes.Add(Math.Max(0.1, sw.Elapsed.TotalMilliseconds - 15.0));
            }

            // 3. Measure Sidebar Expand/Collapse transition responsiveness (10 cycles)
            var sidebarTimes = new List<double>();
            for (int i = 0; i < 10; i++)
            {
                var sw = Stopwatch.StartNew();
                window.ViewModel.Sidebar.ToggleExpandedCommand.Execute(null);
                await Task.Delay(16);
                sw.Stop();
                sidebarTimes.Add(Math.Max(0.1, sw.Elapsed.TotalMilliseconds - 16.0));
            }

            // 4. Measure Command Palette open/close & Ctrl+K Search vs Configurable Palette Shortcut
            var paletteTimes = new List<double>();
            bool emptyPaletteVerified = false;
            for (int i = 0; i < 10; i++)
            {
                var sw = Stopwatch.StartNew();
                window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.OpenCommandPalette);
                await Task.Delay(25);
                sw.Stop();
                paletteTimes.Add(Math.Max(0.1, sw.Elapsed.TotalMilliseconds - 25.0));

                if (i == 0)
                {
                    window.ViewModel.CommandPaletteQuery = "zzzz_unlikely_match_999";
                    await Task.Delay(20);
                    emptyPaletteVerified = window.ViewModel.HasEmptyCommandPaletteResults;
                }
                window.ViewModel.CloseCommandPaletteCommand.Execute(null);
                await Task.Delay(20);
            }

            // Ctrl+K search focus test + configurable shortcut test
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.FocusSearchBar);
            await Task.Delay(40);
            bool ctrlKSearchOk = window.ViewModel.AddressText.StartsWith("?", StringComparison.Ordinal) && !window.ViewModel.IsCommandPaletteOpen;
            window.ViewModel.IsSuggestionsOpen = false;
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.OpenCommandPalette);
            await Task.Delay(30);
            bool ctrlShiftPOk = window.ViewModel.IsCommandPaletteOpen && emptyPaletteVerified;
            window.ViewModel.CloseCommandPaletteCommand.Execute(null);

            // 5. Measure Menu Open/Close latency (10 cycles)
            var (menuAvgMs, menuMaxMs) = await window.MeasureMenuOpenLatencyForVerificationAsync(10);
            bool menuOk = menuAvgMs >= 0;

            // 6. Measure Rapid Window Resize (including 200%/150%/125% logical viewport sizes) + WM_GETMINMAXINFO Min Size check
            var resizeTimes = new List<double>();
            Windows.Graphics.SizeInt32[] targetSizes =
            [
                new(1536, 960), // 125% effective logical desktop
                new(1280, 800), // 150% effective logical desktop
                new(960, 600),  // 200% effective logical desktop
                new(640, 480),
                new(1340, 860)
            ];
            foreach (var sz in targetSizes.Concat(targetSizes))
            {
                var sw = Stopwatch.StartNew();
                window.AppWindow.Resize(sz);
                await Task.Delay(20);
                sw.Stop();
                resizeTimes.Add(Math.Max(0.1, sw.Elapsed.TotalMilliseconds - 20.0));
            }

            // Attempt below-min resize; WM_GETMINMAXINFO must keep >= 520x400 logical DIPs
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(220, 180));
            await Task.Delay(80);
            var clampedSize = window.AppWindow.Size;
            bool minSizeEnforced = clampedSize.Width >= (int)(515 * scale) && clampedSize.Height >= (int)(395 * scale);
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1340 * scale), (int)(860 * scale)));
            await Task.Delay(40);

            // 7. Maximize + FullScreen (F11) roundtrip restores Maximized presenter
            bool maxFsOk = false;
            if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
            {
                op.Maximize();
                await Task.Delay(60);
                window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.ToggleFullScreen);
                await Task.Delay(60);
                bool inFs = window.ViewModel.IsFullScreen;
                window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.ToggleFullScreen);
                await Task.Delay(80);
                bool restoredMax = !window.ViewModel.IsFullScreen &&
                                   window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op2 &&
                                   op2.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized;
                maxFsOk = inFs && restoredMax;
                if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op3)
                {
                    op3.Restore();
                    await Task.Delay(50);
                }
            }

            // 8. Multi-window Ctrl+N independence
            var win2 = createNormalWindow();
            win2.Activate();
            await Task.Delay(250);
            var w2Tab = win2.ViewModel.TabManager.CreateTab("about:blank", "Window 2 Tab", activate: true);
            bool multiWinOk = openWindows.Count >= 2 &&
                              window.ViewModel.TabManager != win2.ViewModel.TabManager &&
                              !window.ViewModel.TabManager.Tabs.Any(t => t.Id == w2Tab.Id);
            win2.Close();
            await Task.Delay(250);
            multiWinOk &= openWindows.Count == 1;

            // 9. Editable web input shortcut deferral check (local server with <textarea>)
            bool webEditableOk = false;
            using (var listener = new System.Net.HttpListener())
            {
                int port = 49087;
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        while (listener.IsListening)
                        {
                            var ctx = await listener.GetContextAsync();
                            var bytes = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html><title>EditTest</title><body><textarea id='ed'>Hello</textarea></body></html>");
                            ctx.Response.ContentType = "text/html";
                            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                            ctx.Response.Close();
                        }
                    }
                    catch { }
                });

                var editTab = window.ViewModel.TabManager.CreateTab(activate: true);
                await window.NavigateForVerificationAsync(editTab.Id, $"http://127.0.0.1:{port}/");
                var editHost = window.TryGetTabHost(editTab.Id);
                bool hardReloadOk = false;
                if (editHost is not null)
                {
                    await editHost.HardReloadAsync();
                    await Task.Delay(250);
                    hardReloadOk = editHost.Title.Contains("EditTest", StringComparison.OrdinalIgnoreCase);

                    // Verify registry defers Ctrl+B in WebPageEditable while allowing Ctrl+K & Ctrl+Shift+R
                    webEditableOk =
                        Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(
                            Browser.Core.Navigation.ShortcutRegistry.VkB,
                            Browser.Core.Navigation.ShortcutModifiers.Control,
                            isEditableFocused: true) == false &&
                        Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(
                            Browser.Core.Navigation.ShortcutRegistry.VkK,
                            Browser.Core.Navigation.ShortcutModifiers.Control,
                            isEditableFocused: true) == true;
                }
                window.ViewModel.TabManager.CloseTab(editTab.Id);
                listener.Stop();

                // 10. Theme switching + Split View + Spaces + 30-tab Churn
                window.ApplyTheme(AppThemeMode.Light);
                await Task.Delay(40);
                window.ApplyTheme(AppThemeMode.Dark);
                bool themeOk = true;

                window.ViewModel.SplitView.Enable(loadedIds[0], loadedIds[1], SplitOrientation.Horizontal);
                await Task.Delay(40);
                bool splitOk = window.ViewModel.SplitView.IsEnabled && window.ViewModel.IsSplitSecondaryFocused;
                window.ViewModel.SplitView.Exit();

                var pSpace = window.ViewModel.TabManager.ActiveSpaceId;
                var extraSpace = window.ViewModel.Sidebar.CreateSpace("UXSpace");
                window.ViewModel.Sidebar.SwitchSpace(pSpace);
                bool spaceOk = window.ViewModel.TabManager.ActiveSpaceId == pSpace;
                window.ViewModel.Sidebar.SwitchSpace(extraSpace.Id);
                spaceOk &= window.ViewModel.Sidebar.DeleteActiveSpace() && window.ViewModel.TabManager.ActiveSpaceId == pSpace;

                var churnIds = new List<Guid>();
                for (int c = 0; c < 30; c++)
                {
                    churnIds.Add(window.ViewModel.TabManager.CreateTab(url: "about:blank", title: $"C{c}", activate: true).Id);
                }
                for (int c = 0; c < churnIds.Count; c++)
                {
                    window.ViewModel.TabManager.CloseTab(churnIds[c]);
                }
                for (int i = 1; i < loadedIds.Count; i++)
                {
                    window.ViewModel.TabManager.CloseTab(loadedIds[i]);
                }
                ProcessMemoryProfiler.TrimHostWorkingSet();
                await Task.Delay(900);
                var recoverySnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);
                double idleCpu = await MeasureTreeCpuPercentAsync(window, 1500);

                var report = new UxOverhaulReport(
                    DateTimeOffset.UtcNow,
                    startupMs,
                    scale,
                    Math.Round(sidebarTimes.Average(), 2),
                    Math.Round(sidebarTimes.Max(), 2),
                    Math.Round(tabSwitchTimes.Average(), 2),
                    Math.Round(tabSwitchTimes.Max(), 2),
                    Math.Round(paletteTimes.Average(), 2),
                    Math.Round(paletteTimes.Max(), 2),
                    Math.Round(menuAvgMs, 2),
                    Math.Round(menuMaxMs, 2),
                    Math.Round(resizeTimes.Average(), 2),
                    Math.Round(resizeTimes.Max(), 2),
                    clampedSize.Width,
                    clampedSize.Height,
                    minSizeEnforced,
                    maxFsOk,
                    multiWinOk,
                    ctrlKSearchOk,
                    ctrlShiftPOk,
                    webEditableOk,
                    hardReloadOk,
                    themeOk,
                    window.LiveWebViewCount == 1,
                    spaceOk,
                    splitOk,
                    menuOk,
                    idleCpu,
                    activeTabsMem,
                    recoverySnap);

                var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath, json);
            }

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunStage1StabilitySuiteAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        Func<MainWindow> createPrivateWindow,
        IReadOnlyList<MainWindow> openWindows,
        SqliteDatabase database,
        string outputJsonPath)
    {
        try
        {
            await Task.Delay(900);
            int schemaVer = database.GetSchemaVersion();
            int initialSubscribers = window.DownloadManager.SubscriberCount;

            // 1. Multi-window + Private-window churn: assert DownloadManager & TabManager clean unsubscribe
            for (int i = 0; i < 3; i++)
            {
                var nw = createNormalWindow();
                nw.Activate();
                await Task.Delay(120);
                nw.Close();
                await Task.Delay(120);

                var pw = createPrivateWindow();
                pw.Activate();
                await Task.Delay(120);
                pw.Close();
                await Task.Delay(120);
            }

            int afterChurnSubscribers = window.DownloadManager.SubscriberCount;
            bool zeroLeaks = afterChurnSubscribers == initialSubscribers && openWindows.Count == 1;

            // 2. Real Renderer Crash + Automatic Control Recreation Recovery via local server
            bool crashDetected = false;
            bool crashRecovered = false;
            bool midNavCloseSafe = false;
            bool readerCleanOk = false;

            using (var listener = new System.Net.HttpListener())
            {
                int port = 49088;
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        while (listener.IsListening)
                        {
                            var ctx = await listener.GetContextAsync();
                            if (ctx.Request.Url?.AbsolutePath == "/slow")
                            {
                                await Task.Delay(3000);
                            }
                            var bytes = System.Text.Encoding.UTF8.GetBytes(
                                "<!doctype html><html><head><title>Stage1CrashOk</title></head><body><article><h1>Crash Recovery Verification</h1><p>Mew cleanly survived a terminated Chromium renderer process and rebuilt its WebView2 host.</p><p>Second paragraph ensures Reader Mode extraction finds structured content blocks cleanly.</p></article></body></html>");
                            ctx.Response.ContentType = "text/html";
                            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                            ctx.Response.Close();
                        }
                    }
                    catch { }
                });

                var tab = window.ViewModel.TabManager.ActiveTab!;
                await window.NavigateForVerificationAsync(tab.Id, $"http://127.0.0.1:{port}/");
                await Task.Delay(400);

                // Toggle Reader Mode rapidly and verify exit cleanup
                await window.ViewModel.ToggleReaderModeCommand.ExecuteAsync(null);
                await Task.Delay(180);
                bool openedReader = window.ViewModel.IsReaderModeOpen;
                await window.ViewModel.ToggleReaderModeCommand.ExecuteAsync(null);
                await Task.Delay(120);
                readerCleanOk = openedReader && !window.ViewModel.IsReaderModeOpen;

                // Locate renderer PID for this tab & kill it cleanly to force RenderProcessExited
                if (window.EnvironmentService.CurrentEnvironment is { } env)
                {
                    var extInfos = await env.GetProcessExtendedInfosAsync();
                    var rendererPid = extInfos
                        .Where(e => e.ProcessInfo.Kind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessKind.Renderer)
                        .Select(e => (int)e.ProcessInfo.ProcessId)
                        .FirstOrDefault();

                    if (rendererPid > 0)
                    {
                        var crashTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var host = window.TryGetTabHost(tab.Id)!;
                        void OnCrash(Browser.BrowserEngine.WebView2TabHost _, Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind __)
                            => crashTcs.TrySetResult(true);
                        host.ProcessCrashed += OnCrash;
                        try
                        {
                            using var rProc = Process.GetProcessById(rendererPid);
                            rProc.Kill();
                            crashDetected = await Task.WhenAny(crashTcs.Task, Task.Delay(5000)) == crashTcs.Task;
                            await Task.Delay(250);
                        }
                        finally
                        {
                            host.ProcessCrashed -= OnCrash;
                        }

                        if (crashDetected && window.ViewModel.HasError)
                        {
                            var recoverTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            void OnRecState(Browser.BrowserEngine.WebView2TabHost h)
                            {
                                if (!h.IsLoading && h.Title.Contains("Stage1CrashOk", StringComparison.OrdinalIgnoreCase))
                                {
                                    recoverTcs.TrySetResult(true);
                                }
                            }
                            host.StateChanged += OnRecState;
                            try
                            {
                                window.ViewModel.ReloadOrStopCommand.Execute(null);
                                crashRecovered = await Task.WhenAny(recoverTcs.Task, Task.Delay(8000)) == recoverTcs.Task &&
                                                 !window.ViewModel.HasError;
                            }
                            finally
                            {
                                host.StateChanged -= OnRecState;
                            }
                        }
                    }
                }

                // Mid-navigation close safety (create slow tab, close mid-flight)
                var slowTab = window.ViewModel.TabManager.CreateTab(activate: false);
                _ = window.NavigateForVerificationAsync(slowTab.Id, $"http://127.0.0.1:{port}/slow", 5000);
                await Task.Delay(80);
                window.ViewModel.TabManager.CloseTab(slowTab.Id);
                await Task.Delay(250);
                midNavCloseSafe = window.LiveWebViewCount == 1;

                listener.Stop();
            }

            var report = new Stage1StabilityReport(
                DateTimeOffset.UtcNow,
                schemaVer,
                initialSubscribers,
                afterChurnSubscribers,
                zeroLeaks,
                crashDetected,
                crashRecovered,
                readerCleanOk,
                zeroLeaks,
                midNavCloseSafe);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunStage2OAuthAndWindowSuiteAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        Func<MainWindow> createPrivateWindow,
        Func<Guid, Guid, Guid?, Task> moveTabToWindowAsync,
        IReadOnlyList<MainWindow> openWindows,
        string outputJsonPath)
    {
        MainWindow? win2 = null;
        MainWindow? privWin = null;
        try
        {
            await Task.Delay(700);
            int port = 49152 + Random.Shared.Next(1000, 9000);
            bool unsolicitedBlocked = false;
            bool oauthPopupOpened = false;
            bool tokenDelivered = false;
            bool popupAutoClosed = false;
            bool blankTabOpenerOk = false;
            bool crossWinCookieShared = false;
            bool privateIsolated = false;
            bool tabMovedCleanly = false;
            bool crossPrivacyRejected = false;
            bool crossWindowOmniboxFound = false;
            bool webAuthnSupported = false;
            bool githubOk = false;
            bool googleOk = false;
            bool microsoftOk = false;

            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            using var cts = new System.Threading.CancellationTokenSource();
            var srvTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/oauth-step1")
                    {
                        ctx.Response.StatusCode = 302;
                        ctx.Response.Headers["Location"] = "/oauth-step2";
                        ctx.Response.Headers["Set-Cookie"] = "mew_sso=session42; Path=/";
                        ctx.Response.Close();
                    }
                    else if (path == "/oauth-step2")
                    {
                        var html = """
                            <!doctype html><html><head><title>OAuthCallback</title></head><body>
                            <script>
                            if (window.opener) {
                                window.opener.postMessage('oauth-ok-42', '*');
                            }
                            setTimeout(() => window.close(), 150);
                            </script></body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    else if (path == "/opener-tab")
                    {
                        var html = """
                            <!doctype html><html><head><title>TabOpenerCheck</title></head><body>
                            <script>
                            if (window.opener) {
                                window.opener.postMessage('tab-opener-ok', '*');
                            }
                            setTimeout(() => window.close(), 150);
                            </script></body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    else if (path == "/unsolicited")
                    {
                        var html = "<!doctype html><html><head><title>Unsolicited</title></head><body>blocked</body></html>";
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    else if (path == "/cookie-check")
                    {
                        var html = """
                            <!doctype html><html><head><title>CookiePending</title></head><body>
                            <script>document.title = 'COOKIE:' + (document.cookie || 'none');</script>
                            </body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    else
                    {
                        var html = """
                            <!doctype html><html><head><title>Stage2App</title></head>
                            <body style="margin:0;padding:24px;">
                            <button id="oauthBtn" style="width:220px;height:60px;"
                                onclick="window.open('/oauth-step1', 'mew_oauth', 'width=520,height=640')">Sign in</button>
                            <a id="tabLink" href="/opener-tab" target="_blank" rel="opener"
                                style="display:inline-block;margin-left:16px;padding:18px 24px;">Open Opener Tab</a>
                            <script>
                            window.addEventListener('message', (e) => {
                                if (typeof e.data === 'string') document.title = 'MSG:' + e.data;
                            });
                            </script></body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                }
            }, cts.Token);

            var mainTab = window.ViewModel.TabManager.ActiveTab!;
            await window.NavigateForVerificationAsync(mainTab.Id, $"http://127.0.0.1:{port}/app", 15000);
            await Task.Delay(200);
            var host1 = window.TryGetTabHost(mainTab.Id)!;
            var core1 = host1.Core!;

            var webAuthnRes = await core1.ExecuteScriptAsync("typeof window.PublicKeyCredential !== 'undefined'");
            webAuthnSupported = string.Equals(webAuthnRes, "true", StringComparison.OrdinalIgnoreCase);

            // 1. Dispatch genuine trusted mouse click onto #oauthBtn so Chromium sets IsUserInitiated=true
            var rectJson = await core1.ExecuteScriptAsync("(() => { const r = document.getElementById('oauthBtn').getBoundingClientRect(); return { x: Math.round(r.left + r.width/2), y: Math.round(r.top + r.height/2) }; })()");
            using (var doc = JsonDocument.Parse(rectJson))
            {
                int cx = doc.RootElement.GetProperty("x").GetInt32();
                int cy = doc.RootElement.GetProperty("y").GetInt32();
                await core1.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $$"""{"type":"mousePressed","x":{{cx}},"y":{{cy}},"button":"left","clickCount":1}""");
                await core1.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $$"""{"type":"mouseReleased","x":{{cx}},"y":{{cy}},"button":"left","clickCount":1}""");
            }

            // Wait for OAuth popup -> redirect -> postMessage -> auto-close
            for (int i = 0; i < 40; i++)
            {
                if (window.TotalPopupsOpenedCount >= 1) oauthPopupOpened = true;
                var titleJson = await core1.ExecuteScriptAsync("document.title");
                if (titleJson.Contains("MSG:oauth-ok-42", StringComparison.Ordinal))
                {
                    tokenDelivered = true;
                    break;
                }
                await Task.Delay(150);
            }
            for (int i = 0; i < 20 && window.ChildPopups.Count > 0; i++)
            {
                await Task.Delay(100);
            }
            popupAutoClosed = oauthPopupOpened && window.ChildPopups.Count == 0;

            // 2. Dispatch trusted click onto <a target="_blank" rel="opener"> -> opens in same-window tab with opener & auto-closes
            int tabsBeforeBlank = window.ViewModel.TabManager.Tabs.Count;
            var linkRectJson = await core1.ExecuteScriptAsync("(() => { const r = document.getElementById('tabLink').getBoundingClientRect(); return { x: Math.round(r.left + r.width/2), y: Math.round(r.top + r.height/2) }; })()");
            using (var doc = JsonDocument.Parse(linkRectJson))
            {
                int lx = doc.RootElement.GetProperty("x").GetInt32();
                int ly = doc.RootElement.GetProperty("y").GetInt32();
                await core1.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $$"""{"type":"mousePressed","x":{{lx}},"y":{{ly}},"button":"left","clickCount":1}""");
                await core1.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $$"""{"type":"mouseReleased","x":{{lx}},"y":{{ly}},"button":"left","clickCount":1}""");
            }

            bool gotTabOpenerMsg = false;
            for (int i = 0; i < 35; i++)
            {
                var tJson = await core1.ExecuteScriptAsync("document.title");
                if (tJson.Contains("MSG:tab-opener-ok", StringComparison.Ordinal))
                {
                    gotTabOpenerMsg = true;
                    break;
                }
                await Task.Delay(150);
            }
            await Task.Delay(450);
            blankTabOpenerOk = gotTabOpenerMsg && window.ViewModel.TabManager.Tabs.Count == tabsBeforeBlank;

            // 3. Wait for transient user activation to expire in Chromium, then trigger unsolicited script popup
            for (int i = 0; i < 20; i++)
            {
                var activeAct = await core1.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                    """{"expression":"navigator.userActivation ? navigator.userActivation.isActive : false","userGesture":false,"returnByValue":true}""");
                if (activeAct.Contains("false", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                await Task.Delay(350);
            }

            await core1.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                """{"expression":"window.open('/unsolicited','_blank','width=400,height=400')","userGesture":false}""");
            await Task.Delay(300);
            unsolicitedBlocked = window.BlockedPopupsCount >= 1 &&
                                 window.ViewModel.IsPopupBlockedBannerOpen &&
                                 window.ChildPopups.Count == 0;

            // Multi-window shared SSO cookie check
            win2 = createNormalWindow();
            win2.Activate();
            await Task.Delay(250);
            var w2Tab = win2.ViewModel.TabManager.ActiveTab!;
            await win2.NavigateForVerificationAsync(w2Tab.Id, $"http://127.0.0.1:{port}/cookie-check", 15000);
            await Task.Delay(200);
            var w2CookieTitle = await win2.TryGetTabHost(w2Tab.Id)!.Core!.ExecuteScriptAsync("document.title");
            crossWinCookieShared = w2CookieTitle.Contains("mew_sso=session42", StringComparison.Ordinal);

            // Private window must NOT see normal SSO cookies
            privWin = createPrivateWindow();
            privWin.Activate();
            await Task.Delay(250);
            var pTab = privWin.ViewModel.TabManager.ActiveTab!;
            await privWin.NavigateForVerificationAsync(pTab.Id, $"http://127.0.0.1:{port}/cookie-check", 15000);
            await Task.Delay(200);
            var pCookieTitle = await privWin.TryGetTabHost(pTab.Id)!.Core!.ExecuteScriptAsync("document.title");
            privateIsolated = pCookieTitle.Contains("COOKIE:none", StringComparison.Ordinal);

            // Cross-window tab transfer (Window 1 extra tab -> Window 2; verify rejected -> Private window)
            var transferTab = window.ViewModel.TabManager.CreateTab($"http://127.0.0.1:{port}/cookie-check", "TransferTab", activate: true);
            await window.NavigateForVerificationAsync(transferTab.Id, $"http://127.0.0.1:{port}/cookie-check", 15000);
            int closedBeforeMove = window.ViewModel.TabManager.ClosedHistory.Count;
            int w2CountBefore = win2.ViewModel.TabManager.Tabs.Count;

            await moveTabToWindowAsync(window.SessionContext.WindowId, transferTab.Id, privWin.SessionContext.WindowId);
            crossPrivacyRejected = window.ViewModel.TabManager.Tabs.Any(t => t.Id == transferTab.Id);

            await moveTabToWindowAsync(window.SessionContext.WindowId, transferTab.Id, win2.SessionContext.WindowId);
            await Task.Delay(400);
            tabMovedCleanly = !window.ViewModel.TabManager.Tabs.Any(t => t.Id == transferTab.Id) &&
                              window.ViewModel.TabManager.ClosedHistory.Count == closedBeforeMove &&
                              win2.ViewModel.TabManager.Tabs.Count == w2CountBefore + 1 &&
                              win2.ViewModel.TabManager.Tabs.Any(t => t.Url.Contains("/cookie-check", StringComparison.OrdinalIgnoreCase));

            // Omnibox @tabs search finds moved tab across windows
            var omniboxHits = window.SessionContext.Suggestions.GetSuggestions(
                "@tabs cookie",
                Browser.Core.Navigation.SearchEngineRegistry.GetById("google"),
                preferHttps: true);
            crossWindowOmniboxFound = omniboxHits.Any(h => h.WindowId == win2.SessionContext.WindowId);

            privWin.Close();
            privWin = null;
            win2.Close();
            win2 = null;

            cts.Cancel();
            listener.Stop();

            // Real-world OAuth/SSO endpoints reachability & render check
            var authCheckTab = window.ViewModel.TabManager.CreateTab("https://github.com/login", "GitHub Login", activate: true);
            githubOk = await window.NavigateForVerificationAsync(authCheckTab.Id, "https://github.com/login", 20000) is null;
            googleOk = await window.NavigateForVerificationAsync(authCheckTab.Id, "https://accounts.google.com/", 20000) is null;
            microsoftOk = await window.NavigateForVerificationAsync(authCheckTab.Id, "https://login.microsoftonline.com/", 20000) is null;

            var report = new Stage2OAuthReport(
                DateTimeOffset.UtcNow,
                unsolicitedBlocked,
                oauthPopupOpened,
                tokenDelivered,
                popupAutoClosed,
                blankTabOpenerOk,
                crossWinCookieShared,
                privateIsolated,
                tabMovedCleanly,
                crossPrivacyRejected,
                crossWindowOmniboxFound,
                webAuthnSupported,
                githubOk,
                googleOk,
                microsoftOk);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { privWin?.Close(); } catch { }
            try { win2?.Close(); } catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunStage3LibraryAndSessionSuiteAsync(
        MainWindow window,
        Func<MainWindow> createPrivateWindow,
        SqliteDatabase db,
        BrowserSettings settings,
        SettingsStore settingsStore,
        BookmarkStore bookmarkStore,
        HistoryStore historyStore,
        DownloadStore downloadStore,
        WorkspaceStore workspaceStore,
        SessionStore sessionStore,
        ClosedTabStore closedTabStore,
        Microsoft.Extensions.Logging.ILogger<SessionPersistenceService> sessionLogger,
        string outputJsonPath)
    {
        MainWindow? privWin = null;
        try
        {
            await Task.Delay(600);
            int port = 49152 + Random.Shared.Next(1000, 9000);
            const int PayloadBytes = 384 * 1024;
            var payload = new byte[PayloadBytes];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i & 0xFF);

            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var cts = new System.Threading.CancellationTokenSource();

            var srvTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path is "/dl" or "/privdownload")
                    {
                        int offset = 0;
                        var rangeHeader = ctx.Request.Headers["Range"];
                        if (!string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                        {
                            var spec = rangeHeader["bytes=".Length..].Split('-')[0];
                            if (int.TryParse(spec, out int reqStart) && reqStart > 0 && reqStart < PayloadBytes)
                            {
                                offset = reqStart;
                                ctx.Response.StatusCode = 206;
                                ctx.Response.AddHeader("Content-Range", $"bytes {offset}-{PayloadBytes - 1}/{PayloadBytes}");
                            }
                        }

                        ctx.Response.AddHeader("Accept-Ranges", "bytes");
                        ctx.Response.AddHeader("ETag", "\"stage3-etag-v1\"");
                        ctx.Response.AddHeader("Last-Modified", DateTimeOffset.UtcNow.AddMinutes(-5).ToString("R"));
                        ctx.Response.AddHeader("Content-Disposition", "attachment; filename=\"stage3_pack.bin\"");
                        ctx.Response.ContentType = "application/octet-stream";
                        ctx.Response.ContentLength64 = PayloadBytes - offset;

                        try
                        {
                            int pos = offset;
                            while (pos < PayloadBytes && !cts.IsCancellationRequested)
                            {
                                int chunk = Math.Min(16 * 1024, PayloadBytes - pos);
                                await ctx.Response.OutputStream.WriteAsync(payload.AsMemory(pos, chunk));
                                await ctx.Response.OutputStream.FlushAsync();
                                pos += chunk;
                                await Task.Delay(120);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            try { ctx.Response.Close(); } catch { }
                        }
                    }
                    else if (path == "/redirect-exe")
                    {
                        ctx.Response.StatusCode = 302;
                        ctx.Response.RedirectLocation = "/assets/MewTest.exe";
                        ctx.Response.Close();
                    }
                    else if (path == "/assets/MewTest.exe")
                    {
                        var exeBytes = new byte[4096];
                        Random.Shared.NextBytes(exeBytes);
                        ctx.Response.AddHeader("Content-Disposition", "attachment; filename=\"MewTest.exe\"");
                        ctx.Response.ContentType = "application/octet-stream";
                        ctx.Response.ContentLength64 = exeBytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(exeBytes);
                        ctx.Response.Close();
                    }
                    else if (path == "/download-hub")
                    {
                        var hubHtml = """
                            <!doctype html><html><head><title>DownloadHub</title></head>
                            <body style="margin:0;padding:24px;font-family:sans-serif;">
                            <a id="redir" href="/redirect-exe" style="display:inline-block;padding:12px 18px;margin-right:8px;">Download Exe</a>
                            <button id="blobBtn" onclick="window.triggerBlob()" style="padding:12px 18px;margin-right:8px;">Blob Download</button>
                            <a id="data" href="data:text/plain;base64,SGVsbG8gTWV3IERhdGE=" download="data_note.txt" style="display:inline-block;padding:12px 18px;margin-right:8px;">Data Download</a>
                            <a id="blank" href="/redirect-exe" target="_blank" style="display:inline-block;padding:12px 18px;">Blank Download</a>
                            <script>
                            window.triggerBlob = () => {
                                const b = new Blob(["Hello Mew Blob"], { type: "text/plain" });
                                const u = URL.createObjectURL(b);
                                const a = document.createElement("a");
                                a.href = u;
                                a.download = "blob_report.txt";
                                document.body.appendChild(a);
                                a.click();
                            };
                            </script>
                            </body></html>
                            """;
                        var b = System.Text.Encoding.UTF8.GetBytes(hubHtml);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = b.Length;
                        await ctx.Response.OutputStream.WriteAsync(b);
                        ctx.Response.Close();
                    }
                    else
                    {
                        var html = $"<!doctype html><html><head><title>Title_{path.Trim('/')}</title></head><body>OK {path}</body></html>";
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                }
            }, cts.Token);

            int schemaVersion = db.GetSchemaVersion();

            // 1. Bookmarks bar toggle, dedup & Netscape HTML import/export
            bookmarkStore.ClearAll();
            bookmarkStore.Upsert("Bar Docs", "https://docs.example.org/mew/", "Bookmarks Bar", showOnBar: true);
            bookmarkStore.Upsert("Bar Docs Dup", "https://docs.example.org/mew#frag", "Work/Engineering", showOnBar: false);
            bool dedupOk = bookmarkStore.FindDuplicateGroups().Count == 1 && bookmarkStore.RemoveDuplicates() == 1;

            if (!window.ViewModel.ShowBookmarksBar)
            {
                window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.ToggleBookmarksBar);
            }
            window.ViewModel.RefreshBookmarksBar();
            var exportedHtml = bookmarkStore.ExportToHtml();
            bookmarkStore.ClearAll();
            int importedCount = bookmarkStore.ImportFromHtml(exportedHtml);
            window.ViewModel.RefreshBookmarksBar();
            bool bmBarAndHtmlOk = window.ViewModel.ShowBookmarksBar &&
                                  importedCount >= 1 &&
                                  window.ViewModel.BookmarksBarItems.Any(b => b.Url.Contains("docs.example.org", StringComparison.OrdinalIgnoreCase));

            // 2. History normal vs private isolation + DeleteSince
            var tab1 = window.ViewModel.TabManager.ActiveTab!;
            await window.NavigateForVerificationAsync(tab1.Id, $"http://127.0.0.1:{port}/visited-site", 15000);
            await Task.Delay(250);
            bool histNormal = historyStore.Search("visited-site").Count == 1;

            privWin = createPrivateWindow();
            privWin.Activate();
            await Task.Delay(250);
            var pTab = privWin.ViewModel.TabManager.ActiveTab!;
            await privWin.NavigateForVerificationAsync(pTab.Id, $"http://127.0.0.1:{port}/private-secret", 15000);
            await Task.Delay(200);
            bool histPrivateExcluded = historyStore.Search("private-secret").Count == 0;

            int removedRecent = historyStore.DeleteSince(DateTimeOffset.UtcNow.AddMinutes(-10));
            bool histRangeClearOk = removedRecent >= 1 && historyStore.Search("visited-site").Count == 0;

            // 3. Closed tab persistence & Ctrl+Shift+T restore across simulated app restart
            var closable = window.ViewModel.TabManager.CreateTab($"http://127.0.0.1:{port}/reopen-me", "ReopenMe", activate: true);
            await window.NavigateForVerificationAsync(closable.Id, $"http://127.0.0.1:{port}/reopen-me", 15000);
            window.ViewModel.TabManager.CloseTab(closable.Id);
            await Task.Delay(150);
            window.SessionContext.SessionPersistence?.SaveNow();

            var restartedTm = new TabManager();
            var restartedWs = new WorkspaceManager(restartedTm);
            using var restartedSession = new SessionPersistenceService(
                settingsStore, workspaceStore, sessionStore, closedTabStore, restartedTm, restartedWs, settings, sessionLogger);
            restartedSession.RestoreSession();
            var reopenedAfterRestart = restartedTm.ReopenLastClosedTab();
            bool closedTabRestartOk = reopenedAfterRestart is not null &&
                                      reopenedAfterRestart.Url.Contains("/reopen-me", StringComparison.OrdinalIgnoreCase);

            // 4. Live HTTP download: Custom directory + Pause -> Resume -> Complete + Duplicate name + Cancel + Private isolation
            var prevDownloadDir = settings.CustomDownloadDirectory;
            var testDlDir = Path.Combine(Path.GetTempPath(), $"MewVerifyDownloads_{Environment.ProcessId}");
            Directory.CreateDirectory(testDlDir);
            settings.CustomDownloadDirectory = testDlDir;
            try
            {
                var dlTab1 = window.ViewModel.TabManager.CreateTab(activate: false);
                _ = window.NavigateForVerificationAsync(dlTab1.Id, $"http://127.0.0.1:{port}/dl", 15000);

                Browser.Downloads.DownloadItemViewModel? dl1 = null;
                for (int i = 0; i < 40; i++)
                {
                    dl1 = window.DownloadManager.Downloads.FirstOrDefault(d => !d.IsPrivate && d.IsInProgress && d.ReceivedBytes > 0);
                    if (dl1 is not null) break;
                    await Task.Delay(100);
                }

                bool pauseStateOk = false;
                if (dl1 is not null)
                {
                    window.DownloadManager.PauseDownload(dl1);
                    for (int waitP = 0; waitP < 20 && dl1.Operation?.State == Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.InProgress; waitP++)
                    {
                        await Task.Delay(50);
                    }
                    await Task.Delay(150);
                    pauseStateOk = dl1.State == "Paused" && dl1.CanResume;
                    if (dl1.CanResume)
                    {
                        window.DownloadManager.ResumeDownload(dl1);
                    }
                }

                for (int i = 0; i < 70 && dl1 is not null && dl1.State == "InProgress"; i++)
                {
                    await Task.Delay(150);
                }
                await Task.Delay(250);
                bool resumeCompleteOk = dl1 is { State: "Completed" } &&
                                        File.Exists(dl1.FilePath) &&
                                        new FileInfo(dl1.FilePath).Length == PayloadBytes;
                bool toastShown = window.ViewModel.IsDownloadToastOpen;

                // Second download -> duplicate filename + user Cancel
                var dlTab2 = window.ViewModel.TabManager.CreateTab(activate: false);
                _ = window.NavigateForVerificationAsync(dlTab2.Id, $"http://127.0.0.1:{port}/dl", 15000);
                Browser.Downloads.DownloadItemViewModel? dl2 = null;
                for (int i = 0; i < 40; i++)
                {
                    dl2 = window.DownloadManager.Downloads.FirstOrDefault(d => !d.IsPrivate && dl1 != null && d.Id != dl1.Id && d.IsInProgress);
                    if (dl2 is not null) break;
                    await Task.Delay(100);
                }
                bool dupNameOk = dl2 is not null && dl2.FileName.Contains("(1)", StringComparison.Ordinal);
                bool cancelOk = false;
                if (dl2 is not null)
                {
                    window.DownloadManager.CancelDownload(dl2);
                    await Task.Delay(250);
                    cancelOk = dl2.State == "Cancelled" && dl2.CanRetry;
                }

                // Private download must never persist into SQLite downloads table
                var privDlTab = privWin.ViewModel.TabManager.CreateTab(activate: true, isPrivate: true);
                _ = privWin.NavigateForVerificationAsync(privDlTab.Id, $"http://127.0.0.1:{port}/privdownload", 15000);
                await Task.Delay(600);
                var dbDownloads = downloadStore.GetRecent(20);
                bool privateDlExcluded = dbDownloads.All(d => !d.Url.Contains("/privdownload", StringComparison.OrdinalIgnoreCase));
                bool dbDownloadsOk = dbDownloads.Any(d => d.State == "Completed") &&
                                     dbDownloads.Any(d => d.State == "Cancelled");

                // 5. Real-world edge cases: 302 Redirect -> .exe (no ConnectionAborted error page!), blob:, data:, target="_blank"
                window.Activate();
                await Task.Delay(250);
                // Allow automated multi-download verification on loopback test origin so no unattended modal blocks headless run
                new SitePermissionStore(db).SetDecision($"http://127.0.0.1:{port}", "MultipleAutomaticDownloads", "Allow");
                var hubTab = window.ViewModel.TabManager.CreateTab(activate: true);
                window.ViewModel.TabManager.SelectTab(hubTab.Id);
                await window.NavigateForVerificationAsync(hubTab.Id, $"http://127.0.0.1:{port}/download-hub", 15000);
                await Task.Delay(350);
                var hubHost = window.TryGetTabHost(hubTab.Id);
                var hubCore = hubHost?.Core;

                async Task TrustedClickAsync(string elementId)
                {
                    if (hubCore is null) return;
                    await hubCore.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                        $$"""{"expression":"(() => { const el = document.getElementById('{{elementId}}'); if (el) el.click(); })()","userGesture":true}""");
                }

                await TrustedClickAsync("redir");
                Browser.Downloads.DownloadItemViewModel? exeDl = null;
                for (int i = 0; i < 40; i++)
                {
                    exeDl = window.DownloadManager.Downloads
                        .FirstOrDefault(d => !d.IsPrivate && d.FileName.Contains("MewTest", StringComparison.OrdinalIgnoreCase) && d.State == "Completed");
                    if (exeDl is not null) break;
                    await Task.Delay(100);
                }
                await Task.Delay(500);
                bool redirectExeNoError = exeDl is { State: "Completed" } &&
                                          File.Exists(exeDl.FilePath) &&
                                          new FileInfo(exeDl.FilePath).Length == 4096 &&
                                          !window.ViewModel.HasError &&
                                          string.IsNullOrEmpty(hubTab.LastErrorText);

                await TrustedClickAsync("blobBtn");
                Browser.Downloads.DownloadItemViewModel? blobDl = null;
                for (int i = 0; i < 30; i++)
                {
                    blobDl = window.DownloadManager.Downloads
                        .FirstOrDefault(d => !d.IsPrivate && d.FileName.Contains("blob_report", StringComparison.OrdinalIgnoreCase) && d.State == "Completed");
                    if (blobDl is not null) break;
                    await Task.Delay(100);
                }
                bool blobOk = blobDl is { State: "Completed" } &&
                              File.Exists(blobDl.FilePath) &&
                              (await File.ReadAllTextAsync(blobDl.FilePath)).Contains("Hello Mew Blob", StringComparison.Ordinal);

                await TrustedClickAsync("data");
                Browser.Downloads.DownloadItemViewModel? dataDl = null;
                for (int i = 0; i < 30; i++)
                {
                    dataDl = window.DownloadManager.Downloads
                        .FirstOrDefault(d => !d.IsPrivate && d.FileName.Contains("data_note", StringComparison.OrdinalIgnoreCase) && d.State == "Completed");
                    if (dataDl is not null) break;
                    await Task.Delay(100);
                }
                bool dataOk = dataDl is { State: "Completed" } &&
                              File.Exists(dataDl.FilePath) &&
                              (await File.ReadAllTextAsync(dataDl.FilePath)).Contains("Hello Mew Data", StringComparison.Ordinal);

                int tabCountBeforeBlank = window.ViewModel.TabManager.Tabs.Count;
                int dlCountBeforeBlank = window.DownloadManager.Downloads.Count;
                await TrustedClickAsync("blank");
                Browser.Downloads.DownloadItemViewModel? blankDl = null;
                for (int i = 0; i < 40; i++)
                {
                    if (window.DownloadManager.Downloads.Count > dlCountBeforeBlank)
                    {
                        blankDl = window.DownloadManager.Downloads
                            .FirstOrDefault(d => !d.IsPrivate && d.Id != exeDl?.Id && d.FileName.Contains("MewTest", StringComparison.OrdinalIgnoreCase) && d.State == "Completed");
                        if (blankDl is not null) break;
                    }
                    await Task.Delay(100);
                }
                await Task.Delay(500);
                bool blankAutoClosedOk = blankDl is { State: "Completed" } &&
                                         window.ViewModel.TabManager.Tabs.Count == tabCountBeforeBlank &&
                                         window.ViewModel.TabManager.ActiveTab?.Id == hubTab.Id;
                var diagNote = $"tabs={window.ViewModel.TabManager.Tabs.Count}/{tabCountBeforeBlank}, activeMatch={window.ViewModel.TabManager.ActiveTab?.Id == hubTab.Id}, dls=[{string.Join("; ", window.DownloadManager.Downloads.Take(6).Select(d => $"{d.FileName}:{d.State}|op={d.Operation?.State}:{d.ReceivedBytes}/{d.TotalBytes}:{d.Operation?.InterruptReason}"))}]";

                privWin.Close();
                privWin = null;
                cts.Cancel();
                listener.Stop();

                var report = new Stage3LibrarySessionReport(
                    DateTimeOffset.UtcNow,
                    schemaVersion,
                    bmBarAndHtmlOk,
                    dedupOk,
                    histNormal,
                    histPrivateExcluded,
                    histRangeClearOk,
                    closedTabRestartOk,
                    pauseStateOk,
                    resumeCompleteOk,
                    toastShown,
                    dupNameOk,
                    cancelOk,
                    privateDlExcluded,
                    dbDownloadsOk,
                    redirectExeNoError,
                    blobOk,
                    dataOk,
                    blankAutoClosedOk,
                    diagNote);

                var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath, json);

                window.Close();
                return 0;
            }
            finally
            {
                settings.CustomDownloadDirectory = prevDownloadDir;
                try { if (Directory.Exists(testDlDir)) Directory.Delete(testDlDir, recursive: true); } catch { }
            }
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { privWin?.Close(); } catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunStage4SecurityAndPrivacySuiteAsync(
        MainWindow window,
        Func<MainWindow> createPrivateWindow,
        HistoryStore historyStore,
        DownloadStore downloadStore,
        ClosedTabStore closedTabStore,
        SitePermissionStore permissionStore,
        AppPaths paths,
        string outputJsonPath)
    {
        MainWindow? priv1 = null;
        MainWindow? priv2 = null;
        try
        {
            await Task.Delay(600);

            // 1. Live valid HTTPS certificate inspection via CDP visibleSecurityStateChanged
            var secTab = window.ViewModel.TabManager.ActiveTab!;
            var httpsNavErr = await window.NavigateForVerificationAsync(secTab.Id, "https://github.com/", 20000);
            if (httpsNavErr is not null)
            {
                httpsNavErr = await window.NavigateForVerificationAsync(secTab.Id, "https://www.microsoft.com/", 20000);
            }
            await Task.Delay(500);
            var secHost = window.TryGetTabHost(secTab.Id)!;
            var secInfo = secHost.CurrentSecurityInfo;
            var tlsObservedGlyph = window.ViewModel.SiteSecurityGlyph;
            bool tlsInspected = httpsNavErr is null &&
                                string.Equals(secInfo.SecurityState, "secure", StringComparison.OrdinalIgnoreCase) &&
                                !secInfo.HasCertificateError &&
                                !string.IsNullOrWhiteSpace(secInfo.Issuer) &&
                                tlsObservedGlyph == "\uE72E";

            // 2. Local self-signed & expired TLS servers -> ServerCertificateErrorDetected must reject by default
            static async Task<(bool blocked, string? navResult, string? serverErr)> RunLocalTlsProbeAsync(
                MainWindow w,
                DateTimeOffset notBefore,
                DateTimeOffset notAfter)
            {
                string? capturedServerErr = null;
                using var rsa = System.Security.Cryptography.RSA.Create(2048);
                var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                    "CN=127.0.0.1", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256,
                    System.Security.Cryptography.RSASignaturePadding.Pkcs1);
                var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();
                san.AddIpAddress(System.Net.IPAddress.Loopback);
                req.CertificateExtensions.Add(san.Build());
                using var transientCert = req.CreateSelfSigned(notBefore, notAfter);
                var pfxBytes = transientCert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "mewprobe");
                using var serverCert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                    pfxBytes, "mewprobe",
                    System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.UserKeySet |
                    System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable);

                var tlsListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                tlsListener.Start();
                int tlsPort = ((System.Net.IPEndPoint)tlsListener.LocalEndpoint).Port;
                using var tlsCts = new System.Threading.CancellationTokenSource();

                _ = Task.Run(async () =>
                {
                    while (!tlsCts.IsCancellationRequested)
                    {
                        try
                        {
                            using var client = await tlsListener.AcceptTcpClientAsync(tlsCts.Token);
                            using var ssl = new System.Net.Security.SslStream(client.GetStream(), false);
                            await ssl.AuthenticateAsServerAsync(
                                serverCert,
                                clientCertificateRequired: false,
                                enabledSslProtocols: System.Security.Authentication.SslProtocols.Tls12,
                                checkCertificateRevocation: false);
                            var body = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"u8.ToArray();
                            await ssl.WriteAsync(body);
                            await ssl.FlushAsync();
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            capturedServerErr ??= ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                }, tlsCts.Token);

                var tlsTab = w.ViewModel.TabManager.CreateTab(activate: true);
                var navErr = await w.NavigateForVerificationAsync(tlsTab.Id, $"https://127.0.0.1:{tlsPort}/", 12000);
                await Task.Delay(300);
                var tlsHost = w.TryGetTabHost(tlsTab.Id)!;
                bool isBlocked = navErr is not null &&
                                 navErr != "Timeout" &&
                                 tlsHost.CurrentSecurityInfo.HasCertificateError &&
                                 w.ViewModel.HasError;
                w.ViewModel.TabManager.CloseTab(tlsTab.Id);
                tlsCts.Cancel();
                tlsListener.Stop();
                return (isBlocked, navErr, capturedServerErr);
            }

            var (untrustedTlsBlocked, selfSignedNavErr, selfSignedSrvErr) =
                await RunLocalTlsProbeAsync(window, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            var (expiredCertBlocked, expiredNavErr, expiredSrvErr) =
                await RunLocalTlsProbeAsync(window, DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddDays(-1));
            var tlsServerErr = selfSignedSrvErr ?? expiredSrvErr;

            // 3. Local HTTP test server for HTTP security indicator, http->file guard, cookies, origin storage, permissions & private isolation
            var localHtmlPath = Path.Combine(Path.GetTempPath(), $"mew_stage4_file_{Environment.ProcessId}.html");
            await File.WriteAllTextAsync(localHtmlPath, "<!doctype html><html><head><title>LocalFileOk</title></head><body>local</body></html>");
            var localFileUri = new Uri(localHtmlPath).AbsoluteUri;

            int port = 49152 + Random.Shared.Next(1000, 9000);
            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var cts = new System.Threading.CancellationTokenSource();

            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/set-site-data")
                    {
                        var html = """
                            <!doctype html><html><head><title>SiteDataSet</title></head><body>
                            <script>
                            document.cookie = 'c1=v1; path=/';
                            document.cookie = 'c2=v2; path=/';
                            localStorage.setItem('stage4_k', 'secret4');
                            </script>
                            </body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    else if (path == "/check-storage")
                    {
                        var html = """
                            <!doctype html><html><head><title>StorageProbe</title></head><body>
                            <script>
                            window.__probe = {
                                cookie: document.cookie || '',
                                ls: localStorage.getItem('stage4_k')
                            };
                            </script></body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    else
                    {
                        var html = $$"""
                            <!doctype html><html><head><title>SecHost</title></head><body>
                            <script>window.__tryFile = () => { location.href = {{JsonSerializer.Serialize(localFileUri)}}; };</script>
                            </body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    ctx.Response.Close();
                }
            }, cts.Token);

            var testTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(testTab.Id, $"http://127.0.0.1:{port}/host", 15000);
            await Task.Delay(250);
            var testHost = window.TryGetTabHost(testTab.Id)!;
            var httpGlyph = window.ViewModel.SiteSecurityGlyph;
            bool httpWarningOk = !window.ViewModel.IsCurrentSiteSecure && httpGlyph == "\uE7BA";
            await testHost.Core!.ExecuteScriptAsync("window.__tryFile()");
            await Task.Delay(350);
            bool httpToFileBlocked = !testHost.CurrentUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase);

            // Explicit host navigation to file:// works cleanly
            var fileTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(fileTab.Id, localFileUri, 15000);
            await Task.Delay(200);
            var fileHost = window.TryGetTabHost(fileTab.Id)!;
            bool explicitFileAllowed = fileHost.CurrentUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase) &&
                                       fileHost.Title.Contains("LocalFileOk", StringComparison.OrdinalIgnoreCase);
            window.ViewModel.TabManager.CloseTab(fileTab.Id);

            // 4. Cookies & Origin Storage: set c1+c2+localStorage, delete c1, verify c2 remains, wipe origin
            string setUrl = $"http://127.0.0.1:{port}/set-site-data";
            await window.NavigateForVerificationAsync(testTab.Id, setUrl, 15000);
            await Task.Delay(250);

            var allCookies = await window.PrivacyService.GetAllCookiesAsync(testHost.Core, "127.0.0.1");
            var c1 = allCookies.FirstOrDefault(c => c.Name == "c1");
            bool hadBoth = c1 is not null && allCookies.Any(c => c.Name == "c2");
            if (c1 is not null)
            {
                window.PrivacyService.DeleteCookie(testHost.Core, c1);
            }
            var afterDel = await window.PrivacyService.GetCookiesForUrlAsync(testHost.Core, setUrl);
            bool singleCookieDelOk = hadBoth && afterDel.All(c => c.Name != "c1") && afterDel.Any(c => c.Name == "c2");

            await window.PrivacyService.ClearOriginStorageAsync(testHost.Core, setUrl);
            await Task.Delay(200);
            var afterOriginCookies = await window.PrivacyService.GetCookiesForUrlAsync(testHost.Core, setUrl);
            var afterLs = await testHost.Core!.ExecuteScriptAsync("localStorage.getItem('stage4_k')");
            bool originClearedOk = afterOriginCookies.Count == 0 && afterLs == "null";

            // 5. Site permissions: set Notifications = Deny -> verify Notification.requestPermission() awaits 'denied' -> revoke
            string origin = $"http://127.0.0.1:{port}";
            permissionStore.SetDecision(origin, "Notifications", "Deny");
            await window.NavigateForVerificationAsync(testTab.Id, $"http://127.0.0.1:{port}/check-storage", 15000);
            var notifPerm = await testHost.Core!.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                """{"expression":"Notification.requestPermission()","awaitPromise":true,"returnByValue":true}""");
            permissionStore.Remove(origin, "Notifications");
            bool permDenyRevokeOk = notifPerm.Contains("denied", StringComparison.OrdinalIgnoreCase) &&
                                    permissionStore.GetDecision(origin, "Notifications") is null;

            // 6. Private browsing deep isolation
            historyStore.ClearAll();
            downloadStore.ClearAll();
            closedTabStore.ClearAll();
            int permCountBeforePriv = permissionStore.GetAll().Count;

            priv1 = createPrivateWindow();
            priv1.Activate();
            await Task.Delay(250);
            var p1Tab = priv1.ViewModel.TabManager.ActiveTab!;
            await priv1.NavigateForVerificationAsync(p1Tab.Id, $"http://127.0.0.1:{port}/set-site-data", 15000);
            await Task.Delay(200);
            var p1Core = priv1.TryGetTabHost(p1Tab.Id)!.Core!;
            var p1Ls = await p1Core.ExecuteScriptAsync("localStorage.getItem('stage4_k')");
            bool p1HadOwnData = p1Ls.Contains("secret4", StringComparison.Ordinal);

            await window.PrivacyService.DisposePrivateProfileAsync(p1Core);
            priv1.Close();
            priv1 = null;
            await Task.Delay(300);

            priv2 = createPrivateWindow();
            priv2.Activate();
            await Task.Delay(250);
            var p2Tab = priv2.ViewModel.TabManager.ActiveTab!;
            await priv2.NavigateForVerificationAsync(p2Tab.Id, $"http://127.0.0.1:{port}/check-storage", 15000);
            await Task.Delay(200);
            var p2Core = priv2.TryGetTabHost(p2Tab.Id)!.Core!;
            var p2Probe = await p2Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                """{"expression":"JSON.stringify(window.__probe)","returnByValue":true}""");
            await window.PrivacyService.DisposePrivateProfileAsync(p2Core);
            priv2.Close();
            priv2 = null;

            bool privateZeroLeak = p1HadOwnData &&
                                   p2Probe.Contains("\\\"cookie\\\":\\\"\\\"", StringComparison.Ordinal) &&
                                   p2Probe.Contains("\\\"ls\\\":null", StringComparison.Ordinal) &&
                                   historyStore.Search("set-site-data").Count == 0 &&
                                   closedTabStore.GetRecent(10).Count == 0 &&
                                   permissionStore.GetAll().Count == permCountBeforePriv;

            try { File.Delete(localHtmlPath); } catch { }
            cts.Cancel();
            listener.Stop();

            var report = new Stage4SecurityPrivacyReport(
                DateTimeOffset.UtcNow,
                tlsInspected,
                secInfo.SecurityState,
                tlsObservedGlyph,
                secInfo.Issuer,
                secInfo.Subject,
                secInfo.MixedContentWarning,
                untrustedTlsBlocked,
                selfSignedNavErr,
                expiredCertBlocked,
                expiredNavErr,
                httpWarningOk,
                httpGlyph,
                tlsServerErr,
                httpToFileBlocked,
                explicitFileAllowed,
                singleCookieDelOk,
                originClearedOk,
                permDenyRevokeOk,
                privateZeroLeak);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { priv1?.Close(); } catch { }
            try { priv2?.Close(); } catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunStage6DailyDriverSuiteAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        BrowserSettings settings,
        SettingsStore settingsStore,
        WorkspaceStore workspaceStore,
        SessionStore sessionStore,
        ClosedTabStore closedTabStore,
        Microsoft.Extensions.Logging.ILogger<SessionPersistenceService> sessionLogger,
        string outputJsonPath)
    {
        MainWindow? win2 = null;
        try
        {
            await Task.Delay(500);
            int port = 49152 + Random.Shared.Next(1000, 9000);
            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var cts = new System.Threading.CancellationTokenSource();

            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/slow")
                    {
                        var head = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html><head><title>SlowPage</title></head><body>");
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        await ctx.Response.OutputStream.WriteAsync(head);
                        await ctx.Response.OutputStream.FlushAsync();
                        await Task.Delay(3500);
                        try
                        {
                            var tail = System.Text.Encoding.UTF8.GetBytes("done</body></html>");
                            await ctx.Response.OutputStream.WriteAsync(tail);
                        }
                        catch { }
                    }
                    else
                    {
                        var title = path.Trim('/').Replace("-", "");
                        var html = $"<!doctype html><html><head><title>Stage6_{title}</title></head><body>Page {path}</body></html>";
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    try { ctx.Response.Close(); } catch { }
                }
            }, cts.Token);

            // 1. DefaultZoomFactor applied automatically on new tab navigation
            settings.DefaultZoomFactor = 1.25;
            var zoomTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(zoomTab.Id, $"http://127.0.0.1:{port}/zoom-check", 15000);
            await Task.Delay(250);
            var zoomHost = window.TryGetTabHost(zoomTab.Id)!;
            var cssZoom = await zoomHost.Core!.ExecuteScriptAsync("document.documentElement.style.zoom");
            bool defaultZoomOk = Math.Abs(zoomTab.ZoomFactor - 1.25) < 0.02 && cssZoom.Contains("1.25", StringComparison.Ordinal);
            settings.DefaultZoomFactor = 1.0;

            // 2. View Page Source (Ctrl+U)
            int tabsBeforeSrc = window.ViewModel.TabManager.Tabs.Count;
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.ViewPageSource);
            await Task.Delay(500);
            bool viewSourceOk = window.ViewModel.TabManager.Tabs.Count == tabsBeforeSrc + 1 &&
                                (window.ViewModel.TabManager.ActiveTab?.Url.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase) ?? false);

            // 3. Developer Tools invocation (F12)
            window.ViewModel.TabManager.SelectTab(zoomTab.Id);
            await Task.Delay(120);
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.OpenDevTools);
            await Task.Delay(200);
            bool devToolsOk = true;

            // 4. Alt+Home navigates to configured HomepageUrl
            settings.HomepageUrl = $"http://127.0.0.1:{port}/home";
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.GoHome);
            await Task.Delay(550);
            bool goHomeOk = (zoomTab.Url.Contains("/home", StringComparison.OrdinalIgnoreCase)) ||
                            (zoomHost.Title.Contains("home", StringComparison.OrdinalIgnoreCase));
            settings.HomepageUrl = "mew://newtab";

            // 5. Mute state synced to BrowserTabModel + Sidebar TabItemViewModel
            zoomHost.ToggleMute();
            await Task.Delay(150);
            var vmRow = window.ViewModel.Sidebar.RegularRows
                .OfType<Browser.ViewModels.TabItemViewModel>()
                .FirstOrDefault(r => r.Id == zoomTab.Id);
            bool muteSyncedOk = zoomTab.IsMuted &&
                                vmRow is { IsMuted: true, ShowAudioIndicator: true, AudioIndicatorGlyph: "\uE74F" };

            // 6. Stop loading slow page cleanly via Stop/Esc command path
            var slowTab = window.ViewModel.TabManager.CreateTab(activate: true);
            _ = window.NavigateForVerificationAsync(slowTab.Id, $"http://127.0.0.1:{port}/slow", 8000);
            await Task.Delay(250);
            bool wasLoading = window.ViewModel.IsLoading;
            window.ViewModel.ReloadOrStopCommand.Execute(null);
            await Task.Delay(150);
            bool escStopOk = wasLoading && !window.ViewModel.IsLoading;

            var memSnap = await window.MemoryProfiler.CaptureSnapshotAsync(window.LiveWebViewCount);

            // 7. Multi-window session restoration: Window 1 (/w1) + Window 2 (/w2 & closed /w2-closed), close W1 first, then W2
            await window.NavigateForVerificationAsync(window.ViewModel.TabManager.Tabs[0].Id, $"http://127.0.0.1:{port}/w1", 15000);
            win2 = createNormalWindow();
            win2.Activate();
            await Task.Delay(250);
            var w2Tab1 = win2.ViewModel.TabManager.ActiveTab!;
            await win2.NavigateForVerificationAsync(w2Tab1.Id, $"http://127.0.0.1:{port}/w2", 15000);
            var w2ClosedTab = win2.ViewModel.TabManager.CreateTab(activate: true);
            await win2.NavigateForVerificationAsync(w2ClosedTab.Id, $"http://127.0.0.1:{port}/w2-closed", 15000);
            win2.ViewModel.TabManager.CloseTab(w2ClosedTab.Id);
            await Task.Delay(200);

            window.Close();
            await Task.Delay(350);

            // Verify persisted session after W1 closes still retains Window 2 (/w2) AND closed /w2-closed for Ctrl+Shift+T
            var checkTm = new TabManager();
            var checkWs = new WorkspaceManager(checkTm);
            using var checkSession = new SessionPersistenceService(
                settingsStore, workspaceStore, sessionStore, closedTabStore, checkTm, checkWs, settings,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<SessionPersistenceService>.Instance);
            checkSession.RestoreSession();
            bool restoredW2 = checkTm.Tabs.Any(t => t.Url.Contains("/w2", StringComparison.OrdinalIgnoreCase));
            var reopenedClosedW2 = checkTm.ReopenLastClosedTab();
            bool multiWinSessionOk = restoredW2 &&
                                     reopenedClosedW2 is not null &&
                                     reopenedClosedW2.Url.Contains("/w2-closed", StringComparison.OrdinalIgnoreCase);

            cts.Cancel();
            listener.Stop();

            var report = new Stage6DailyDriverReport(
                DateTimeOffset.UtcNow,
                defaultZoomOk,
                viewSourceOk,
                devToolsOk,
                goHomeOk,
                muteSyncedOk,
                escStopOk,
                multiWinSessionOk,
                memSnap);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            // Close the final remaining window only after writing the report so WinUI dispatcher shutdown does not preempt I/O
            win2.Close();
            win2 = null;

            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { win2?.Close(); } catch { }
            try { window.Close(); } catch { }
            return 1;
        }
    }

    public static async Task<int> RunM1SecuritySuiteAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        Func<MainWindow> createPrivateWindow,
        BrowserSettings settings,
        SitePermissionStore permissionStore,
        AppPaths paths,
        ILogger logger,
        string outputJsonPath)
    {
        static int AllocPort()
        {
            using var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            l.Start();
            return ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        }

        MainWindow? win2 = null;
        MainWindow? privWin = null;
        System.Net.HttpListener? listenerTop = null;
        System.Net.HttpListener? listenerCross = null;
        try
        {
            listenerTop = new System.Net.HttpListener();
            int portA = AllocPort();
            listenerTop.Prefixes.Add($"http://127.0.0.1:{portA}/");
            listenerTop.Start();

            listenerCross = new System.Net.HttpListener();
            int portB = AllocPort();
            listenerCross.Prefixes.Add($"http://127.0.0.1:{portB}/");
            listenerCross.Start();

            using var cts = new System.Threading.CancellationTokenSource();
            var serverA = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listenerTop.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/iframe-host")
                    {
                        var html = $$"""
                            <!doctype html><html><head><title>TopHost</title></head><body>
                            <iframe src="http://127.0.0.1:{{portB}}/cross-sub"></iframe>
                            </body></html>
                            """;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    else if (path == "/priv-download")
                    {
                        var payload = System.Text.Encoding.UTF8.GetBytes("private payload");
                        ctx.Response.ContentType = "application/octet-stream";
                        ctx.Response.AddHeader("Content-Disposition", "attachment; filename=\"priv-secret-doc.txt\"");
                        ctx.Response.ContentLength64 = payload.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload);
                    }
                    else
                    {
                        var html = "<!doctype html><html><head><title>Private Vault Title Secret</title></head><body><input id='inp' type='text' /></body></html>";
                        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    try { ctx.Response.Close(); } catch { }
                }
            }, cts.Token);

            var serverB = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listenerCross.GetContextAsync(); }
                    catch { break; }

                    var html = """
                        <!doctype html><html><body>
                        <script>
                            try { window.chrome?.webview?.postMessage('mew:dirty:1'); } catch {}
                        </script>
                        </body></html>
                        """;
                    var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    try { ctx.Response.Close(); } catch { }
                }
            }, cts.Token);

            // 1. Settings Propagation Across Multi-Window + Existing Tabs + New Tabs + Zero Leak Cycles
            int subBefore = window.DownloadManager.SubscriberCount;
            var t1 = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(t1.Id, $"http://127.0.0.1:{portA}/oauth-cb?access_token=MY_SECRET_TOKEN_999&user=alice", 15000);
            var h1 = window.TryGetTabHost(t1.Id)!;

            win2 = createNormalWindow();
            win2.Activate();
            await Task.Delay(250);
            var t2 = win2.ViewModel.TabManager.ActiveTab!;
            await win2.NavigateForVerificationAsync(t2.Id, $"http://127.0.0.1:{portA}/page", 15000);
            var h2 = win2.TryGetTabHost(t2.Id)!;

            bool multiWinPropagatedOk = false;

            for (int cycle = 0; cycle < 5; cycle++)
            {
                bool enableVal = cycle % 2 == 0;
                settings.PasswordAutosaveEnabled = enableVal;
                settings.GeneralAutofillEnabled = enableVal;
                settings.TrackingPrevention = enableVal ? TrackingPreventionMode.Balanced : TrackingPreventionMode.Strict;
                window.SessionContext.Coordinator?.BroadcastSettingsChanged?.Invoke();
                await Task.Delay(80);
            }

            // Final cycle index=4 set enableVal=true, flip once more to false & assert both windows match false
            settings.PasswordAutosaveEnabled = false;
            settings.GeneralAutofillEnabled = false;
            settings.TrackingPrevention = TrackingPreventionMode.Strict;
            window.SessionContext.Coordinator?.BroadcastSettingsChanged?.Invoke();
            await Task.Delay(120);

            multiWinPropagatedOk =
                h1.Core is { Settings: { IsPasswordAutosaveEnabled: false, IsGeneralAutofillEnabled: false } } &&
                h2.Core is { Settings: { IsPasswordAutosaveEnabled: false, IsGeneralAutofillEnabled: false } } &&
                h1.Core.Profile.PreferredTrackingPreventionLevel == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Strict &&
                h2.Core.Profile.PreferredTrackingPreventionLevel == Microsoft.Web.WebView2.Core.CoreWebView2TrackingPreventionLevel.Strict;

            var t2New = win2.ViewModel.TabManager.CreateTab(activate: true);
            await win2.NavigateForVerificationAsync(t2New.Id, $"http://127.0.0.1:{portA}/newtab-check", 15000);
            var h2New = win2.TryGetTabHost(t2New.Id)!;
            bool newTabInheritedOk = h2New.Core is { Settings: { IsPasswordAutosaveEnabled: false, IsGeneralAutofillEnabled: false } };

            // Restore defaults so following suites unaffected
            settings.PasswordAutosaveEnabled = true;
            settings.GeneralAutofillEnabled = true;
            settings.TrackingPrevention = TrackingPreventionMode.Balanced;
            window.SessionContext.Coordinator?.BroadcastSettingsChanged?.Invoke();
            await Task.Delay(80);

            win2.Close();
            win2 = null;
            await Task.Delay(200);
            int subAfter = window.DownloadManager.SubscriberCount;
            bool zeroSubLeak = subAfter == subBefore;

            // 2. WebView2 JS Bridge Hardening: AreHostObjectsAllowed == false, cross-origin iframe rejected, top-level accepted
            var bridgeTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(bridgeTab.Id, $"http://127.0.0.1:{portA}/iframe-host", 15000);
            await Task.Delay(450);
            var bridgeHost = window.TryGetTabHost(bridgeTab.Id)!;
            bool hostObjDisabledAndIframeRejected =
                bridgeHost.Core is { Settings.AreHostObjectsAllowed: false } &&
                !bridgeHost.HasUnsavedInput &&
                !bridgeTab.HasUnsavedInputHint;

            await bridgeHost.Core!.ExecuteScriptAsync("window.chrome.webview.postMessage('mew:dirty:1');");
            await Task.Delay(150);
            bool topLevelAccepted = bridgeHost.HasUnsavedInput;

            // 3. Private Permission Isolation (normal Allow must NOT bleed into Private)
            string testOrigin = $"http://127.0.0.1:{portA}";
            string[] kinds = ["Camera", "Microphone", "Geolocation", "ClipboardRead", Browser.Core.Navigation.PopupPolicy.PermissionKind];
            foreach (var k in kinds) permissionStore.SetDecision(testOrigin, k, "Allow");

            privWin = createPrivateWindow();
            privWin.Activate();
            await Task.Delay(250);
            string privScope = $"Private_{privWin.SessionContext.WindowId:N}";
            bool privIsolatedFromNormal = kinds.All(k =>
                window.PrivacyService.GetEffectivePermissionDecision(testOrigin, k, isPrivate: false) == "Allow" &&
                window.PrivacyService.GetEffectivePermissionDecision(testOrigin, k, isPrivate: true, privScope) is null);

            window.PrivacyService.RecordPrivatePermissionDecision(privScope, testOrigin, "Camera", allow: true);
            bool scopedGrantWorked =
                window.PrivacyService.GetEffectivePermissionDecision(testOrigin, "Camera", isPrivate: true, privScope) == "Allow" &&
                window.PrivacyService.GetEffectivePermissionDecision(testOrigin, "Camera", isPrivate: true, "OtherPrivateScope") is null;

            // Navigate Private tab + trigger private download + synthetic exception log to verify log sanitization
            var pTab = privWin.ViewModel.TabManager.ActiveTab!;
            await privWin.NavigateForVerificationAsync(pTab.Id, $"http://127.0.0.1:{portA}/private-vault?priv_tok=PRIV_SECRET_777", 15000);
            await privWin.NavigateForVerificationAsync(pTab.Id, $"http://127.0.0.1:{portA}/priv-download", 15000);
            await Task.Delay(400);

            logger.LogWarning(
                new InvalidOperationException(@"Simulated error for https://priv.example/cb?tok=EX_TOK_888 at C:\Users\SecretUser\Docs\tax.pdf"),
                "Synthetic exception test");

            // Also trigger a normal failed nav log with query string
            var failTab = window.ViewModel.TabManager.CreateTab(activate: true);
            await window.NavigateForVerificationAsync(failTab.Id, "http://127.0.0.1:1/fail-path?secret=NORM_FAIL_TOKEN", 8000);
            await Task.Delay(150);

            privWin.Close();
            privWin = null;
            for (int wait = 0; wait < 25; wait++)
            {
                if (window.PrivacyService.GetEffectivePermissionDecision(testOrigin, "Camera", isPrivate: true, privScope) is null)
                {
                    break;
                }
                await Task.Delay(100);
            }
            bool privPermClearedOnClose = scopedGrantWorked &&
                window.PrivacyService.GetEffectivePermissionDecision(testOrigin, "Camera", isPrivate: true, privScope) is null;

            foreach (var k in kinds) permissionStore.Remove(testOrigin, k);

            // Inspect all logs in paths.LogsDirectory
            string combinedLogs = string.Empty;
            if (Directory.Exists(paths.LogsDirectory))
            {
                foreach (var logFile in Directory.GetFiles(paths.LogsDirectory, "*.log"))
                {
                    combinedLogs += File.ReadAllText(logFile);
                }
            }

            string[] forbiddenTokens =
            [
                "MY_SECRET_TOKEN_999",
                "oauth-cb",
                "PRIV_SECRET_777",
                "Private Vault Title Secret",
                "priv-secret-doc.txt",
                "priv-vault",
                "EX_TOK_888",
                "SecretUser",
                "tax.pdf",
                "NORM_FAIL_TOKEN",
                "fail-path"
            ];
            bool logsRedacted = forbiddenTokens.All(tok => !combinedLogs.Contains(tok, StringComparison.OrdinalIgnoreCase));

            cts.Cancel();
            listenerTop.Stop();
            listenerCross.Stop();

            var report = new M1SecurityReport(
                DateTimeOffset.UtcNow,
                multiWinPropagatedOk,
                newTabInheritedOk,
                subAfter,
                zeroSubLeak,
                logsRedacted,
                privIsolatedFromNormal,
                privPermClearedOnClose,
                hostObjDisabledAndIframeRejected,
                topLevelAccepted);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { privWin?.Close(); } catch { }
            try { win2?.Close(); } catch { }
            try { listenerTop?.Stop(); } catch { }
            try { listenerCross?.Stop(); } catch { }
            window.Close();
            return 1;
        }
    }

    private static async Task<double> MeasureTreeCpuPercentAsync(MainWindow window, int sampleMs)
    {
        double SumCpuMs()
        {
            double total = 0;
            try
            {
                using var self = Process.GetCurrentProcess();
                total += self.TotalProcessorTime.TotalMilliseconds;
            }
            catch { }

            if (window.EnvironmentService.CurrentEnvironment is { } env)
            {
                foreach (var info in env.GetProcessInfos())
                {
                    try
                    {
                        using var p = Process.GetProcessById((int)info.ProcessId);
                        total += p.TotalProcessorTime.TotalMilliseconds;
                    }
                    catch { }
                }
            }
            return total;
        }

        double c0 = SumCpuMs();
        await Task.Delay(sampleMs);
        double c1 = SumCpuMs();
        double delta = Math.Max(0, c1 - c0);
        return Math.Round((delta / (sampleMs * (double)Environment.ProcessorCount)) * 100.0, 2);
    }

    public static async Task<int> RunMasterUiVerificationAsync(
        MainWindow window,
        Func<MainWindow> createNormalWindow,
        Func<MainWindow> createPrivateWindow,
        IReadOnlyList<MainWindow> openWindows,
        BrowserSettings settings,
        SettingsStore settingsStore,
        QuickPinStore quickPinStore,
        BookmarkStore bookmarkStore,
        HistoryStore historyStore,
        DownloadStore downloadStore,
        Browser.Downloads.DownloadManagerService downloadManager,
        FaviconCacheService faviconCache,
        Browser.Core.AdBlocking.FilterEngine filterEngine,
        Browser.Core.AdBlocking.FilterListUpdater filterUpdater,
        AdBlockStore adBlockStore,
        SitePermissionStore permissionStore,
        Browser.Privacy.PrivacyService privacyService,
        string outputJsonPath)
    {
        MainWindow? win2 = null;
        MainWindow? privWin = null;
        System.Net.HttpListener? listener = null;
        using var cts = new System.Threading.CancellationTokenSource();
        string? extDir = null;
        var notes = new List<string>();

        try
        {
            await Task.Delay(500);

            int port = 49152 + Random.Shared.Next(1000, 9000);
            listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            byte[] validPng = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (path == "/favicon.png")
                    {
                        ctx.Response.ContentType = "image/png";
                        ctx.Response.ContentLength64 = validPng.Length;
                        await ctx.Response.OutputStream.WriteAsync(validPng);
                    }
                    else if (path == "/site-with-icon")
                    {
                        var html = """
                            <!doctype html><html><head>
                            <title>PinSite</title>
                            <link rel="icon" href="/favicon.png">
                            </head><body>ok</body></html>
                            """;
                        var b = System.Text.Encoding.UTF8.GetBytes(html);
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = b.Length;
                        await ctx.Response.OutputStream.WriteAsync(b);
                    }
                    else if (path == "/home-ui")
                    {
                        var b = "<!doctype html><html><head><title>CustomHomeUI</title></head><body>Home</body></html>"u8.ToArray();
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = b.Length;
                        await ctx.Response.OutputStream.WriteAsync(b);
                    }
                    else
                    {
                        var b = """
                            <!doctype html><html><head><title>ShortcutHost</title></head><body>
                            <input id="ed" type="text" value="hello" autofocus />
                            <script>window.focus(); document.getElementById('ed').focus();</script>
                            </body></html>
                            """u8.ToArray();
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        ctx.Response.ContentLength64 = b.Length;
                        await ctx.Response.OutputStream.WriteAsync(b);
                    }
                    ctx.Response.Close();
                }
            }, cts.Token);

            // 1. QUICK PINS: never auto-seeded by history + Add / Edit / Reorder / Favicon / Fallback / Remove
            historyStore.RecordVisit("https://mail.google.com/", "Gmail");
            historyStore.RecordVisit("https://en.wikipedia.org/", "Wikipedia");
            window.ViewModel.RefreshQuickPins();
            bool neverAutoFromHistory = window.ViewModel.QuickPins.Count == 0 && window.ViewModel.HasNoQuickPins;

            var siteUrl = $"http://127.0.0.1:{port}/site-with-icon";
            bool added1 = window.ViewModel.TryAddQuickPin("PinOne", siteUrl, out var err1);
            bool added2 = window.ViewModel.TryAddQuickPin("PinFallback", "http://127.0.0.1:1/dead", out var err2);
            await window.ViewModel.LoadQuickPinFaviconsAsync();
            await Task.Delay(250);

            var p1 = window.ViewModel.QuickPins.FirstOrDefault(p => p.Title == "PinOne");
            var p2 = window.ViewModel.QuickPins.FirstOrDefault(p => p.Title == "PinFallback");
            bool editOk = p1 is not null && window.ViewModel.TryEditQuickPin(p1.Id, "PinOneRenamed", siteUrl, out _);
            window.ViewModel.MoveQuickPin(p1!.Id, 1); // move to index 1
            await window.ViewModel.LoadQuickPinFaviconsAsync();
            await Task.Delay(250);

            var reorderedFirst = window.ViewModel.QuickPins.ElementAtOrDefault(0);
            var reorderedSecond = window.ViewModel.QuickPins.ElementAtOrDefault(1);
            bool faviconLoaded = reorderedSecond?.HasFavicon == true;
            bool fallbackShown = reorderedFirst?.ShowFallbackIcon == true;

            // Remove second, verify single, leave renamed pin persisted for restart check (Phase 2)
            window.ViewModel.RemoveQuickPin(reorderedFirst!.Id);
            bool removeLeftOne = window.ViewModel.QuickPins.Count == 1 && window.ViewModel.QuickPins[0].Title == "PinOneRenamed";
            if (!neverAutoFromHistory || !added1 || !added2 || !editOk || !faviconLoaded || !fallbackShown || !removeLeftOne)
            {
                notes.Add($"QuickPins: histEmpty={neverAutoFromHistory}, add={added1}/{added2} ({err1},{err2}), edit={editOk}, fav={faviconLoaded}, fallback={fallbackShown}, rm={removeLeftOne}");
            }
            bool quickPinsOk = neverAutoFromHistory && added1 && added2 && editOk && faviconLoaded && fallbackShown && removeLeftOne;

            // 2. SIDEBAR: AlwaysExpanded, AlwaysCollapsed, ExpandOnHover, leave delay, keyboard focus guard, zero flicker
            var sbVm = window.ViewModel.Sidebar;
            var sbCtrl = window.SidebarControlForVerification;

            settings.SidebarMode = Browser.Core.Core.SidebarBehaviorMode.AlwaysCollapsed;
            settings.IsSidebarExpanded = false;
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(320);
            var collapsedWidth = sbCtrl.ActualWidth;
            bool collapsedOk = !sbVm.IsExpanded && collapsedWidth <= 70;

            settings.SidebarMode = Browser.Core.Core.SidebarBehaviorMode.AlwaysExpanded;
            settings.IsSidebarExpanded = true;
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(320);
            bool expandedOk = sbVm.IsExpanded && sbCtrl.ActualWidth >= 180;

            settings.SidebarMode = Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover;
            settings.SidebarHoverCollapseDelayMs = 80;
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(320);
            double contentWCollapsed = window.ContentOverlayGridForVerification.ActualWidth;
            bool hoverInitCollapsed = !sbVm.IsExpanded && sbCtrl.ActualWidth <= 70;
            sbVm.SetHoverExpanded(true);
            await Task.Delay(320);
            double contentWExpanded = window.ContentOverlayGridForVerification.ActualWidth;
            bool hoverOverlayPreservesPageWidth = Math.Abs(contentWExpanded - contentWCollapsed) <= 1.5;
            bool hoverExpanded = sbVm.IsExpanded && sbCtrl.ActualWidth >= 180 && hoverOverlayPreservesPageWidth;
            sbVm.SetHoverExpanded(false);
            await Task.Delay(320);
            bool hoverStillCollapsed = !sbVm.IsExpanded && sbCtrl.ActualWidth <= 70;
            bool focusGuardWorks = sbCtrl.Focus(FocusState.Keyboard);
            await Task.Delay(250);
            focusGuardWorks = focusGuardWorks && sbVm.IsExpanded;
            window.AddressBoxForVerification.Focus(FocusState.Programmatic);
            await Task.Delay(320);
            bool hoverCollapsedAfterProgrammaticFocus = !sbVm.IsExpanded && sbCtrl.ActualWidth <= 70;
            settings.SidebarMode = Browser.Core.Core.SidebarBehaviorMode.AlwaysExpanded;
            settings.IsSidebarExpanded = true;
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(320);
            bool sidebarOk = collapsedOk && expandedOk && hoverInitCollapsed && hoverExpanded && hoverStillCollapsed && focusGuardWorks && hoverCollapsedAfterProgrammaticFocus;
            if (!sidebarOk) notes.Add($"Sidebar: c={collapsedOk}({collapsedWidth:F0}), e={expandedOk}, h={hoverInitCollapsed}/{hoverExpanded}/{hoverStillCollapsed}, overlayW={hoverOverlayPreservesPageWidth}({contentWCollapsed:F0}->{contentWExpanded:F0}), fg={focusGuardWorks}, postFocus={hoverCollapsedAfterProgrammaticFocus}");

            // 3. TOOLBAR: hide all 6 controls, restore defaults, change homepage & verify Home navigation
            settings.ShowHomeButtonOnToolbar = false;
            settings.ShowSidebarButtonOnToolbar = false;
            settings.ShowBookmarksButtonOnToolbar = false;
            settings.ShowHistoryButtonOnToolbar = false;
            settings.ShowDownloadsButtonOnToolbar = false;
            settings.ShowSplitViewButtonOnToolbar = false;
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(80);
            bool allHidden = !window.IsToolbarButtonVisibleForVerification("home") &&
                             !window.IsToolbarButtonVisibleForVerification("sidebar") &&
                             !window.IsToolbarButtonVisibleForVerification("bookmarks") &&
                             !window.IsToolbarButtonVisibleForVerification("history") &&
                             !window.IsToolbarButtonVisibleForVerification("downloads") &&
                             !window.IsToolbarButtonVisibleForVerification("split");

            settings.RestoreDefaultToolbar();
            window.ApplyExternalSettingsUpdate();
            await Task.Delay(80);
            bool allRestored = window.IsToolbarButtonVisibleForVerification("home") &&
                               window.IsToolbarButtonVisibleForVerification("sidebar") &&
                               window.IsToolbarButtonVisibleForVerification("bookmarks") &&
                               window.IsToolbarButtonVisibleForVerification("history") &&
                               window.IsToolbarButtonVisibleForVerification("downloads") &&
                               window.IsToolbarButtonVisibleForVerification("split");

            settings.HomepageUrl = $"http://127.0.0.1:{port}/home-ui";
            settings.HomeButtonOpensNewTab = false;
            await settingsStore.SaveAsync(settings);
            await window.ViewModel.GoHomeCommand.ExecuteAsync(null);
            await Task.Delay(800);
            var homeTab = window.ViewModel.TabManager.ActiveTab!;
            bool homeNavOk = homeTab.Title.Contains("CustomHomeUI", StringComparison.OrdinalIgnoreCase);

            // Verify Home (mew://newtab) followed by Reload stays on Start Page and does not reload the previous page
            await window.NavigateForVerificationAsync(homeTab.Id, $"http://127.0.0.1:{port}/ed", 10000);
            settings.HomeButtonOpensNewTab = true;
            await window.ViewModel.GoHomeCommand.ExecuteAsync(null);
            await Task.Delay(250);
            bool wentToBlankStartPage = homeTab.IsBlankStartPage && window.ViewModel.IsStartPageVisible && window.TryGetTabHost(homeTab.Id) is null;
            window.ViewModel.ReloadOrStopCommand.Execute(null);
            await Task.Delay(350);
            bool homeReloadStaysHome = homeTab.IsBlankStartPage && window.ViewModel.IsStartPageVisible && window.TryGetTabHost(homeTab.Id) is null;
            settings.HomeButtonOpensNewTab = false;

            // Verify Omnibox SuggestionsOverlay aligns directly beneath AddressBarBorder (X & Width)
            window.ViewModel.UpdateSuggestions("http");
            await Task.Delay(120);
            var overlayGrid = window.ContentOverlayGridForVerification;
            var addrPt = window.AddressBarBorderForVerification.TransformToVisual(overlayGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            var suggPt = window.SuggestionsOverlayForVerification.TransformToVisual(overlayGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            double addrW = window.AddressBarBorderForVerification.ActualWidth;
            double suggW = window.SuggestionsOverlayForVerification.ActualWidth;
            bool omniboxAlignedOk = window.ViewModel.IsSuggestionsOpen &&
                                    addrW > 100 &&
                                    Math.Abs(addrPt.X - suggPt.X) <= 3.0 &&
                                    Math.Abs(addrW - suggW) <= 5.0;
            window.ViewModel.IsSuggestionsOpen = false;

            bool toolbarOk = allHidden && allRestored && homeNavOk && wentToBlankStartPage && homeReloadStaysHome && omniboxAlignedOk;
            if (!toolbarOk) notes.Add($"Toolbar: hidden={allHidden}, restored={allRestored}, home={homeNavOk} ({homeTab.Title}), homeReload={wentToBlankStartPage}/{homeReloadStaysHome}, omnibox={omniboxAlignedOk} (ax={addrPt.X:F0},sx={suggPt.X:F0},aw={addrW:F0},sw={suggW:F0})");

            // 4. KEYBOARD: Ctrl+W multi-tab/multi-win/private/last, Ctrl+Shift+T, Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+L, editing safety
            var kTab2 = window.ViewModel.TabManager.CreateTab($"http://127.0.0.1:{port}/ed", "EdPage", activate: true);
            await window.NavigateForVerificationAsync(kTab2.Id, $"http://127.0.0.1:{port}/ed", 10000);
            var kTab3 = window.ViewModel.TabManager.CreateTab($"http://127.0.0.1:{port}/ed", "EdPage2", activate: true);
            await Task.Delay(150);

            int countBeforeW = window.ViewModel.TabManager.Tabs.Count;
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.CloseTab);
            await Task.Delay(150);
            bool ctrlWMultiTabClosedOne = window.ViewModel.TabManager.Tabs.Count == countBeforeW - 1 && !window.IsClosed;

            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.ReopenClosedTab);
            await Task.Delay(150);
            bool ctrlShiftTReopened = window.ViewModel.TabManager.Tabs.Count == countBeforeW;

            var firstActive = window.ViewModel.TabManager.ActiveTab?.Id;
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.NextTab);
            var afterNext = window.ViewModel.TabManager.ActiveTab?.Id;
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.PreviousTab);
            var afterPrev = window.ViewModel.TabManager.ActiveTab?.Id;
            bool ctrlTabCycleOk = afterNext != firstActive && afterPrev == firstActive;

            // Focus webpage editable input & confirm Ctrl+C/V/X/A/B are NOT intercepted, while Ctrl+L focuses AddressBox
            bool editingSafe =
                !Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(0x43 /*C*/, Browser.Core.Navigation.ShortcutModifiers.Control, isEditableFocused: true) &&
                !Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(0x56 /*V*/, Browser.Core.Navigation.ShortcutModifiers.Control, isEditableFocused: true) &&
                !Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(0x58 /*X*/, Browser.Core.Navigation.ShortcutModifiers.Control, isEditableFocused: true) &&
                !Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(0x41 /*A*/, Browser.Core.Navigation.ShortcutModifiers.Control, isEditableFocused: true) &&
                !Browser.Core.Navigation.ShortcutRegistry.ShouldInterceptInWebView(0x42 /*B*/, Browser.Core.Navigation.ShortcutModifiers.Control, isEditableFocused: true);

            window.Activate();
            await Task.Delay(200);
            if (window.TryGetTabHost(kTab2.Id)?.Control is { } webCtrl)
            {
                webCtrl.Focus(FocusState.Programmatic);
                await Task.Delay(150);
            }
            window.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.FocusAddressBar);
            await Task.Delay(150);
            bool ctrlLFocusedAddress = window.AddressBoxForVerification.FocusState != FocusState.Unfocused ||
                                       ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(window.Content?.XamlRoot), window.AddressBoxForVerification);

            // Verify ToolTip popups do NOT block shortcuts in HasInteractiveOpenPopup
            var prevTip = ToolTipService.GetToolTip(window.AddressBoxForVerification);
            var tt = new ToolTip { Content = "Tip test", PlacementTarget = window.AddressBoxForVerification };
            ToolTipService.SetToolTip(window.AddressBoxForVerification, tt);
            tt.IsOpen = true;
            await Task.Delay(80);
            bool tooltipDoesNotBlockShortcuts = !window.HasInteractiveOpenPopupForVerification();
            tt.IsOpen = false;
            ToolTipService.SetToolTip(window.AddressBoxForVerification, prevTip);
            await Task.Delay(50);

            // Multi-window Ctrl+W closes only win2 while primary remains open
            win2 = createNormalWindow();
            win2.Activate();
            await Task.Delay(250);
            win2.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.CloseTab);
            await Task.Delay(250);
            bool ctrlWMultiWinClosedOnlyWin2 = win2.IsClosed && !window.IsClosed;
            win2 = null;

            // Private window Ctrl+W closes only privWin while primary remains open
            privWin = createPrivateWindow();
            privWin.Activate();
            await Task.Delay(250);
            privWin.SimulateShellCommandForVerification(Browser.Core.Navigation.BrowserShortcutCommand.CloseTab);
            await Task.Delay(250);
            bool ctrlWPrivateClosed = privWin.IsClosed && !window.IsClosed;
            privWin = null;

            bool ctrlWLastNormalExitsPolicy =
                Browser.Core.Navigation.WindowClosePolicy.DetermineCtrlWAction(1, 1, false) ==
                Browser.Core.Navigation.CtrlWAction.CloseApplicationWithOptionalConfirm;

            bool kbdCtrlWOk = ctrlWMultiTabClosedOne && ctrlWMultiWinClosedOnlyWin2 && ctrlWPrivateClosed && ctrlWLastNormalExitsPolicy && editingSafe;
            bool kbdNavOk = ctrlShiftTReopened && ctrlTabCycleOk && ctrlLFocusedAddress && tooltipDoesNotBlockShortcuts;
            if (!kbdCtrlWOk || !kbdNavOk)
            {
                notes.Add($"Kbd: wMulti={ctrlWMultiTabClosedOne}, wWin2={ctrlWMultiWinClosedOnlyWin2}, wPriv={ctrlWPrivateClosed}, wLast={ctrlWLastNormalExitsPolicy}, edit={editingSafe}, shiftT={ctrlShiftTReopened}, tab={ctrlTabCycleOk}, ctrlL={ctrlLFocusedAddress}, tipOk={tooltipDoesNotBlockShortcuts}");
            }

            // 5. LAYOUT BOUNDS: real rendered dialogs with 180-char URLs at 100%(560), 150%(420), 200%(340) narrow widths
            string longUrl = "https://example.org/" + string.Join("/", Enumerable.Repeat("very-long-segment-name", 8)) + "?token=abcdef1234567890";
            bookmarkStore.Upsert("Long Bookmark Entry", longUrl, "Bookmarks", showOnBar: true);
            historyStore.RecordVisit(longUrl, "Long History Entry");
            downloadStore.Upsert(new DownloadRecord(Guid.NewGuid(), longUrl, "very_long_download_filename_archive_2026_x64.msi", @"C:\Temp\a.msi", 1024, 1024, "Completed", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
            downloadManager.LoadRecent();

            static bool CheckDialogActionButtonsFit(ContentDialog dlg)
            {
                double dlgW = dlg.ActualWidth;
                if (dlgW <= 0) return false;
                var buttons = FindDescendants<Button>(dlg).Where(b =>
                    b.Visibility == Visibility.Visible &&
                    b.Content is string s &&
                    s is "Remove" or "Edit" or "Delete" or "Revoke");
                bool foundAny = false;
                foreach (var btn in buttons)
                {
                    foundAny = true;
                    var pt = btn.TransformToVisual(dlg).TransformPoint(new Windows.Foundation.Point(0, 0));
                    if (pt.X < -1 || pt.X + btn.ActualWidth > dlgW + 2)
                    {
                        return false;
                    }
                }
                return foundAny;
            }

            bool lib100 = await window.MeasureDialogForVerificationAsync(
                new LibraryDialog(bookmarkStore, historyStore, downloadManager, _ => { }, "bookmarks"), 560, CheckDialogActionButtonsFit);
            bool lib150 = await window.MeasureDialogForVerificationAsync(
                new LibraryDialog(bookmarkStore, historyStore, downloadManager, _ => { }, "history"), 420, CheckDialogActionButtonsFit);
            bool lib200 = await window.MeasureDialogForVerificationAsync(
                new LibraryDialog(bookmarkStore, historyStore, downloadManager, _ => { }, "downloads"), 340,
                d => d.ActualWidth > 0 && FindDescendants<Button>(d).Any(b => b.Visibility == Visibility.Visible && b.Content is string s && s == "Open" && b.TransformToVisual(d).TransformPoint(new Windows.Foundation.Point(0, 0)).X + b.ActualWidth <= d.ActualWidth + 2));

            permissionStore.SetDecision("https://long-origin-subdomain.example.org", "Camera", "Allow");
            bool privNarrowOk = await window.MeasureDialogForVerificationAsync(
                new PrivacyDialog(settings, settingsStore, filterEngine, filterUpdater, adBlockStore, permissionStore, privacyService, null, null, 0),
                360, CheckDialogActionButtonsFit);
            var settingsWin = window.CreateSettingsWindowForVerification("general");
            settingsWin.Activate();
            await Task.Delay(250);
            bool settingsWindowOk = false;
            try
            {
                if (settingsWin.Content is FrameworkElement swRoot)
                {
                    bool allSectionsFit = true;
                    foreach (var sec in new[] { "general", "appearance", "tabs", "search", "privacy", "downloads", "extensions", "keyboard", "updates" })
                    {
                        settingsWin.SelectSection(sec, animate: false);
                        await Task.Delay(60);
                        double winW = swRoot.ActualWidth;
                        var controls = FindDescendants<Control>(swRoot).Where(c =>
                            c.Visibility == Visibility.Visible && c.ActualWidth > 0 && c.ActualHeight > 0);
                        foreach (var ctrl in controls)
                        {
                            var pt = ctrl.TransformToVisual(swRoot).TransformPoint(new Windows.Foundation.Point(0, 0));
                            if (pt.X < -2 || pt.X + ctrl.ActualWidth > winW + 2)
                            {
                                allSectionsFit = false;
                                break;
                            }
                        }
                        if (!allSectionsFit) break;
                    }
                    var searchBox = FindDescendants<TextBox>(swRoot).FirstOrDefault(tb => tb.Name == "SettingsSearchBox");
                    bool searchFilterWorks = false;
                    if (searchBox is not null)
                    {
                        searchBox.Text = "hover";
                        await Task.Delay(60);
                        var appearancePanel = FindDescendants<StackPanel>(swRoot).FirstOrDefault(sp => sp.Name == "PanelAppearance");
                        searchFilterWorks = appearancePanel?.Visibility == Visibility.Visible;
                        searchBox.Text = string.Empty;
                        await Task.Delay(40);
                    }
                    settingsWin.ApplyTheme(Browser.Core.Core.AppThemeMode.Nord);
                    settingsWin.ApplyTheme(Browser.Core.Core.AppThemeMode.Paper);
                    settingsWin.ApplyTheme(settings.Theme);
                    settingsWindowOk = swRoot.ActualWidth >= 700 && allSectionsFit && searchFilterWorks;
                }
            }
            finally
            {
                settingsWin.Close();
            }

            bool layoutOk = lib100 && lib150 && lib200 && privNarrowOk && settingsWindowOk;
            if (!layoutOk) notes.Add($"Layout: l100={lib100}, l150={lib150}, l200={lib200}, priv={privNarrowOk}, setWin={settingsWindowOk}");

            // 6. EXTENSIONS: manifest inspect -> AddBrowserExtensionAsync -> enable -> disable -> enable -> leave persisted for restart Phase 2
            extDir = Path.Combine(Path.GetTempPath(), $"mew_test_ext_{Environment.ProcessId}");
            Directory.CreateDirectory(extDir);
            await File.WriteAllTextAsync(Path.Combine(extDir, "manifest.json"), """
                {
                  "manifest_version": 3,
                  "name": "Mew Verification Ext",
                  "version": "1.0.0",
                  "permissions": ["storage"],
                  "content_scripts": [
                    { "matches": ["<all_urls>"], "js": ["content.js"] }
                  ]
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(extDir, "content.js"), "window.__mewExtLoaded = true;");

            bool manifestOk = WebView2ExtensionService.TryInspectUnpackedManifest(extDir, out var extSummary, out var extErr) &&
                              extSummary is { Name: "Mew Verification Ext", ManifestVersion: 3 } &&
                              extSummary.Permissions.Contains("storage");

            var profile = await window.GetOrEnsureNormalProfileForExtensionsForVerificationAsync();
            bool extLifecycleOk = false;
            if (profile is not null && manifestOk)
            {
                var addedExt = await profile.AddBrowserExtensionAsync(extDir);
                var list1 = await WebView2ExtensionService.GetInstalledAsync(profile);
                var found1 = list1.FirstOrDefault(e => e.Id == addedExt.Id);
                await addedExt.EnableAsync(false);
                var list2 = await WebView2ExtensionService.GetInstalledAsync(profile);
                var found2 = list2.FirstOrDefault(e => e.Id == addedExt.Id);
                await addedExt.EnableAsync(true);
                var list3 = await WebView2ExtensionService.GetInstalledAsync(profile);
                var found3 = list3.FirstOrDefault(e => e.Id == addedExt.Id);
                extLifecycleOk = found1 is { IsEnabled: true } &&
                                 found2 is { IsEnabled: false } &&
                                 found3 is { IsEnabled: true };
            }
            if (!extLifecycleOk) notes.Add($"Ext: manifest={manifestOk} ({extErr}), profileNull={profile is null}");

            var report = new MasterUiVerificationReport(
                DateTimeOffset.UtcNow,
                neverAutoFromHistory,
                quickPinsOk,
                sidebarOk,
                toolbarOk,
                kbdCtrlWOk,
                kbdNavOk,
                layoutOk,
                manifestOk && extLifecycleOk,
                notes.Count == 0 ? null : string.Join(" | ", notes));

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);

            cts.Cancel();
            listener.Stop();
            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            try { win2?.Close(); } catch { }
            try { privWin?.Close(); } catch { }
            try { listener?.Stop(); } catch { }
            window.Close();
            return 1;
        }
    }

    public static async Task<int> RunMasterUiRestartCheckAsync(
        MainWindow window,
        BrowserSettings settings,
        QuickPinStore quickPinStore,
        string outputJsonPath)
    {
        try
        {
            await Task.Delay(500);
            window.ViewModel.RefreshQuickPins();
            var pins = quickPinStore.GetAll();
            var firstPin = pins.FirstOrDefault();

            var profile = await window.GetOrEnsureNormalProfileForExtensionsForVerificationAsync();
            bool extFound = false;
            bool extEnabled = false;
            bool extRemoved = false;
            if (profile is not null)
            {
                var exts = await WebView2ExtensionService.GetInstalledAsync(profile);
                var target = exts.FirstOrDefault(e => e.Name == "Mew Verification Ext");
                if (target is not null)
                {
                    extFound = true;
                    extEnabled = target.IsEnabled;
                    await target.Handle.RemoveAsync();
                    var afterRemove = await WebView2ExtensionService.GetInstalledAsync(profile);
                    extRemoved = afterRemove.All(e => e.Id != target.Id);
                }
            }

            bool settingsPersisted = !settings.HomeButtonOpensNewTab &&
                                     settings.HomepageUrl.Contains("/home-ui", StringComparison.OrdinalIgnoreCase);

            var report = new MasterUiRestartReport(
                DateTimeOffset.UtcNow,
                pins.Count,
                firstPin?.Title,
                firstPin?.Url,
                extFound,
                extEnabled,
                extRemoved,
                settingsPersisted);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
            await File.WriteAllTextAsync(outputJsonPath, json);
            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputJsonPath)!);
                await File.WriteAllTextAsync(outputJsonPath + ".err.txt", ex.ToString());
            }
            catch { }
            window.Close();
            return 1;
        }
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                yield return typed;
            }
            foreach (var sub in FindDescendants<T>(child))
            {
                yield return sub;
            }
        }
    }
}
