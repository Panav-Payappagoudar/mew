using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Browser.Core.Tabs;
using Browser.UI;
using Browser.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Browser.Views;

public sealed partial class VerticalSidebarView : UserControl
{
    private static readonly SolidColorBrush TransparentBrush = new(Microsoft.UI.Colors.Transparent);
    private Guid? _draggedTabId;
    private Func<ContentDialog, Task<ContentDialogResult>>? _modalDialogHost;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _collapseTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hoverPollTimer;
    private bool _isPointerInside;
    private bool _hasFocusWithin;
    private int _openFlyoutCount;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint lpPoint);

    public SidebarViewModel ViewModel { get; private set; } = null!;

    public VerticalSidebarView()
    {
        InitializeComponent();
        _collapseTimer = DispatcherQueue.CreateTimer();
        _collapseTimer.IsRepeating = false;
        _collapseTimer.Tick += (_, _) => TryCollapseIfIdle();

        _hoverPollTimer = DispatcherQueue.CreateTimer();
        _hoverPollTimer.Interval = TimeSpan.FromMilliseconds(140);
        _hoverPollTimer.IsRepeating = true;
        _hoverPollTimer.Tick += (_, _) => PollPointerBoundsOnHover();
        Unloaded += (_, _) =>
        {
            _collapseTimer?.Stop();
            _hoverPollTimer?.Stop();
        };
    }

    public void Bind(SidebarViewModel viewModel, Func<ContentDialog, Task<ContentDialogResult>>? modalDialogHost = null)
    {
        ViewModel = viewModel;
        _modalDialogHost = modalDialogHost;
        SidebarRootBorder.Width = ViewModel.SidebarWidth;
        SidebarRootBorder.Shadow ??= new ThemeShadow();
        UpdateSidebarElevation();
        UpdateClipRect();
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SidebarViewModel.IsExpanded) ||
                args.PropertyName == nameof(SidebarViewModel.SidebarWidth))
            {
                bool expanding = ViewModel.IsExpanded;
                UpdateSidebarElevation();
                MotionSystem.AnimateWidth(SidebarRootBorder, ViewModel.SidebarWidth, expanding ? 185 : 155);
                if (args.PropertyName == nameof(SidebarViewModel.IsExpanded))
                {
                    UIElement header = expanding ? ExpandedHeaderGrid : CollapsedHeaderStack;
                    MotionSystem.AnimateFadeSlideIn(header, fromOffsetY: 0, durationMs: expanding ? 160 : 110);
                    SyncHoverPollState();
                }
            }
            else if (args.PropertyName == nameof(SidebarViewModel.BehaviorMode))
            {
                UpdateSidebarElevation();
                SyncHoverPollState();
            }
        };
        Bindings.Update();
        SyncHoverPollState();
    }

    private void UpdateSidebarElevation()
    {
        bool floating = ViewModel?.BehaviorMode == Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover && ViewModel.IsExpanded;
        SidebarRootBorder.Translation = floating
            ? new System.Numerics.Vector3(0, 0, 16)
            : System.Numerics.Vector3.Zero;
    }

    private void SidebarRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateClipRect();

    private void UpdateClipRect()
    {
        double w = SidebarClipHost.ActualWidth > 0 ? SidebarClipHost.ActualWidth : SidebarRootBorder.Width;
        double h = SidebarClipHost.ActualHeight > 0 ? SidebarClipHost.ActualHeight : SidebarRootBorder.ActualHeight;
        if (w > 0 && h > 0)
        {
            SidebarClipRect.Rect = new Windows.Foundation.Rect(0, 0, w, h);
        }
    }

    private void SyncHoverPollState()
    {
        if (ViewModel?.BehaviorMode == Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover && ViewModel.IsExpanded)
        {
            _hoverPollTimer?.Start();
        }
        else
        {
            _hoverPollTimer?.Stop();
        }
    }

    private bool? IsPhysicalPointerInsideSidebar()
    {
        try
        {
            if (XamlRoot is null || !IsLoaded) return null;
            var hwnd = Win32Interop.GetWindowFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId);
            if (hwnd == IntPtr.Zero || !GetCursorPos(out var cursor)) return null;

            var topLeft = SidebarRootBorder.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            double scale = XamlRoot.RasterizationScale;
            var originScreen = new NativePoint { X = 0, Y = 0 };
            if (!ClientToScreen(hwnd, ref originScreen)) return null;

            double left = originScreen.X + topLeft.X * scale;
            double top = originScreen.Y + topLeft.Y * scale;
            double right = left + SidebarRootBorder.ActualWidth * scale;
            double bottom = top + SidebarRootBorder.ActualHeight * scale;
            return cursor.X >= left && cursor.X <= right && cursor.Y >= top && cursor.Y <= bottom;
        }
        catch
        {
            return null;
        }
    }

    private void PollPointerBoundsOnHover()
    {
        if (ViewModel?.BehaviorMode != Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover || !ViewModel.IsExpanded)
        {
            _hoverPollTimer?.Stop();
            return;
        }

        if (_openFlyoutCount > 0 || _draggedTabId is not null || HasInteractivePopupOpen())
        {
            return;
        }

        if (IsPhysicalPointerInsideSidebar() == false && _isPointerInside)
        {
            _isPointerInside = false;
            ScheduleHoverCollapse();
        }
    }

    private void SidebarRoot_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInside = true;
        _collapseTimer?.Stop();
        ViewModel?.SetHoverExpanded(true);
    }

    private void SidebarRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerInside)
        {
            _isPointerInside = true;
            _collapseTimer?.Stop();
            ViewModel?.SetHoverExpanded(true);
        }
    }

    private void SidebarRoot_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        // Confirm pointer truly left the sidebar subtree (ignore transient exit caused by child tooltips/popups)
        if (IsPhysicalPointerInsideSidebar() == true)
        {
            return;
        }
        _isPointerInside = false;
        ScheduleHoverCollapse();
    }

    private void SidebarRoot_GotFocus(object sender, RoutedEventArgs e)
    {
        // Only pin hover-expanded sidebar open for genuine keyboard navigation, not mouse clicks
        if (e.OriginalSource is Control ctrl && ctrl.FocusState == FocusState.Keyboard)
        {
            _hasFocusWithin = true;
            _collapseTimer?.Stop();
            ViewModel?.SetHoverExpanded(true);
        }
    }

    private void SidebarRoot_LostFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (XamlRoot is null)
            {
                _hasFocusWithin = false;
                ScheduleHoverCollapse();
                return;
            }
            var focused = FocusManager.GetFocusedElement(XamlRoot) as Control;
            bool inside = false;
            DependencyObject? cur = focused;
            while (cur is not null)
            {
                if (ReferenceEquals(cur, this))
                {
                    inside = focused?.FocusState == FocusState.Keyboard;
                    break;
                }
                cur = VisualTreeHelper.GetParent(cur);
            }
            _hasFocusWithin = inside;
            if (!inside)
            {
                ScheduleHoverCollapse();
            }
        });
    }

    private bool HasInteractivePopupOpen()
    {
        if (XamlRoot is null) return false;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
        {
            if (popup.IsOpen && popup.Child is not ToolTip)
            {
                return true;
            }
        }
        return false;
    }

    private void ScheduleHoverCollapse()
    {
        if (ViewModel is null || ViewModel.BehaviorMode != Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover)
        {
            return;
        }
        if (_collapseTimer is null) return;
        _collapseTimer.Stop();
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ViewModel.HoverCollapseDelayMs, 50, 2000));
        _collapseTimer.Start();
    }

    private void TryCollapseIfIdle()
    {
        if (ViewModel is null || ViewModel.BehaviorMode != Browser.Core.Core.SidebarBehaviorMode.ExpandOnHover)
        {
            return;
        }

        if (IsPhysicalPointerInsideSidebar() == true)
        {
            _isPointerInside = true;
            return;
        }

        _isPointerInside = false;
        if (_hasFocusWithin || _openFlyoutCount > 0 || _draggedTabId is not null || HasInteractivePopupOpen())
        {
            return;
        }
        ViewModel.SetHoverExpanded(false);
    }

    private void TrackFlyoutLifecycle(MenuFlyout flyout)
    {
        flyout.Opening += (_, _) =>
        {
            _openFlyoutCount++;
            _collapseTimer?.Stop();
        };
        flyout.Closed += (_, _) =>
        {
            _openFlyoutCount = Math.Max(0, _openFlyoutCount - 1);
            ScheduleHoverCollapse();
        };
    }

    private Task<ContentDialogResult> ShowDialogSerializedAsync(ContentDialog dialog)
    {
        if (_modalDialogHost is not null)
        {
            return _modalDialogHost(dialog);
        }

        dialog.XamlRoot = XamlRoot;
        dialog.RequestedTheme = ActualTheme;
        return dialog.ShowAsync().AsTask();
    }

    private void SpaceSwitcherBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;

        var flyout = new MenuFlyout();
        TrackFlyoutLifecycle(flyout);
        foreach (var space in ViewModel.Spaces)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = space.Name,
                IsChecked = space.IsActive
            };
            var id = space.Id;
            item.Click += (_, _) => ViewModel.SwitchSpace(id);
            flyout.Items.Add(item);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var newSpace = new MenuFlyoutItem { Text = "New Space..." };
        newSpace.Click += async (_, _) => await PromptNewSpaceAsync();
        flyout.Items.Add(newSpace);

        var renameSpace = new MenuFlyoutItem { Text = "Rename Current Space..." };
        renameSpace.Click += async (_, _) => await PromptRenameSpaceAsync();
        flyout.Items.Add(renameSpace);

        if (ViewModel.CanDeleteActiveSpace)
        {
            var deleteSpace = new MenuFlyoutItem { Text = "Delete Current Space" };
            deleteSpace.Click += (_, _) => ViewModel.DeleteActiveSpace();
            flyout.Items.Add(deleteSpace);
        }

        flyout.ShowAt(anchor);
    }

    private async System.Threading.Tasks.Task PromptNewSpaceAsync()
    {
        var input = new TextBox { PlaceholderText = "Space name (e.g., Work, Research)" };
        var dialog = new ContentDialog
        {
            Title = "New Space",
            Content = input,
            PrimaryButtonText = "Create",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        if (await ShowDialogSerializedAsync(dialog) == ContentDialogResult.Primary)
        {
            ViewModel.CreateSpace(input.Text);
        }
    }

    private async System.Threading.Tasks.Task PromptRenameSpaceAsync()
    {
        var input = new TextBox { Text = ViewModel.SpaceDisplayName };
        var dialog = new ContentDialog
        {
            Title = "Rename Space",
            Content = input,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        if (await ShowDialogSerializedAsync(dialog) == ContentDialogResult.Primary)
        {
            ViewModel.RenameActiveSpace(input.Text);
        }
    }

    private void TabList_ItemClick(object sender, ItemClickEventArgs e)
    {
        _hasFocusWithin = false;
        if (e.ClickedItem is TabItemViewModel tab)
        {
            ViewModel.SelectTab(tab.Id);
            ScheduleHoverCollapse();
        }
        else if (e.ClickedItem is SidebarGroupHeaderViewModel group)
        {
            ViewModel.ToggleGroupCollapsed(group.Id);
        }
    }

    private void GroupHeader_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SidebarGroupHeaderViewModel group } anchor)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        TrackFlyoutLifecycle(flyout);

        var toggle = new MenuFlyoutItem { Text = group.IsCollapsed ? "Expand Group" : "Collapse Group" };
        toggle.Click += (_, _) => ViewModel.ToggleGroupCollapsed(group.Id);
        flyout.Items.Add(toggle);

        var rename = new MenuFlyoutItem { Text = "Rename Group..." };
        rename.Click += async (_, _) => await PromptRenameGroupAsync(group);
        flyout.Items.Add(rename);

        var ungroup = new MenuFlyoutItem { Text = "Ungroup Tabs" };
        ungroup.Click += (_, _) => ViewModel.Ungroup(group.Id);
        flyout.Items.Add(ungroup);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var closeGroup = new MenuFlyoutItem { Text = "Close Group" };
        closeGroup.Click += (_, _) => ViewModel.CloseGroupTabs(group.Id);
        flyout.Items.Add(closeGroup);

        flyout.ShowAt(anchor, e.GetPosition(anchor));
    }

    private async System.Threading.Tasks.Task PromptRenameGroupAsync(SidebarGroupHeaderViewModel group)
    {
        var input = new TextBox { Text = group.Title };
        var dialog = new ContentDialog
        {
            Title = "Rename Tab Group",
            Content = input,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        if (await ShowDialogSerializedAsync(dialog) == ContentDialogResult.Primary)
        {
            ViewModel.RenameGroup(group.Id, input.Text);
        }
    }

    private void CloseTabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid tabId })
        {
            ViewModel.CloseTab(tabId);
        }
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid tabId })
        {
            ViewModel.RequestToggleMute(tabId);
        }
    }

    private void TabRow_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TabItemViewModel tab })
        {
            var point = e.GetCurrentPoint(null);
            if (point.Properties.IsMiddleButtonPressed)
            {
                e.Handled = true;
                ViewModel.CloseTab(tab.Id);
            }
        }
    }

    private void TabRow_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid grid)
        {
            if (grid.DataContext is TabItemViewModel { IsActive: false } &&
                Resources.TryGetValue("SurfaceHoverBrush", out var hoverRes) ||
                Application.Current.Resources.TryGetValue("SurfaceHoverBrush", out hoverRes))
            {
                if (grid.DataContext is TabItemViewModel { IsActive: false } && hoverRes is Brush hoverBrush)
                {
                    grid.Background = hoverBrush;
                }
            }

            if (grid.FindName("CloseTabBtn") is Button btn)
            {
                MotionSystem.AnimateOpacity(btn, 1.0, MotionSystem.HoverDurationMs);
            }
        }
    }

    private void TabRow_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid grid)
        {
            grid.Background = TransparentBrush;
            if (grid.FindName("CloseTabBtn") is Button btn)
            {
                MotionSystem.AnimateOpacity(btn, 0.0, MotionSystem.HoverDurationMs);
            }
        }
    }

    private void TabRow_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TabItemViewModel tab } anchor)
        {
            return;
        }

        e.Handled = true;
        var flyout = BuildTabContextMenu(tab);
        flyout.ShowAt(anchor, e.GetPosition(anchor));
    }

    private MenuFlyout BuildTabContextMenu(TabItemViewModel tab)
    {
        var flyout = new MenuFlyout();
        TrackFlyoutLifecycle(flyout);

        var newTabBelow = new MenuFlyoutItem { Text = "New Tab Below" };
        newTabBelow.Click += (_, _) => ViewModel.CreateNewTabBelow(tab.Id);
        flyout.Items.Add(newTabBelow);

        if (!tab.IsActive)
        {
            var split = new MenuFlyoutItem { Text = "Open in Split View" };
            split.Click += (_, _) => ViewModel.RequestOpenInSplitView(tab.Id);
            flyout.Items.Add(split);
        }

        var duplicate = new MenuFlyoutItem { Text = "Duplicate Tab" };
        duplicate.Click += (_, _) => ViewModel.DuplicateTab(tab.Id);
        flyout.Items.Add(duplicate);

        var pin = new MenuFlyoutItem { Text = tab.PinMenuText };
        pin.Click += (_, _) => ViewModel.TogglePin(tab.Id);
        flyout.Items.Add(pin);

        var mute = new MenuFlyoutItem { Text = tab.MuteMenuText };
        mute.Click += (_, _) => ViewModel.RequestToggleMute(tab.Id);
        flyout.Items.Add(mute);

        if (!tab.IsActive && tab.LifecycleState is TabLifecycleState.Active or TabLifecycleState.LowMemory)
        {
            var suspend = new MenuFlyoutItem { Text = "Suspend Tab" };
            suspend.Click += (_, _) => ViewModel.RequestSuspendTab(tab.Id);
            flyout.Items.Add(suspend);

            var discard = new MenuFlyoutItem { Text = "Release Memory (Discard)" };
            discard.Click += (_, _) => ViewModel.RequestDiscardTab(tab.Id);
            flyout.Items.Add(discard);
        }

        if (!tab.IsPinned)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            var groupSub = new MenuFlyoutSubItem { Text = "Tab Group" };

            var createGroup = new MenuFlyoutItem { Text = "New Group..." };
            createGroup.Click += async (_, _) => await PromptCreateGroupAsync(tab.Id);
            groupSub.Items.Add(createGroup);

            if (ViewModel.ActiveSpaceGroups.Count > 0)
            {
                groupSub.Items.Add(new MenuFlyoutSeparator());
                foreach (var group in ViewModel.ActiveSpaceGroups)
                {
                    var item = new MenuFlyoutItem { Text = group.Title };
                    var groupId = group.Id;
                    item.Click += (_, _) => ViewModel.AssignTabToGroup(tab.Id, groupId);
                    groupSub.Items.Add(item);
                }
            }

            if (tab.HasGroup)
            {
                groupSub.Items.Add(new MenuFlyoutSeparator());
                var removeGroup = new MenuFlyoutItem { Text = "Remove from Group" };
                removeGroup.Click += (_, _) => ViewModel.AssignTabToGroup(tab.Id, null);
                groupSub.Items.Add(removeGroup);
            }

            flyout.Items.Add(groupSub);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());
        var moveWindowSub = new MenuFlyoutSubItem { Text = "Move Tab to Window" };
        var moveNewWin = new MenuFlyoutItem { Text = "Move to New Window" };
        moveNewWin.Click += (_, _) => _ = ViewModel.MoveTabToWindowAsync(tab.Id, null);
        moveWindowSub.Items.Add(moveNewWin);

        var otherWindows = ViewModel.GetTransferTargets();
        if (otherWindows.Count > 0)
        {
            moveWindowSub.Items.Add(new MenuFlyoutSeparator());
            foreach (var winTarget in otherWindows)
            {
                var capturedWinId = winTarget.WindowId;
                var winItem = new MenuFlyoutItem { Text = winTarget.DisplayTitle };
                winItem.Click += (_, _) => _ = ViewModel.MoveTabToWindowAsync(tab.Id, capturedWinId);
                moveWindowSub.Items.Add(winItem);
            }
        }
        flyout.Items.Add(moveWindowSub);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var closeOther = new MenuFlyoutItem { Text = "Close Other Tabs" };
        closeOther.Click += (_, _) => ViewModel.CloseOtherTabs(tab.Id);
        flyout.Items.Add(closeOther);

        var closeBelow = new MenuFlyoutItem { Text = "Close Tabs Below" };
        closeBelow.Click += (_, _) => ViewModel.CloseTabsBelow(tab.Id);
        flyout.Items.Add(closeBelow);

        var close = new MenuFlyoutItem { Text = "Close Tab" };
        close.Click += (_, _) => ViewModel.CloseTab(tab.Id);
        flyout.Items.Add(close);

        return flyout;
    }

    private async System.Threading.Tasks.Task PromptCreateGroupAsync(Guid tabId)
    {
        var input = new TextBox { PlaceholderText = "Group name (e.g., Research)" };
        var dialog = new ContentDialog
        {
            Title = "New Tab Group",
            Content = input,
            PrimaryButtonText = "Create",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        if (await ShowDialogSerializedAsync(dialog) == ContentDialogResult.Primary)
        {
            var title = string.IsNullOrWhiteSpace(input.Text) ? "Group" : input.Text;
            ViewModel.CreateGroupForTab(tabId, title);
        }
    }

    private void RegularTabsList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items.FirstOrDefault() is TabItemViewModel tab)
        {
            _draggedTabId = tab.Id;
        }
        else
        {
            _draggedTabId = null;
        ScheduleHoverCollapse();
            e.Cancel = true;
        }
    }

    private void RegularTabsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (_draggedTabId is { } movedId)
        {
            _draggedTabId = null;
        ScheduleHoverCollapse();
            var tabsOnly = ViewModel.RegularRows.OfType<TabItemViewModel>().ToList();
            for (int i = 0; i < tabsOnly.Count; i++)
            {
                if (tabsOnly[i].Id == movedId)
                {
                    Guid? nextVisibleId = i + 1 < tabsOnly.Count ? tabsOnly[i + 1].Id : null;
                    ViewModel.CommitDragReorder(movedId, nextVisibleId);
                    break;
                }
            }
        }
    }
}
