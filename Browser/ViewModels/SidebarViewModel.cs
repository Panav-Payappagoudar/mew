using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.Downloads;
using Browser.Services;
using Browser.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class SidebarViewModel : ObservableObject, IDisposable
{
    private readonly ITabManager _tabManager;
    private readonly WorkspaceManager _workspaceManager;
    private readonly BrowserSettings _settings;
    private readonly FaviconCacheService _faviconCache;
    private readonly DownloadManagerService _downloadManager;
    private readonly bool _isPrivateWindow;
    private readonly Guid _windowId;
    private readonly WindowCoordinationCallbacks? _coordinator;
    private readonly Dictionary<Guid, ImageSource> _tabFavicons = new();
    private readonly List<DownloadItemViewModel> _hookedDownloads = [];
    private bool _disposed;

    public ObservableCollection<TabItemViewModel> PinnedTabs { get; } = [];
    public ObservableCollection<object> RegularRows { get; } = [];
    public ObservableCollection<SpaceItemViewModel> Spaces { get; } = [];
    public IReadOnlyList<TabGroupModel> ActiveSpaceGroups => _tabManager.GetGroupsForSpace(_tabManager.ActiveSpaceId);

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial SidebarBehaviorMode BehaviorMode { get; set; } = SidebarBehaviorMode.AlwaysExpanded;

    [ObservableProperty]
    public partial int HoverCollapseDelayMs { get; set; } = 250;

    [ObservableProperty]
    public partial bool IsCompactTabs { get; set; }

    [ObservableProperty]
    public partial bool HasPinnedTabs { get; set; }

    [ObservableProperty]
    public partial bool CanReopenClosedTab { get; set; }

    [ObservableProperty]
    public partial string SpaceDisplayName { get; set; } = "Personal";

    [ObservableProperty]
    public partial Brush SpaceAccentBrush { get; set; } = new SolidColorBrush(Colors.CornflowerBlue);

    [ObservableProperty]
    public partial int TabCount { get; set; }

    [ObservableProperty]
    public partial bool HasActiveDownload { get; set; }

    [ObservableProperty]
    public partial string ActiveDownloadLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double ActiveDownloadPercent { get; set; }

    [ObservableProperty]
    public partial string DownloadsToolbarTooltip { get; set; } = "Downloads (Ctrl+J)";

    public double SidebarWidth => IsExpanded ? 238 : 54;
    public double SidebarLayoutWidth => BehaviorMode == SidebarBehaviorMode.ExpandOnHover ? 54 : SidebarWidth;
    public GridLength SidebarLayoutGridLength => new(SidebarLayoutWidth);

    public event Action<Guid>? ToggleMuteRequested;
    public event Action<Guid>? SuspendTabRequested;
    public event Action<Guid>? DiscardTabRequested;
    public event Action<Guid>? OpenInSplitViewRequested;
    public event Action? OpenPerformanceDialogRequested;
    public event Action<string>? OpenLibraryDialogRequested;

    public SidebarViewModel(
        ITabManager tabManager,
        WorkspaceManager workspaceManager,
        BrowserSettings settings,
        FaviconCacheService faviconCache,
        DownloadManagerService downloadManager,
        bool isPrivateWindow = false,
        Guid windowId = default,
        WindowCoordinationCallbacks? coordinator = null)
    {
        _tabManager = tabManager;
        _workspaceManager = workspaceManager;
        _settings = settings;
        _faviconCache = faviconCache;
        _downloadManager = downloadManager;
        _isPrivateWindow = isPrivateWindow;
        _windowId = windowId;
        _coordinator = coordinator;
        BehaviorMode = settings.SidebarMode;
        HoverCollapseDelayMs = Math.Clamp(settings.SidebarHoverCollapseDelayMs, 50, 2000);
        IsCompactTabs = settings.CompactTabRows;
        IsExpanded = BehaviorMode switch
        {
            SidebarBehaviorMode.AlwaysExpanded => true,
            SidebarBehaviorMode.AlwaysCollapsed => false,
            SidebarBehaviorMode.ExpandOnHover => false,
            _ => settings.IsSidebarExpanded
        };

        _tabManager.TabsChanged += OnTabManagerTabsChanged;
        _tabManager.ActiveTabChanged += OnTabManagerActiveTabChanged;
        _tabManager.TabClosing += OnTabManagerTabClosing;
        _workspaceManager.SpacesChanged += OnWorkspaceSpacesChanged;
        _workspaceManager.ActiveSpaceChanged += OnWorkspaceActiveSpaceChanged;
        _downloadManager.Downloads.CollectionChanged += OnDownloadsCollectionChanged;
        _downloadManager.DownloadStarted += HookDownloadItem;
        foreach (var existingDl in _downloadManager.Downloads)
        {
            if (existingDl.IsInProgress || existingDl.IsPaused)
            {
                HookDownloadItem(existingDl);
            }
        }
        RefreshDownloadIndicator();
    }

    private void OnTabManagerTabsChanged() => RefreshFromManager();
    private void OnTabManagerActiveTabChanged(BrowserTabModel? _) => RefreshFromManager();
    private void OnTabManagerTabClosing(BrowserTabModel tab) => _tabFavicons.Remove(tab.Id);
    private void OnWorkspaceSpacesChanged() => RefreshSpaces();
    private void OnWorkspaceActiveSpaceChanged(SpaceModel _) => RefreshSpaces();

    private void OnDownloadsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_disposed)
        {
            RefreshDownloadIndicator();
        }
    }

    private void HookDownloadItem(DownloadItemViewModel item)
    {
        if (_disposed) return;
        if (item.IsPrivate && !_isPrivateWindow) return;
        if (_hookedDownloads.Contains(item)) return;

        item.PropertyChanged += OnDownloadItemPropertyChanged;
        _hookedDownloads.Add(item);
        RefreshDownloadIndicator();
    }

    private void OnDownloadItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed) return;
        if (sender is DownloadItemViewModel item && !item.IsInProgress && !item.IsPaused)
        {
            item.PropertyChanged -= OnDownloadItemPropertyChanged;
            _hookedDownloads.Remove(item);
        }
        RefreshDownloadIndicator();
    }

    public void RefreshDownloadIndicator()
    {
        var activeList = _downloadManager.Downloads
            .Where(d => d.IsInProgress && (!d.IsPrivate || _isPrivateWindow))
            .ToList();
        var active = activeList.FirstOrDefault();
        if (active is null)
        {
            HasActiveDownload = false;
            ActiveDownloadLabel = string.Empty;
            ActiveDownloadPercent = 0;
            DownloadsToolbarTooltip = "Downloads (Ctrl+J)";
        }
        else
        {
            HasActiveDownload = true;
            ActiveDownloadLabel = activeList.Count == 1
                ? $"{active.FileName} · {active.ProgressPercent:F0}%"
                : $"{activeList.Count} downloading · {active.FileName} ({active.ProgressPercent:F0}%)";
            ActiveDownloadPercent = active.ProgressPercent;
            DownloadsToolbarTooltip = $"Downloads (Ctrl+J) — {ActiveDownloadLabel}";
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _tabManager.TabsChanged -= OnTabManagerTabsChanged;
        _tabManager.ActiveTabChanged -= OnTabManagerActiveTabChanged;
        _tabManager.TabClosing -= OnTabManagerTabClosing;
        _workspaceManager.SpacesChanged -= OnWorkspaceSpacesChanged;
        _workspaceManager.ActiveSpaceChanged -= OnWorkspaceActiveSpaceChanged;
        _downloadManager.Downloads.CollectionChanged -= OnDownloadsCollectionChanged;
        _downloadManager.DownloadStarted -= HookDownloadItem;

        foreach (var item in _hookedDownloads)
        {
            item.PropertyChanged -= OnDownloadItemPropertyChanged;
        }
        _hookedDownloads.Clear();
    }

    public void ApplySettings()
    {
        var previousMode = BehaviorMode;
        BehaviorMode = _settings.SidebarMode;
        HoverCollapseDelayMs = Math.Clamp(_settings.SidebarHoverCollapseDelayMs, 50, 2000);
        IsCompactTabs = _settings.CompactTabRows;
        bool nextExpanded = BehaviorMode switch
        {
            SidebarBehaviorMode.AlwaysExpanded => true,
            SidebarBehaviorMode.AlwaysCollapsed => false,
            SidebarBehaviorMode.ExpandOnHover => previousMode == SidebarBehaviorMode.ExpandOnHover ? IsExpanded : false,
            _ => _settings.IsSidebarExpanded
        };
        SetExpandedVisualState(nextExpanded, persistPermanent: false);
        OnPropertyChanged(nameof(SidebarLayoutWidth));
        OnPropertyChanged(nameof(SidebarLayoutGridLength));
        foreach (var t in PinnedTabs) t.IsCompact = IsCompactTabs;
        foreach (var row in RegularRows)
        {
            if (row is TabItemViewModel t) t.IsCompact = IsCompactTabs;
        }
    }

    public void SetHoverExpanded(bool hovered)
    {
        if (BehaviorMode != SidebarBehaviorMode.ExpandOnHover)
        {
            return;
        }
        SetExpandedVisualState(hovered, persistPermanent: false);
    }

    [RelayCommand]
    public void ToggleExpanded()
    {
        bool target = !IsExpanded;
        if (BehaviorMode != SidebarBehaviorMode.ExpandOnHover)
        {
            _settings.IsSidebarExpanded = target;
            _settings.SidebarMode = target
                ? SidebarBehaviorMode.AlwaysExpanded
                : SidebarBehaviorMode.AlwaysCollapsed;
            BehaviorMode = _settings.SidebarMode;
        }
        SetExpandedVisualState(target, persistPermanent: BehaviorMode != SidebarBehaviorMode.ExpandOnHover);
    }

    private void SetExpandedVisualState(bool expanded, bool persistPermanent)
    {
        if (persistPermanent)
        {
            _settings.IsSidebarExpanded = expanded;
        }

        if (IsExpanded == expanded) return;
        IsExpanded = expanded;
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(SidebarLayoutWidth));
        OnPropertyChanged(nameof(SidebarLayoutGridLength));
        foreach (var t in PinnedTabs) t.IsExpanded = IsExpanded;
        foreach (var row in RegularRows)
        {
            if (row is TabItemViewModel t) t.IsExpanded = IsExpanded;
            else if (row is SidebarGroupHeaderViewModel g) g.IsExpanded = IsExpanded;
        }
    }

    [RelayCommand]
    private void NewTab() => _tabManager.CreateTab();

    [RelayCommand]
    private void ReopenClosedTab() => _tabManager.ReopenLastClosedTab();

    [RelayCommand]
    private void OpenPerformanceDialog() => OpenPerformanceDialogRequested?.Invoke();

    [RelayCommand]
    private void OpenBookmarks() => OpenLibraryDialogRequested?.Invoke("bookmarks");

    [RelayCommand]
    private void OpenHistory() => OpenLibraryDialogRequested?.Invoke("history");

    [RelayCommand]
    private void OpenDownloads() => OpenLibraryDialogRequested?.Invoke("downloads");

    public void SelectTab(Guid tabId) => _tabManager.SelectTab(tabId);
    public void CloseTab(Guid tabId) => _tabManager.CloseTab(tabId);
    public void DuplicateTab(Guid tabId) => _tabManager.DuplicateTab(tabId);
    public void TogglePin(Guid tabId) => _tabManager.TogglePin(tabId);
    public void CloseOtherTabs(Guid tabId) => _tabManager.CloseOtherTabs(tabId);
    public void CloseTabsBelow(Guid tabId) => _tabManager.CloseTabsBelow(tabId);
    public void RequestToggleMute(Guid tabId) => ToggleMuteRequested?.Invoke(tabId);
    public void RequestSuspendTab(Guid tabId) => SuspendTabRequested?.Invoke(tabId);
    public void RequestDiscardTab(Guid tabId) => DiscardTabRequested?.Invoke(tabId);
    public void RequestOpenInSplitView(Guid tabId) => OpenInSplitViewRequested?.Invoke(tabId);
    public IReadOnlyList<WindowTargetInfo> GetTransferTargets()
        => _coordinator?.GetTransferTargets(_windowId, _isPrivateWindow) ?? [];
    public Task MoveTabToWindowAsync(Guid tabId, Guid? targetWindowId)
        => _coordinator?.MoveTabToWindowAsync(_windowId, tabId, targetWindowId) ?? Task.CompletedTask;

    public void ToggleGroupCollapsed(Guid groupId) => _tabManager.ToggleGroupCollapsed(groupId);
    public void RenameGroup(Guid groupId, string title) => _tabManager.RenameGroup(groupId, title);
    public void Ungroup(Guid groupId) => _tabManager.Ungroup(groupId);

    public void CloseGroupTabs(Guid groupId)
    {
        var toClose = _tabManager.Tabs.Where(t => t.GroupId == groupId).Select(t => t.Id).ToList();
        foreach (var id in toClose)
        {
            _tabManager.CloseTab(id);
        }
        _tabManager.Ungroup(groupId);
    }

    public void SwitchSpace(Guid spaceId) => _workspaceManager.SwitchSpace(spaceId);
    public SpaceModel CreateSpace(string name) => _workspaceManager.CreateSpace(name);
    public void RenameActiveSpace(string newName) => _workspaceManager.RenameSpace(_workspaceManager.ActiveSpace.Id, newName);
    public bool DeleteActiveSpace() => _workspaceManager.DeleteSpace(_workspaceManager.ActiveSpace.Id);
    public bool CanDeleteActiveSpace => _workspaceManager.Spaces.Count > 1;

    public void CreateNewTabBelow(Guid tabId)
    {
        var anchor = _tabManager.Tabs.FirstOrDefault(t => t.Id == tabId);
        var created = _tabManager.CreateTab(groupId: anchor?.GroupId, spaceId: anchor?.SpaceId);
        if (anchor is not null)
        {
            var tabs = _tabManager.GetTabsForSpace(anchor.SpaceId).ToList();
            var anchorIdx = tabs.FindIndex(t => t.Id == anchor.Id);
            if (anchorIdx >= 0)
            {
                _tabManager.MoveTab(created.Id, anchorIdx + 1);
            }
        }
    }

    public void CreateGroupForTab(Guid tabId, string title, string? colorHex = null)
        => _tabManager.CreateGroup(title, colorHex, tabId);

    public void AssignTabToGroup(Guid tabId, Guid? groupId)
        => _tabManager.AssignTabToGroup(tabId, groupId);

    public void CommitDragReorder(Guid movedTabId, Guid? nextVisibleTabId)
    {
        var spaceTabs = _tabManager.GetTabsForSpace(_tabManager.ActiveSpaceId).ToList();
        int oldIdx = spaceTabs.FindIndex(t => t.Id == movedTabId);
        if (oldIdx < 0)
        {
            return;
        }

        int targetIdx;
        if (nextVisibleTabId is { } nextId)
        {
            int nextIdx = spaceTabs.FindIndex(t => t.Id == nextId);
            targetIdx = nextIdx >= 0
                ? (oldIdx < nextIdx ? Math.Max(0, nextIdx - 1) : nextIdx)
                : spaceTabs.Count - 1;
        }
        else
        {
            targetIdx = spaceTabs.Count - 1;
        }

        _tabManager.MoveTab(movedTabId, targetIdx);
    }

    public void UpdateTabFavicon(Guid tabId, ImageSource? image)
    {
        if (image is not null)
        {
            _tabFavicons[tabId] = image;
        }
        else
        {
            _tabFavicons.Remove(tabId);
        }

        var vm = PinnedTabs.FirstOrDefault(t => t.Id == tabId)
                 ?? RegularRows.OfType<TabItemViewModel>().FirstOrDefault(t => t.Id == tabId);
        vm?.SetFavicon(image);
    }

    public async Task PreloadDiskFaviconsAsync()
    {
        foreach (var tab in _tabManager.GetTabsForSpace(_tabManager.ActiveSpaceId).ToList())
        {
            if (_tabFavicons.ContainsKey(tab.Id) || string.IsNullOrWhiteSpace(tab.FaviconUrl))
            {
                continue;
            }

            var img = await _faviconCache.TryLoadFromDiskAsync(tab.FaviconUrl);
            if (!_disposed && img is not null)
            {
                UpdateTabFavicon(tab.Id, img);
            }
        }
    }

    public void RefreshSpaces()
    {
        var active = _workspaceManager.ActiveSpace;
        SpaceDisplayName = active.Name;
        SpaceAccentBrush = HexToBrushConverter.TryParseHexColor(active.AccentHex, out var c)
            ? new SolidColorBrush(c)
            : new SolidColorBrush(Colors.CornflowerBlue);

        Spaces.Clear();
        foreach (var s in _workspaceManager.Spaces)
        {
            Spaces.Add(new SpaceItemViewModel(s, s.Id == active.Id));
        }

        RefreshFromManager();
        _ = PreloadDiskFaviconsAsync();
    }

    public void RefreshFromManager()
    {
        var spaceTabs = _tabManager.GetTabsForSpace(_tabManager.ActiveSpaceId);
        var groups = _tabManager.GetGroupsForSpace(_tabManager.ActiveSpaceId)
            .ToDictionary(g => g.Id);
        var activeId = _tabManager.ActiveTab?.Id;

        SyncPinned(spaceTabs.Where(t => t.IsPinned).ToList(), groups, activeId);
        SyncRegularRows(spaceTabs.Where(t => !t.IsPinned).ToList(), groups, activeId);

        HasPinnedTabs = PinnedTabs.Count > 0;
        CanReopenClosedTab = _tabManager.CanReopenClosedTab;
        TabCount = spaceTabs.Count;
        OnPropertyChanged(nameof(ActiveSpaceGroups));
    }

    public void UpdateTabPropertiesInPlace(Guid tabId)
    {
        var vm = PinnedTabs.FirstOrDefault(t => t.Id == tabId)
                 ?? RegularRows.OfType<TabItemViewModel>().FirstOrDefault(t => t.Id == tabId);
        if (vm is null)
        {
            RefreshFromManager();
            return;
        }

        var group = vm.Model.GroupId is { } gid
            ? _tabManager.GetGroupsForSpace(_tabManager.ActiveSpaceId).FirstOrDefault(g => g.Id == gid)
            : null;
        vm.SyncFromModel(group, _tabManager.ActiveTab?.Id == tabId);
    }

    private void SyncPinned(
        IReadOnlyList<BrowserTabModel> source,
        Dictionary<Guid, TabGroupModel> groups,
        Guid? activeId)
    {
        var desired = new List<TabItemViewModel>(source.Count);
        foreach (var model in source)
        {
            desired.Add(CreateTabVm(model, groups, activeId));
        }

        SyncObservableDiff(
            PinnedTabs,
            desired,
            static (a, b) => a.Id == b.Id,
            (existing, fresh) =>
            {
                existing.IsExpanded = IsExpanded;
                groups.TryGetValue(fresh.Model.GroupId ?? Guid.Empty, out var grp);
                existing.SyncFromModel(grp, fresh.Model.Id == activeId);
                if (_tabFavicons.TryGetValue(existing.Id, out var img))
                {
                    existing.SetFavicon(img);
                }
            });
    }

    private void SyncRegularRows(
        IReadOnlyList<BrowserTabModel> source,
        Dictionary<Guid, TabGroupModel> groups,
        Guid? activeId)
    {
        var desired = new List<object>();
        var emittedGroups = new HashSet<Guid>();

        foreach (var model in source)
        {
            if (model.GroupId is { } gid && groups.TryGetValue(gid, out var grp))
            {
                if (emittedGroups.Add(gid))
                {
                    int groupTabCount = source.Count(t => t.GroupId == gid);
                    desired.Add(new SidebarGroupHeaderViewModel(grp, groupTabCount, IsExpanded));
                }

                // Always keep active tab visible even if group is collapsed
                if (!grp.IsCollapsed || model.Id == activeId)
                {
                    desired.Add(CreateTabVm(model, groups, activeId));
                }
            }
            else
            {
                desired.Add(CreateTabVm(model, groups, activeId));
            }
        }

        SyncObservableDiff(
            RegularRows,
            desired,
            static (a, b) => (a, b) switch
            {
                (TabItemViewModel ta, TabItemViewModel tb) => ta.Id == tb.Id,
                (SidebarGroupHeaderViewModel ga, SidebarGroupHeaderViewModel gb) => ga.Id == gb.Id,
                _ => false
            },
            (existing, fresh) =>
            {
                if (existing is TabItemViewModel curTab && fresh is TabItemViewModel newTab)
                {
                    curTab.IsExpanded = IsExpanded;
                    groups.TryGetValue(newTab.Model.GroupId ?? Guid.Empty, out var grp);
                    curTab.SyncFromModel(grp, newTab.Model.Id == activeId);
                    if (_tabFavicons.TryGetValue(curTab.Id, out var img))
                    {
                        curTab.SetFavicon(img);
                    }
                }
                else if (existing is SidebarGroupHeaderViewModel curGrp && fresh is SidebarGroupHeaderViewModel newGrp)
                {
                    curGrp.Sync(newGrp.Model, newGrp.TabCount, IsExpanded);
                }
            });
    }

    private static void SyncObservableDiff<T>(
        ObservableCollection<T> collection,
        IReadOnlyList<T> desired,
        Func<T, T, bool> sameIdentity,
        Action<T, T> updateExisting)
    {
        // Remove obsolete items in reverse so indices stay valid
        for (int i = collection.Count - 1; i >= 0; i--)
        {
            var cur = collection[i];
            if (!desired.Any(d => sameIdentity(cur, d)))
            {
                collection.RemoveAt(i);
            }
        }

        // Align positions via Move / Insert without clearing surviving containers (prevents scroll jump & flicker)
        for (int i = 0; i < desired.Count; i++)
        {
            var target = desired[i];
            int existingIdx = -1;
            for (int j = i; j < collection.Count; j++)
            {
                if (sameIdentity(collection[j], target))
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx == -1)
            {
                collection.Insert(i, target);
            }
            else
            {
                if (existingIdx != i)
                {
                    collection.Move(existingIdx, i);
                }
                updateExisting(collection[i], target);
            }
        }

        while (collection.Count > desired.Count)
        {
            collection.RemoveAt(collection.Count - 1);
        }
    }

    private TabItemViewModel CreateTabVm(
        BrowserTabModel model,
        Dictionary<Guid, TabGroupModel> groups,
        Guid? activeId)
    {
        var vm = new TabItemViewModel(model)
        {
            IsExpanded = IsExpanded,
            IsCompact = IsCompactTabs
        };
        groups.TryGetValue(model.GroupId ?? Guid.Empty, out var grp);
        vm.SyncFromModel(grp, model.Id == activeId);
        if (_tabFavicons.TryGetValue(model.Id, out var img))
        {
            vm.SetFavicon(img);
        }
        return vm;
    }
}
