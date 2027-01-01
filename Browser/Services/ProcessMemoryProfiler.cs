using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Browser.BrowserEngine;
using Browser.Core.Performance;
using Browser.Core.Tabs;
using Microsoft.Web.WebView2.Core;

namespace Browser.Services;

public sealed class ProcessMemoryProfiler
{
    private readonly IWebView2EnvironmentService _environmentService;
    private readonly ITabManager _tabManager;

    public ProcessMemoryProfiler(
        IWebView2EnvironmentService environmentService,
        ITabManager tabManager)
    {
        _environmentService = environmentService;
        _tabManager = tabManager;
    }

    public MemoryMetricsSnapshot CaptureSnapshot(int liveWebViewCount)
    {
        var entries = new List<ProcessMemoryEntry>();
        AddSelfEntry(entries);

        if (_environmentService.CurrentEnvironment is { } env)
        {
            try
            {
                foreach (var info in env.GetProcessInfos())
                {
                    AddProcessEntry(entries, (int)info.ProcessId, info.Kind, string.Empty);
                }
            }
            catch
            {
            }
        }

        return BuildSnapshot(entries, liveWebViewCount);
    }

    public async Task<MemoryMetricsSnapshot> CaptureSnapshotAsync(int liveWebViewCount)
    {
        var entries = new List<ProcessMemoryEntry>();
        AddSelfEntry(entries);

        if (_environmentService.CurrentEnvironment is { } env)
        {
            try
            {
                var extended = await env.GetProcessExtendedInfosAsync();
                foreach (var ext in extended)
                {
                    var info = ext.ProcessInfo;
                    var label = BuildFrameAttributionLabel(info.Kind, ext.AssociatedFrameInfos);
                    AddProcessEntry(entries, (int)info.ProcessId, info.Kind, label);
                }
            }
            catch
            {
                return CaptureSnapshot(liveWebViewCount);
            }
        }

        return BuildSnapshot(entries, liveWebViewCount);
    }

    private string BuildFrameAttributionLabel(
        CoreWebView2ProcessKind kind,
        IReadOnlyList<CoreWebView2FrameInfo>? frames)
    {
        if (kind != CoreWebView2ProcessKind.Renderer || frames is null || frames.Count == 0)
        {
            return string.Empty;
        }

        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matchedTitles = new List<string>();

        foreach (var f in frames)
        {
            if (Uri.TryCreate(f.Source, UriKind.Absolute, out var frameUri) && !string.IsNullOrEmpty(frameUri.Host))
            {
                hosts.Add(frameUri.Host);
                var tab = _tabManager.Tabs.FirstOrDefault(t =>
                    !string.IsNullOrWhiteSpace(t.Url) &&
                    Uri.TryCreate(t.Url, UriKind.Absolute, out var tabUri) &&
                    string.Equals(tabUri.Host, frameUri.Host, StringComparison.OrdinalIgnoreCase));

                if (tab is not null && !matchedTitles.Contains(tab.Title))
                {
                    matchedTitles.Add(tab.Title);
                }
            }
        }

        if (matchedTitles.Count > 0)
        {
            return string.Join(", ", matchedTitles.Take(2));
        }

        return hosts.Count > 0 ? string.Join(", ", hosts.Take(2)) : string.Empty;
    }

    private static void AddSelfEntry(List<ProcessMemoryEntry> entries)
    {
        using var self = Process.GetCurrentProcess();
        var (ws, priv) = QueryProcessMemory(self);
        entries.Add(new ProcessMemoryEntry(
            self.Id,
            self.ProcessName,
            BrowserProcessRole.HostApplication,
            ws,
            priv,
            "Native WinUI 3 Shell"));
    }

    private static void AddProcessEntry(
        List<ProcessMemoryEntry> entries,
        int pid,
        CoreWebView2ProcessKind kind,
        string label)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var (ws, priv) = QueryProcessMemory(proc);
            entries.Add(new ProcessMemoryEntry(
                pid,
                proc.ProcessName,
                MapRole(kind),
                ws,
                priv,
                label));
        }
        catch
        {
        }
    }

    private MemoryMetricsSnapshot BuildSnapshot(List<ProcessMemoryEntry> entries, int liveWebViewCount)
    {
        int totalTabs = _tabManager.Tabs.Count;
        int suspended = 0;
        int unloadedOrDiscarded = 0;
        foreach (var tab in _tabManager.Tabs)
        {
            if (tab.LifecycleState == TabLifecycleState.Suspended)
            {
                suspended++;
            }
            else if (tab.LifecycleState is TabLifecycleState.Unloaded or TabLifecycleState.Discarded)
            {
                unloadedOrDiscarded++;
            }
        }

        return MemoryMetricsSnapshot.Build(
            entries,
            totalTabs,
            liveWebViewCount,
            suspended,
            unloadedOrDiscarded);
    }

    private static long _lastGentleTrimTicks;

    public static void ScheduleGentleHostTrim()
    {
        long now = Environment.TickCount64;
        long prev = System.Threading.Interlocked.Read(ref _lastGentleTrimTicks);
        if (now - prev < 30_000)
        {
            return;
        }
        if (System.Threading.Interlocked.CompareExchange(ref _lastGentleTrimTicks, now, prev) != prev)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
                using var proc = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(proc.Handle, -1, -1);
            }
            catch
            {
            }
        });
    }

    public static void TrimHostWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, -1, -1);
        }
        catch
        {
        }
    }

    private static BrowserProcessRole MapRole(CoreWebView2ProcessKind kind) => kind switch
    {
        CoreWebView2ProcessKind.Browser => BrowserProcessRole.WebViewBrowser,
        CoreWebView2ProcessKind.Renderer => BrowserProcessRole.WebViewRenderer,
        CoreWebView2ProcessKind.Gpu => BrowserProcessRole.WebViewGpu,
        CoreWebView2ProcessKind.Utility => BrowserProcessRole.WebViewUtility,
        _ => BrowserProcessRole.WebViewOther
    };

    private static (long WorkingSet, long PrivateBytes) QueryProcessMemory(Process process)
    {
        try
        {
            var counters = new PROCESS_MEMORY_COUNTERS_EX
            {
                cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>()
            };
            if (GetProcessMemoryInfo(process.Handle, out counters, counters.cb))
            {
                return ((long)counters.WorkingSetSize, (long)counters.PrivateUsage);
            }
        }
        catch
        {
        }

        process.Refresh();
        return (process.WorkingSet64, process.PrivateMemorySize64);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(
        IntPtr hProcess,
        out PROCESS_MEMORY_COUNTERS_EX ppsmemCounters,
        uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        nint dwMinimumWorkingSetSize,
        nint dwMaximumWorkingSetSize);
}
