using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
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

        // 1. Measure Host WinUI 3 application process
        using (var self = Process.GetCurrentProcess())
        {
            var (ws, priv) = QueryProcessMemory(self);
            entries.Add(new ProcessMemoryEntry(
                self.Id,
                self.ProcessName,
                BrowserProcessRole.HostApplication,
                ws,
                priv));
        }

        // 2. Measure WebView2 processes owned specifically by Mew's CoreWebView2Environment
        if (_environmentService.CurrentEnvironment is { } env)
        {
            try
            {
                var infos = env.GetProcessInfos();
                foreach (var info in infos)
                {
                    int pid = (int)info.ProcessId;
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        var (ws, priv) = QueryProcessMemory(proc);
                        entries.Add(new ProcessMemoryEntry(
                            pid,
                            proc.ProcessName,
                            MapRole(info.Kind),
                            ws,
                            priv));
                    }
                    catch
                    {
                        // Process may have exited concurrently
                    }
                }
            }
            catch
            {
                // Environment may be closing
            }
        }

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
            // Ignore working set trim failure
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
            // Fallback below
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
