using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Browser.Core.Performance;
using Browser.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.Views;

public sealed partial class PerformanceDialog : ContentDialog
{
    public sealed class ProcessRowDisplay
    {
        public string RoleLabel { get; init; } = string.Empty;
        public string MemoryLabel { get; init; } = string.Empty;
        public string DetailLabel { get; init; } = string.Empty;
    }

    private readonly ProcessMemoryProfiler _profiler;
    private readonly TabLifecycleCoordinator _lifecycle;
    private readonly Func<int> _liveHostCountProvider;

    public PerformanceDialog(
        ProcessMemoryProfiler profiler,
        TabLifecycleCoordinator lifecycle,
        Func<int> liveHostCountProvider)
    {
        _profiler = profiler;
        _lifecycle = lifecycle;
        _liveHostCountProvider = liveHostCountProvider;
        InitializeComponent();
        Loaded += async (_, _) => await RefreshMetricsAsync();
    }

    private async Task RefreshMetricsAsync()
    {
        var snap = await _profiler.CaptureSnapshotAsync(_liveHostCountProvider());
        AppMemoryText.Text = FormatMb(snap.HostPrivateBytes);
        AppWsText.Text = $"Working Set: {FormatMb(snap.HostWorkingSetBytes)}";
        WebViewMemoryText.Text = FormatMb(snap.TotalWebViewPrivateBytes);
        WebViewProcCountText.Text = $"{snap.TotalWebViewProcessCount} processes";
        TotalMemoryText.Text = FormatMb(snap.AggregatePrivateBytes);
        TabsBreakdownText.Text = $"{snap.TotalTabCount} tabs ({snap.LiveWebViewCount} live, {snap.SuspendedTabCount} suspended, {snap.UnloadedOrDiscardedTabCount} unloaded)";

        BreakdownBrowserText.Text = $"WebView2 Browser Process: {FormatMb(snap.WebViewBrowserBytes)}";
        BreakdownRendererText.Text = $"Renderer Processes ({snap.RendererProcessCount}): {FormatMb(snap.WebViewRendererBytes)}";
        BreakdownGpuText.Text = $"GPU Process: {FormatMb(snap.WebViewGpuBytes)}";
        BreakdownUtilityText.Text = $"Utility & Other Helpers: {FormatMb(snap.WebViewUtilityBytes + snap.WebViewOtherBytes)}";

        var rows = snap.Processes
            .OrderByDescending(p => p.PrivateBytes)
            .Select(p => new ProcessRowDisplay
            {
                RoleLabel = FormatRole(p.Role),
                MemoryLabel = FormatMb(p.PrivateBytes),
                DetailLabel = string.IsNullOrWhiteSpace(p.AssociatedTabsLabel)
                    ? $"PID {p.ProcessId}"
                    : $"{p.AssociatedTabsLabel} (PID {p.ProcessId})"
            })
            .ToList();
        ProcessList.ItemsSource = rows;
    }

    private static string FormatRole(BrowserProcessRole role) => role switch
    {
        BrowserProcessRole.HostApplication => "Mew Shell",
        BrowserProcessRole.WebViewBrowser => "Browser Core",
        BrowserProcessRole.WebViewRenderer => "Renderer",
        BrowserProcessRole.WebViewGpu => "GPU Process",
        BrowserProcessRole.WebViewUtility => "Utility",
        _ => "Helper"
    };

    private static string FormatMb(long bytes) => $"{bytes / (1024.0 * 1024.0):F1} MB";

    private async void SuspendNowButton_Click(object sender, RoutedEventArgs e)
    {
        int count = await _lifecycle.SuspendAllEligibleBackgroundTabsAsync();
        ActionStatusText.Text = count > 0
            ? $"Suspended {count} eligible background tab(s) with Windows EcoQoS."
            : "No eligible background tabs needed suspension.";
        await Task.Delay(300);
        await RefreshMetricsAsync();
    }

    private async void DiscardNowButton_Click(object sender, RoutedEventArgs e)
    {
        int count = await _lifecycle.DiscardAllEligibleBackgroundTabsAsync();
        ProcessMemoryProfiler.TrimHostWorkingSet();
        ActionStatusText.Text = count > 0
            ? $"Released {count} inactive WebView2 instance(s) and trimmed working set."
            : "Trimmed application working set (no inactive WebViews eligible for release).";
        await Task.Delay(400);
        await RefreshMetricsAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshMetricsAsync();
    }
}
