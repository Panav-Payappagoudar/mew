using System;
using System.Collections.Generic;

namespace Browser.Core.Performance;

public enum BrowserProcessRole
{
    HostApplication,
    WebViewBrowser,
    WebViewRenderer,
    WebViewGpu,
    WebViewUtility,
    WebViewOther
}

public sealed record ProcessMemoryEntry(
    int ProcessId,
    string ProcessName,
    BrowserProcessRole Role,
    long WorkingSetBytes,
    long PrivateBytes,
    string AssociatedTabsLabel = "");

public sealed record MemoryMetricsSnapshot(
    DateTimeOffset CapturedUtc,
    long HostWorkingSetBytes,
    long HostPrivateBytes,
    long WebViewBrowserBytes,
    long WebViewRendererBytes,
    long WebViewGpuBytes,
    long WebViewUtilityBytes,
    long WebViewOtherBytes,
    int RendererProcessCount,
    int TotalWebViewProcessCount,
    int TotalTabCount,
    int LiveWebViewCount,
    int SuspendedTabCount,
    int UnloadedOrDiscardedTabCount,
    IReadOnlyList<ProcessMemoryEntry> Processes)
{
    public long TotalWebViewPrivateBytes =>
        WebViewBrowserBytes + WebViewRendererBytes + WebViewGpuBytes + WebViewUtilityBytes + WebViewOtherBytes;

    public long AggregatePrivateBytes => HostPrivateBytes + TotalWebViewPrivateBytes;

    public long AggregateWorkingSetBytes
    {
        get
        {
            long sum = 0;
            foreach (var p in Processes) sum += p.WorkingSetBytes;
            return sum;
        }
    }

    public static MemoryMetricsSnapshot Build(
        IReadOnlyList<ProcessMemoryEntry> processes,
        int totalTabCount,
        int liveWebViewCount,
        int suspendedTabCount,
        int unloadedOrDiscardedCount)
    {
        long hostWs = 0, hostPriv = 0, browserPriv = 0, rendererPriv = 0, gpuPriv = 0, utilPriv = 0, otherPriv = 0;
        int rendererCount = 0, wvCount = 0;

        foreach (var p in processes)
        {
            if (p.Role == BrowserProcessRole.HostApplication)
            {
                hostWs += p.WorkingSetBytes;
                hostPriv += p.PrivateBytes;
            }
            else
            {
                wvCount++;
                switch (p.Role)
                {
                    case BrowserProcessRole.WebViewBrowser:
                        browserPriv += p.PrivateBytes;
                        break;
                    case BrowserProcessRole.WebViewRenderer:
                        rendererPriv += p.PrivateBytes;
                        rendererCount++;
                        break;
                    case BrowserProcessRole.WebViewGpu:
                        gpuPriv += p.PrivateBytes;
                        break;
                    case BrowserProcessRole.WebViewUtility:
                        utilPriv += p.PrivateBytes;
                        break;
                    default:
                        otherPriv += p.PrivateBytes;
                        break;
                }
            }
        }

        return new MemoryMetricsSnapshot(
            DateTimeOffset.UtcNow,
            hostWs,
            hostPriv,
            browserPriv,
            rendererPriv,
            gpuPriv,
            utilPriv,
            otherPriv,
            rendererCount,
            wvCount,
            totalTabCount,
            liveWebViewCount,
            suspendedTabCount,
            unloadedOrDiscardedCount,
            processes);
    }
}
