namespace Browser.Core.Tabs;

public enum TabLifecycleState
{
    /// <summary>
    /// Tab metadata exists (e.g. restored from session or opened in background),
    /// no WebView2 control has been instantiated yet. Zero browser-engine memory.
    /// </summary>
    Unloaded = 0,

    /// <summary>
    /// Tab has an active, initialized WebView2 control.
    /// </summary>
    Active = 1,

    /// <summary>
    /// Tab is in the background with MemoryUsageTargetLevel.Low requested.
    /// </summary>
    LowMemory = 2,

    /// <summary>
    /// Tab's CoreWebView2 has been suspended via TrySuspendAsync.
    /// </summary>
    Suspended = 3,

    /// <summary>
    /// WebView2 control was released to reclaim renderer memory; URL/title/scroll state
    /// are preserved so the tab can be recreated lazily on next selection.
    /// </summary>
    Discarded = 4
}
