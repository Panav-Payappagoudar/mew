using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Browser.BrowserEngine;
using Browser.Core.Core;
using Browser.Core.Performance;
using Browser.Core.Tabs;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Browser.Services;

public sealed class TabLifecycleCoordinator : IDisposable
{
    private readonly ITabManager _tabManager;
    private readonly BrowserSettings _settings;
    private readonly ILogger<TabLifecycleCoordinator> _logger;
    private readonly DispatcherQueueTimer _timer;

    private Func<IReadOnlyDictionary<Guid, WebView2TabHost>>? _hostsProvider;
    private Func<IReadOnlySet<Guid>>? _visibleTabsProvider;
    private Func<Guid, Task>? _discardCallback;
    private Action? _stateRefreshedCallback;
    private bool _evaluating;

    public TabLifecycleCoordinator(
        ITabManager tabManager,
        BrowserSettings settings,
        DispatcherQueue dispatcherQueue,
        ILogger<TabLifecycleCoordinator> logger)
    {
        _tabManager = tabManager;
        _settings = settings;
        _logger = logger;

        _timer = dispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(30);
        _timer.Tick += async (_, _) => await EvaluateTickAsync();
    }

    public void AttachHostCallbacks(
        Func<IReadOnlyDictionary<Guid, WebView2TabHost>> hostsProvider,
        Func<IReadOnlySet<Guid>> visibleTabsProvider,
        Func<Guid, Task> discardCallback,
        Action stateRefreshedCallback)
    {
        _hostsProvider = hostsProvider;
        _visibleTabsProvider = visibleTabsProvider;
        _discardCallback = discardCallback;
        _stateRefreshedCallback = stateRefreshedCallback;
        SyncTimerState();
    }

    public void SyncTimerState()
    {
        if (_hostsProvider is null)
        {
            return;
        }

        var hosts = _hostsProvider();
        var visible = _visibleTabsProvider?.Invoke() ?? new HashSet<Guid>();
        bool hasBackgroundLiveHost = hosts.Keys.Any(id => !visible.Contains(id));

        if (_settings.AutoSuspendBackgroundTabs && hasBackgroundLiveHost)
        {
            if (!_timer.IsRunning)
            {
                _timer.Start();
            }
        }
        else if (_timer.IsRunning)
        {
            _timer.Stop();
        }
    }

    public async Task EvaluateTickAsync()
    {
        if (_evaluating || _hostsProvider is null || _visibleTabsProvider is null)
        {
            return;
        }

        _evaluating = true;
        try
        {
            var hosts = _hostsProvider();
            var visible = _visibleTabsProvider();
            var liveIds = hosts.Keys.ToHashSet();

            var options = new TabLifecyclePolicyOptions(
                AutoSuspendEnabled: _settings.AutoSuspendBackgroundTabs,
                LowMemoryAfterSeconds: 30,
                SuspendAfterSeconds: Math.Max(10, _settings.SuspensionTimeoutSeconds),
                MaxActiveLiveWebViews: Math.Max(2, _settings.MaxActiveLiveWebViews));

            var recommendations = TabLifecycleEvaluator.Evaluate(
                _tabManager.Tabs,
                visible,
                liveIds,
                DateTimeOffset.UtcNow,
                options);

            bool changed = false;
            foreach (var rec in recommendations)
            {
                if (!hosts.TryGetValue(rec.TabId, out var host))
                {
                    continue;
                }

                var tab = _tabManager.Tabs.FirstOrDefault(t => t.Id == rec.TabId);
                if (tab is null)
                {
                    continue;
                }

                switch (rec.Action)
                {
                    case LifecycleActionKind.DemoteToLowMemory:
                        host.SetLowMemoryMode(true);
                        tab.LifecycleState = TabLifecycleState.LowMemory;
                        changed = true;
                        break;

                    case LifecycleActionKind.Suspend:
                        if (await host.TrySuspendAsync())
                        {
                            tab.LifecycleState = TabLifecycleState.Suspended;
                            await ApplyEcoQoSForUrlAsync(host, tab.Url, enable: true);
                            _logger.LogInformation("Auto-suspended tab {TabId} ({Reason})", tab.Id, rec.Reason);
                            changed = true;
                        }
                        break;

                    case LifecycleActionKind.DiscardAndRelease:
                        await DiscardTabAsync(tab, host);
                        _logger.LogInformation("Auto-discarded tab {TabId} ({Reason})", tab.Id, rec.Reason);
                        changed = true;
                        break;
                }
            }

            if (changed)
            {
                _stateRefreshedCallback?.Invoke();
                ProcessMemoryProfiler.ScheduleGentleHostTrim();
            }

            SyncTimerState();
        }
        finally
        {
            _evaluating = false;
        }
    }

    public async Task<int> SuspendAllEligibleBackgroundTabsAsync()
    {
        if (_hostsProvider is null || _visibleTabsProvider is null)
        {
            return 0;
        }

        int count = 0;
        var hosts = _hostsProvider();
        var visible = _visibleTabsProvider();

        foreach (var (id, host) in hosts.ToList())
        {
            if (visible.Contains(id))
            {
                continue;
            }

            var tab = _tabManager.Tabs.FirstOrDefault(t => t.Id == id);
            if (tab is null || tab.IsAudioPlaying || tab.HasUnsavedInputHint || tab.IsLoading)
            {
                continue;
            }

            if (await host.TrySuspendAsync())
            {
                tab.LifecycleState = TabLifecycleState.Suspended;
                await ApplyEcoQoSForUrlAsync(host, tab.Url, enable: true);
                count++;
            }
        }

        _stateRefreshedCallback?.Invoke();
        return count;
    }

    public async Task<int> DiscardAllEligibleBackgroundTabsAsync()
    {
        if (_hostsProvider is null || _visibleTabsProvider is null)
        {
            return 0;
        }

        int count = 0;
        var hosts = _hostsProvider();
        var visible = _visibleTabsProvider();

        foreach (var (id, host) in hosts.ToList())
        {
            if (visible.Contains(id))
            {
                continue;
            }

            var tab = _tabManager.Tabs.FirstOrDefault(t => t.Id == id);
            if (tab is null || tab.IsAudioPlaying || tab.HasUnsavedInputHint || tab.IsLoading)
            {
                continue;
            }

            await DiscardTabAsync(tab, host);
            count++;
        }

        _stateRefreshedCallback?.Invoke();
        SyncTimerState();
        return count;
    }

    public async Task SuspendSpecificTabAsync(Guid tabId)
    {
        if (_hostsProvider is null || _visibleTabsProvider is null)
        {
            return;
        }

        if (_visibleTabsProvider().Contains(tabId))
        {
            return;
        }

        if (_hostsProvider().TryGetValue(tabId, out var host) &&
            _tabManager.Tabs.FirstOrDefault(t => t.Id == tabId) is { } tab &&
            await host.TrySuspendAsync())
        {
            tab.LifecycleState = TabLifecycleState.Suspended;
            await ApplyEcoQoSForUrlAsync(host, tab.Url, enable: true);
            _stateRefreshedCallback?.Invoke();
        }
    }

    public async Task RestoreNormalPowerForTabAsync(WebView2TabHost host, string? url)
        => await ApplyEcoQoSForUrlAsync(host, url, enable: false);

    private async Task ApplyEcoQoSForUrlAsync(WebView2TabHost host, string? url, bool enable)
    {
        if (host.Core?.Environment is not { } env ||
            !Uri.TryCreate(url, UriKind.Absolute, out var tabUri) ||
            string.IsNullOrEmpty(tabUri.Host))
        {
            return;
        }

        try
        {
            var visible = _visibleTabsProvider?.Invoke() ?? new HashSet<Guid>();
            var activeHosts = _tabManager.Tabs
                .Where(t => visible.Contains(t.Id) && Uri.TryCreate(t.Url, UriKind.Absolute, out _))
                .Select(t => new Uri(t.Url).Host)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Never EcoQoS-throttle a renderer if an active visible tab shares the same host
            if (enable && activeHosts.Contains(tabUri.Host))
            {
                return;
            }

            var extended = await env.GetProcessExtendedInfosAsync();
            foreach (var ext in extended)
            {
                if (ext.ProcessInfo.Kind != Microsoft.Web.WebView2.Core.CoreWebView2ProcessKind.Renderer)
                {
                    continue;
                }

                bool ownsFrame = ext.AssociatedFrameInfos?.Any(f =>
                    Uri.TryCreate(f.Source, UriKind.Absolute, out var fu) &&
                    string.Equals(fu.Host, tabUri.Host, StringComparison.OrdinalIgnoreCase)) ?? false;

                if (ownsFrame)
                {
                    ProcessPowerHelper.SetEcoQoS((int)ext.ProcessInfo.ProcessId, enable);
                }
            }
        }
        catch
        {
        }
    }

    public async Task DiscardSpecificTabAsync(Guid tabId)
    {
        if (_hostsProvider is null || _visibleTabsProvider is null)
        {
            return;
        }

        if (_visibleTabsProvider().Contains(tabId))
        {
            return;
        }

        if (_hostsProvider().TryGetValue(tabId, out var host) &&
            _tabManager.Tabs.FirstOrDefault(t => t.Id == tabId) is { } tab)
        {
            await DiscardTabAsync(tab, host);
            _stateRefreshedCallback?.Invoke();
            SyncTimerState();
        }
    }

    private async Task DiscardTabAsync(BrowserTabModel tab, WebView2TabHost host)
    {
        tab.SavedScrollY = await host.CaptureScrollYAsync();
        tab.Url = string.IsNullOrWhiteSpace(host.CurrentUrl) ? tab.Url : host.CurrentUrl;
        tab.Title = string.IsNullOrWhiteSpace(host.Title) ? tab.Title : host.Title;
        tab.IsLoading = false;
        tab.LifecycleState = TabLifecycleState.Discarded;

        if (_discardCallback is not null)
        {
            await _discardCallback.Invoke(tab.Id);
        }
    }

    public void Dispose() => _timer.Stop();
}
