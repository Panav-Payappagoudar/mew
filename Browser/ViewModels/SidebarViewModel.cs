using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Browser.Core.Core;
using Browser.Core.Tabs;
using Browser.Core.Workspaces;
using Browser.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class SidebarViewModel : ObservableObject
{
    private readonly ITabManager _tabManager;
    private readonly WorkspaceManager _workspaceManager;
    private readonly BrowserSettings _settings;
    private readonly Dictionary<Guid, ImageSource> _tabFavicons = new();

    public ObservableCollection<TabItemViewModel> PinnedTabs { get; } = [];
    public ObservableCollection<TabItemViewModel> RegularTabs { get; } = [];
    public ObservableCollection<SpaceItemViewModel> Spaces { get; } = [];
    public IReadOnlyList<TabGroupModel> ActiveSpaceGroups => _tabManager.GetGroupsForSpace(_tabManager.ActiveSpaceId);

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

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

    public double SidebarWidth => IsExpanded ? 238 : 54;

    public event Action<Guid>? ToggleMuteRequested;
    public event Action<Guid>? SuspendTabRequested;
    public event Action<Guid>? DiscardTabRequested;
    public event Action<Guid>? OpenInSplitViewRequested;
    public event Action? OpenPerformanceDialogRequested;
    public event Action<string>? OpenLibraryDialogRequested;

    public SidebarViewModel(
        ITabManager tabManager,
        WorkspaceManager workspaceManager,
        BrowserSettings settings)
    {
        _tabManager = tabManager;
        _workspaceManager = workspaceManager;
        _settings = settings;
        IsExpanded = settings.IsSidebarExpanded;

        _tabManager.TabsChanged += RefreshFromManager;
        _tabManager.ActiveTabChanged += _ => RefreshFromManager();
        _tabManager.TabClosing += tab => _tabFavicons.Remove(tab.Id);
        _workspaceManager.SpacesChanged += RefreshSpaces;
        _workspaceManager.ActiveSpaceChanged += _ => RefreshSpaces();
    }

    [RelayCommand]
    public void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
        _settings.IsSidebarExpanded = IsExpanded;
        OnPropertyChanged(nameof(SidebarWidth));
        foreach (var t in PinnedTabs) t.IsExpanded = IsExpanded;
        foreach (var t in RegularTabs) t.IsExpanded = IsExpanded;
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

    public void CommitDragReorder(Guid movedTabId, int newRegularIndex)
    {
        var pinnedCount = PinnedTabs.Count;
        _tabManager.MoveTab(movedTabId, pinnedCount + newRegularIndex);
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
                 ?? RegularTabs.FirstOrDefault(t => t.Id == tabId);
        vm?.SetFavicon(image);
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
    }

    public void RefreshFromManager()
    {
        var spaceTabs = _tabManager.GetTabsForSpace(_tabManager.ActiveSpaceId);
        var groups = _tabManager.GetGroupsForSpace(_tabManager.ActiveSpaceId)
            .ToDictionary(g => g.Id);
        var activeId = _tabManager.ActiveTab?.Id;

        SyncCollection(PinnedTabs, spaceTabs.Where(t => t.IsPinned).ToList(), groups, activeId);
        SyncCollection(RegularTabs, spaceTabs.Where(t => !t.IsPinned).ToList(), groups, activeId);

        HasPinnedTabs = PinnedTabs.Count > 0;
        CanReopenClosedTab = _tabManager.CanReopenClosedTab;
        TabCount = spaceTabs.Count;
        OnPropertyChanged(nameof(ActiveSpaceGroups));
    }

    private void SyncCollection(
        ObservableCollection<TabItemViewModel> target,
        IReadOnlyList<BrowserTabModel> source,
        Dictionary<Guid, TabGroupModel> groups,
        Guid? activeId)
    {
        bool sameOrder = target.Count == source.Count;
        if (sameOrder)
        {
            for (int i = 0; i < source.Count; i++)
            {
                if (target[i].Id != source[i].Id)
                {
                    sameOrder = false;
                    break;
                }
            }
        }

        if (!sameOrder)
        {
            target.Clear();
            foreach (var model in source)
            {
                var vm = new TabItemViewModel(model) { IsExpanded = IsExpanded };
                groups.TryGetValue(model.GroupId ?? Guid.Empty, out var grp);
                vm.SyncFromModel(grp, model.Id == activeId);
                if (_tabFavicons.TryGetValue(model.Id, out var img))
                {
                    vm.SetFavicon(img);
                }
                target.Add(vm);
            }
            return;
        }

        for (int i = 0; i < source.Count; i++)
        {
            var model = source[i];
            groups.TryGetValue(model.GroupId ?? Guid.Empty, out var grp);
            target[i].IsExpanded = IsExpanded;
            target[i].SyncFromModel(grp, model.Id == activeId);
            if (_tabFavicons.TryGetValue(model.Id, out var img))
            {
                target[i].SetFavicon(img);
            }
        }
    }
}
