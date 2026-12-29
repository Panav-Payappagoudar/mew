namespace Browser.Core.Navigation;

public enum CtrlWAction
{
    CloseActiveTab,
    CloseWindow,
    CloseApplicationWithOptionalConfirm
}

public static class WindowClosePolicy
{
    /// <summary>
    /// Standard Chromium/Edge/Brave Ctrl+W semantics:
    /// - More than 1 tab in the window -> close only the active tab.
    /// - Last tab in a window while other browser windows exist (or a private window) -> close only that window.
    /// - Last tab in the final normal browser window -> close the application cleanly.
    /// </summary>
    public static CtrlWAction DetermineCtrlWAction(
        int totalWindowTabs,
        int openWindowCount,
        bool isPrivateWindow)
    {
        if (totalWindowTabs > 1)
        {
            return CtrlWAction.CloseActiveTab;
        }

        if (!isPrivateWindow && openWindowCount <= 1)
        {
            return CtrlWAction.CloseApplicationWithOptionalConfirm;
        }

        return CtrlWAction.CloseWindow;
    }
}
