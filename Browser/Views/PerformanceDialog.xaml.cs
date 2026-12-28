using System;
using System.Threading.Tasks;
using Browser.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.Views;

public sealed partial class PerformanceDialog : ContentDialog
{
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
        RefreshMetrics();
    }

    private void RefreshMetrics()
    {
        var snap = _profiler.CaptureSnapshot(_liveHostCountProvider());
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
    }

    private static string FormatMb(long bytes) => $"{bytes / (1024.0 * 1024.0):F1} MB";

    private async void SuspendNowButton_Click(object sender, RoutedEventArgs e)
    {
        int count = await _lifecycle.SuspendAllEligibleBackgroundTabsAsync();
        ActionStatusText.Text = count > 0
            ? $"Suspended {count} eligible background tab(s)."
            : "No eligible background tabs needed suspension.";
        await Task.Delay(300);
        RefreshMetrics();
    }

    private async void DiscardNowButton_Click(object sender, RoutedEventArgs e)
    {
        int count = await _lifecycle.DiscardAllEligibleBackgroundTabsAsync();
        ProcessMemoryProfiler.TrimHostWorkingSet();
        ActionStatusText.Text = count > 0
            ? $"Released {count} inactive WebView2 instance(s) and trimmed working set."
            : "Trimmed application working set (no inactive WebViews eligible for release).";
        await Task.Delay(400);
        RefreshMetrics();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshMetrics();
    }
}
