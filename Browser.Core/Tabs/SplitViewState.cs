using System;

namespace Browser.Core.Tabs;

public enum SplitOrientation
{
    Horizontal, // Side-by-side (Left | Right)
    Vertical    // Stacked (Top / Bottom)
}

public enum SplitPaneFocus
{
    Primary,
    Secondary
}

public sealed class SplitViewState
{
    public bool IsEnabled { get; private set; }
    public SplitOrientation Orientation { get; private set; } = SplitOrientation.Horizontal;
    public SplitPaneFocus FocusedPane { get; private set; } = SplitPaneFocus.Primary;
    public Guid? PrimaryTabId { get; private set; }
    public Guid? SecondaryTabId { get; private set; }
    public double PrimaryRatio { get; private set; } = 0.5;

    public event Action? Changed;

    public void Enable(Guid primaryTabId, Guid secondaryTabId, SplitOrientation orientation = SplitOrientation.Horizontal)
    {
        if (primaryTabId == secondaryTabId)
        {
            return;
        }

        IsEnabled = true;
        PrimaryTabId = primaryTabId;
        SecondaryTabId = secondaryTabId;
        Orientation = orientation;
        FocusedPane = SplitPaneFocus.Secondary;
        Changed?.Invoke();
    }

    public void SetOrientation(SplitOrientation orientation)
    {
        if (Orientation == orientation) return;
        Orientation = orientation;
        Changed?.Invoke();
    }

    public void SetFocusedPane(SplitPaneFocus pane)
    {
        if (FocusedPane == pane) return;
        FocusedPane = pane;
        Changed?.Invoke();
    }

    public void SetSecondaryTab(Guid tabId)
    {
        if (tabId == PrimaryTabId) return;
        SecondaryTabId = tabId;
        Changed?.Invoke();
    }

    public void SetRatio(double ratio)
    {
        PrimaryRatio = Math.Clamp(ratio, 0.25, 0.75);
        Changed?.Invoke();
    }

    public void SwapPanes()
    {
        if (!IsEnabled) return;
        (PrimaryTabId, SecondaryTabId) = (SecondaryTabId, PrimaryTabId);
        Changed?.Invoke();
    }

    public void Exit()
    {
        if (!IsEnabled) return;
        IsEnabled = false;
        SecondaryTabId = null;
        FocusedPane = SplitPaneFocus.Primary;
        Changed?.Invoke();
    }
}
