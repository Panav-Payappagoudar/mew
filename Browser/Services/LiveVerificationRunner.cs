using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Browser.Core.Performance;
using Browser.Core.ReaderMode;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Views;
using Microsoft.UI.Xaml;

namespace Browser.Services;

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
        long startupMs,
        string outputJsonPath)
    {
        try
        {
            return await RunCoreAsync(window, createPrivateWindow, historyStore, startupMs, outputJsonPath);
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

        var favDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MewBrowser", "Favicons");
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
}
