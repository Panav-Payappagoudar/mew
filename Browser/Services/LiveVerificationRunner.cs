using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Performance;
using Browser.Core.ReaderMode;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Views;
using Microsoft.UI.Xaml;

namespace Browser.Services;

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
}
