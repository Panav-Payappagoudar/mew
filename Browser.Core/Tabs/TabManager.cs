using System;
using System.Collections.Generic;
using System.Linq;

namespace Browser.Core.Tabs;

public sealed class TabManager : ITabManager
{
    private const int MaxClosedTabHistory = 30;
    private readonly List<BrowserTabModel> _tabs = [];
    private readonly List<TabGroupModel> _groups = [];
    private readonly Stack<ClosedTabEntry> _closedStack = new();

    public Guid ActiveSpaceId { get; private set; }
    public BrowserTabModel? ActiveTab { get; private set; }
    public bool OpenNewTabsAtEnd { get; set; } = true;

    public IReadOnlyList<BrowserTabModel> Tabs => _tabs;
    public IReadOnlyList<TabGroupModel> Groups => _groups;
    public bool CanReopenClosedTab => _closedStack.Count > 0;
    public IReadOnlyList<ClosedTabEntry> ClosedHistory => _closedStack.ToArray();

    public event Action? TabsChanged;
    public event Action<BrowserTabModel?>? ActiveTabChanged;
    public event Action<BrowserTabModel>? TabClosing;
    public event Action<BrowserTabModel>? TabRestored;
    public event Action<ClosedTabEntry>? TabClosedRecorded;

    public TabManager(Guid? initialSpaceId = null)
    {
        ActiveSpaceId = initialSpaceId ?? Guid.NewGuid();
    }

    public IReadOnlyList<BrowserTabModel> GetTabsForSpace(Guid spaceId)
        => _tabs.Where(t => t.SpaceId == spaceId).OrderBy(t => t.OrderIndex).ToList();

    public IReadOnlyList<TabGroupModel> GetGroupsForSpace(Guid spaceId)
        => _groups.Where(g => g.SpaceId == spaceId).OrderBy(g => g.OrderIndex).ToList();

    public BrowserTabModel CreateTab(
        string url = "",
        string title = "New Tab",
        bool activate = true,
        bool isPinned = false,
        Guid? groupId = null,
        Guid? spaceId = null,
        bool isPrivate = false)
    {
        var targetSpace = spaceId ?? ActiveSpaceId;
        var tab = new BrowserTabModel
        {
            SpaceId = targetSpace,
            Url = url,
            Title = string.IsNullOrWhiteSpace(title) ? "New Tab" : title,
            IsPinned = isPinned,
            GroupId = isPinned ? null : groupId,
            IsPrivate = isPrivate,
            LifecycleState = TabLifecycleState.Unloaded
        };

        var spaceTabs = GetTabsForSpace(targetSpace);
        int pinnedCount = spaceTabs.Count(t => t.IsPinned);
        int insertIndex;
        if (isPinned)
        {
            insertIndex = pinnedCount;
        }
        else if (!OpenNewTabsAtEnd && targetSpace == ActiveSpaceId && ActiveTab is { } active && active.SpaceId == targetSpace)
        {
            int activeIdx = spaceTabs.ToList().FindIndex(t => t.Id == active.Id);
            insertIndex = activeIdx >= 0 ? Math.Max(pinnedCount, activeIdx + 1) : spaceTabs.Count;
        }
        else
        {
            insertIndex = spaceTabs.Count;
        }

        InsertTabAtSpaceIndex(tab, targetSpace, insertIndex);

        if (activate && targetSpace == ActiveSpaceId)
        {
            SetActiveTab(tab);
        }

        TabsChanged?.Invoke();
        return tab;
    }

    public BrowserTabModel DuplicateTab(Guid tabId, bool activate = true)
    {
        var source = FindTab(tabId) ?? throw new ArgumentException("Tab not found", nameof(tabId));
        var clone = new BrowserTabModel
        {
            SpaceId = source.SpaceId,
            GroupId = source.GroupId,
            Url = source.Url,
            Title = source.Title,
            FaviconUrl = source.FaviconUrl,
            IsPinned = source.IsPinned,
            IsPrivate = source.IsPrivate,
            ZoomFactor = source.ZoomFactor,
            LifecycleState = TabLifecycleState.Unloaded
        };

        var spaceTabs = GetTabsForSpace(source.SpaceId);
        var sourceIdx = spaceTabs.ToList().FindIndex(t => t.Id == source.Id);
        var insertAt = sourceIdx >= 0 ? sourceIdx + 1 : spaceTabs.Count;
        InsertTabAtSpaceIndex(clone, source.SpaceId, insertAt);

        if (activate && clone.SpaceId == ActiveSpaceId)
        {
            SetActiveTab(clone);
        }

        TabsChanged?.Invoke();
        return clone;
    }

    public void SelectTab(Guid tabId)
    {
        var tab = FindTab(tabId);
        if (tab is null)
        {
            return;
        }

        if (tab.SpaceId != ActiveSpaceId)
        {
            ActiveSpaceId = tab.SpaceId;
        }

        if (ActiveTab?.Id == tab.Id)
        {
            return;
        }

        SetActiveTab(tab);
        TabsChanged?.Invoke();
    }

    public void SelectNextTab()
    {
        var spaceTabs = GetTabsForSpace(ActiveSpaceId);
        if (spaceTabs.Count <= 1 || ActiveTab is null)
        {
            return;
        }

        var idx = spaceTabs.ToList().FindIndex(t => t.Id == ActiveTab.Id);
        var next = spaceTabs[(idx + 1) % spaceTabs.Count];
        SelectTab(next.Id);
    }

    public void SelectPreviousTab()
    {
        var spaceTabs = GetTabsForSpace(ActiveSpaceId);
        if (spaceTabs.Count <= 1 || ActiveTab is null)
        {
            return;
        }

        var idx = spaceTabs.ToList().FindIndex(t => t.Id == ActiveTab.Id);
        var prev = spaceTabs[(idx - 1 + spaceTabs.Count) % spaceTabs.Count];
        SelectTab(prev.Id);
    }

    public void SelectTabByIndex(int zeroBasedIndex)
    {
        var spaceTabs = GetTabsForSpace(ActiveSpaceId);
        if (spaceTabs.Count == 0)
        {
            return;
        }

        var clamped = Math.Clamp(zeroBasedIndex, 0, spaceTabs.Count - 1);
        SelectTab(spaceTabs[clamped].Id);
    }

    public void CloseTab(Guid tabId) => CloseTabInternal(tabId, recordHistory: true);

    public bool TryCloseTabOrRequestWindowClose(Guid tabId)
    {
        var tab = FindTab(tabId);
        if (tab is null) return true;

        if (_tabs.Count <= 1)
        {
            RecordClosedTab(tab);
            return false;
        }

        var spaceId = tab.SpaceId;
        var spaceTabsBefore = GetTabsForSpace(spaceId).ToList();
        var closedIdx = spaceTabsBefore.FindIndex(t => t.Id == tab.Id);

        RecordClosedTab(tab);
        TabClosing?.Invoke(tab);
        _tabs.Remove(tab);
        ReindexSpaceTabs(spaceId);

        var remaining = GetTabsForSpace(spaceId);
        if (remaining.Count > 0)
        {
            if (ActiveTab?.Id == tab.Id)
            {
                var nextIdx = Math.Clamp(closedIdx, 0, remaining.Count - 1);
                SetActiveTab(remaining[nextIdx]);
            }
        }
        else if (_tabs.Count > 0)
        {
            var fallback = _tabs.OrderBy(t => t.OrderIndex).First();
            ActiveSpaceId = fallback.SpaceId;
            SetActiveTab(fallback);
        }

        TabsChanged?.Invoke();
        return true;
    }

    public void RemoveTabWithoutRecordingHistory(Guid tabId) => CloseTabInternal(tabId, recordHistory: false);

    private void CloseTabInternal(Guid tabId, bool recordHistory)
    {
        var tab = FindTab(tabId);
        if (tab is null)
        {
            return;
        }

        var spaceId = tab.SpaceId;
        var spaceTabsBefore = GetTabsForSpace(spaceId).ToList();
        var closedIdx = spaceTabsBefore.FindIndex(t => t.Id == tab.Id);

        if (recordHistory)
        {
            RecordClosedTab(tab);
        }
        TabClosing?.Invoke(tab);
        _tabs.Remove(tab);
        ReindexSpaceTabs(spaceId);

        var remaining = GetTabsForSpace(spaceId);
        if (remaining.Count == 0)
        {
            var replacement = new BrowserTabModel
            {
                SpaceId = spaceId,
                Title = "New Tab",
                IsPrivate = tab.IsPrivate,
                LifecycleState = TabLifecycleState.Unloaded
            };
            InsertTabAtSpaceIndex(replacement, spaceId, 0);
            if (spaceId == ActiveSpaceId)
            {
                SetActiveTab(replacement);
            }
        }
        else if (ActiveTab?.Id == tab.Id)
        {
            var nextIdx = Math.Clamp(closedIdx, 0, remaining.Count - 1);
            SetActiveTab(remaining[nextIdx]);
        }

        TabsChanged?.Invoke();
    }

    public void CloseOtherTabs(Guid keepTabId)
    {
        var keep = FindTab(keepTabId);
        if (keep is null)
        {
            return;
        }

        var toClose = _tabs
            .Where(t => t.SpaceId == keep.SpaceId && t.Id != keep.Id && !t.IsPinned)
            .ToList();

        foreach (var tab in toClose)
        {
            RecordClosedTab(tab);
            TabClosing?.Invoke(tab);
            _tabs.Remove(tab);
        }

        ReindexSpaceTabs(keep.SpaceId);
        if (ActiveTab is null || !_tabs.Contains(ActiveTab))
        {
            SetActiveTab(keep);
        }

        TabsChanged?.Invoke();
    }

    public void CloseTabsBelow(Guid tabId)
    {
        var anchor = FindTab(tabId);
        if (anchor is null)
        {
            return;
        }

        var spaceTabs = GetTabsForSpace(anchor.SpaceId).ToList();
        var anchorIdx = spaceTabs.FindIndex(t => t.Id == anchor.Id);
        if (anchorIdx < 0 || anchorIdx == spaceTabs.Count - 1)
        {
            return;
        }

        var toClose = spaceTabs.Skip(anchorIdx + 1).Where(t => !t.IsPinned).ToList();
        foreach (var tab in toClose)
        {
            RecordClosedTab(tab);
            TabClosing?.Invoke(tab);
            _tabs.Remove(tab);
        }

        ReindexSpaceTabs(anchor.SpaceId);
        if (ActiveTab is not null && !_tabs.Contains(ActiveTab))
        {
            SetActiveTab(anchor);
        }

        TabsChanged?.Invoke();
    }

    public BrowserTabModel? ReopenLastClosedTab()
    {
        while (_closedStack.Count > 0)
        {
            var entry = _closedStack.Pop();
            if (string.IsNullOrWhiteSpace(entry.Url))
            {
                continue;
            }

            var groupExists = entry.GroupId is { } gid && _groups.Any(g => g.Id == gid);
            var restored = CreateTab(
                url: entry.Url,
                title: entry.Title,
                activate: true,
                isPinned: entry.WasPinned,
                groupId: groupExists ? entry.GroupId : null,
                spaceId: entry.SpaceId);

            restored.FaviconUrl = entry.FaviconUrl;
            TabRestored?.Invoke(restored);
            return restored;
        }

        return null;
    }

    public void TogglePin(Guid tabId)
    {
        var tab = FindTab(tabId);
        if (tab is null)
        {
            return;
        }

        tab.IsPinned = !tab.IsPinned;
        if (tab.IsPinned)
        {
            tab.GroupId = null;
        }

        var spaceTabs = GetTabsForSpace(tab.SpaceId).ToList();
        spaceTabs.Remove(tab);

        var pinnedCount = spaceTabs.Count(t => t.IsPinned);
        var insertAt = tab.IsPinned ? pinnedCount : pinnedCount;
        spaceTabs.Insert(insertAt, tab);

        for (var i = 0; i < spaceTabs.Count; i++)
        {
            spaceTabs[i].OrderIndex = i;
        }

        TabsChanged?.Invoke();
    }

    public void MoveTab(Guid tabId, int targetIndexInCurrentSpace)
    {
        var tab = FindTab(tabId);
        if (tab is null)
        {
            return;
        }

        var spaceTabs = GetTabsForSpace(tab.SpaceId).ToList();
        var oldIndex = spaceTabs.FindIndex(t => t.Id == tab.Id);
        if (oldIndex < 0)
        {
            return;
        }

        var pinnedCount = spaceTabs.Count(t => t.IsPinned);
        int minIdx = tab.IsPinned ? 0 : pinnedCount;
        int maxIdx = tab.IsPinned ? Math.Max(0, pinnedCount - 1) : spaceTabs.Count - 1;
        int clamped = Math.Clamp(targetIndexInCurrentSpace, minIdx, maxIdx);

        if (clamped == oldIndex)
        {
            return;
        }

        spaceTabs.RemoveAt(oldIndex);
        spaceTabs.Insert(clamped, tab);
        for (var i = 0; i < spaceTabs.Count; i++)
        {
            spaceTabs[i].OrderIndex = i;
        }

        TabsChanged?.Invoke();
    }

    public TabGroupModel CreateGroup(string title, string? colorHex = null, params Guid[] tabIds)
    {
        var group = new TabGroupModel
        {
            SpaceId = ActiveSpaceId,
            Title = string.IsNullOrWhiteSpace(title) ? "Group" : title.Trim(),
            ColorHex = string.IsNullOrWhiteSpace(colorHex)
                ? TabGroupModel.Palette[_groups.Count % TabGroupModel.Palette.Length]
                : colorHex,
            OrderIndex = _groups.Count(g => g.SpaceId == ActiveSpaceId)
        };
        _groups.Add(group);

        foreach (var tabId in tabIds)
        {
            var tab = FindTab(tabId);
            if (tab is not null && !tab.IsPinned && tab.SpaceId == group.SpaceId)
            {
                tab.GroupId = group.Id;
            }
        }

        TabsChanged?.Invoke();
        return group;
    }

    public void AssignTabToGroup(Guid tabId, Guid? groupId)
    {
        var tab = FindTab(tabId);
        if (tab is null || tab.IsPinned)
        {
            return;
        }

        if (groupId is { } gid && _groups.All(g => g.Id != gid))
        {
            return;
        }

        tab.GroupId = groupId;
        TabsChanged?.Invoke();
    }

    public void ToggleGroupCollapsed(Guid groupId)
    {
        var group = _groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null)
        {
            return;
        }

        group.IsCollapsed = !group.IsCollapsed;
        TabsChanged?.Invoke();
    }

    public void RenameGroup(Guid groupId, string newTitle)
    {
        var group = _groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null || string.IsNullOrWhiteSpace(newTitle))
        {
            return;
        }

        group.Title = newTitle.Trim();
        TabsChanged?.Invoke();
    }

    public void Ungroup(Guid groupId)
    {
        var group = _groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null)
        {
            return;
        }

        foreach (var tab in _tabs.Where(t => t.GroupId == groupId))
        {
            tab.GroupId = null;
        }

        _groups.Remove(group);
        TabsChanged?.Invoke();
    }

    public void RemoveSpaceTabsAndGroups(Guid spaceId)
    {
        var tabsToRemove = _tabs.Where(t => t.SpaceId == spaceId).ToList();
        foreach (var tab in tabsToRemove)
        {
            TabClosing?.Invoke(tab);
            _tabs.Remove(tab);
        }

        _groups.RemoveAll(g => g.SpaceId == spaceId);
        TabsChanged?.Invoke();
    }

    public void SwitchSpace(Guid spaceId, Guid? preferredActiveTabId = null)
    {
        ActiveSpaceId = spaceId;
        var spaceTabs = GetTabsForSpace(spaceId);
        if (spaceTabs.Count == 0)
        {
            var tab = new BrowserTabModel
            {
                SpaceId = spaceId,
                Title = "New Tab",
                LifecycleState = TabLifecycleState.Unloaded
            };
            InsertTabAtSpaceIndex(tab, spaceId, 0);
            SetActiveTab(tab);
        }
        else
        {
            var target = preferredActiveTabId is { } pref
                ? spaceTabs.FirstOrDefault(t => t.Id == pref) ?? spaceTabs.OrderByDescending(t => t.LastActivatedUtc).First()
                : spaceTabs.OrderByDescending(t => t.LastActivatedUtc).First();
            SetActiveTab(target);
        }

        TabsChanged?.Invoke();
    }

    public void ReplaceState(
        IEnumerable<BrowserTabModel> tabs,
        IEnumerable<TabGroupModel> groups,
        Guid activeSpaceId,
        Guid? activeTabId)
    {
        _tabs.Clear();
        _groups.Clear();
        _tabs.AddRange(tabs);
        _groups.AddRange(groups);
        ActiveSpaceId = activeSpaceId;

        var spaceTabs = GetTabsForSpace(activeSpaceId);
        if (spaceTabs.Count == 0)
        {
            var fallback = new BrowserTabModel { SpaceId = activeSpaceId, Title = "New Tab" };
            _tabs.Add(fallback);
            SetActiveTab(fallback);
        }
        else
        {
            var target = activeTabId is { } aid
                ? spaceTabs.FirstOrDefault(t => t.Id == aid) ?? spaceTabs[0]
                : spaceTabs[0];
            SetActiveTab(target);
        }

        TabsChanged?.Invoke();
    }

    private BrowserTabModel? FindTab(Guid tabId) => _tabs.FirstOrDefault(t => t.Id == tabId);

    private void SetActiveTab(BrowserTabModel tab)
    {
        tab.LastActivatedUtc = DateTimeOffset.UtcNow;
        ActiveTab = tab;
        ActiveTabChanged?.Invoke(tab);
    }

    private void InsertTabAtSpaceIndex(BrowserTabModel tab, Guid spaceId, int index)
    {
        var spaceTabs = GetTabsForSpace(spaceId).ToList();
        var clamped = Math.Clamp(index, 0, spaceTabs.Count);
        spaceTabs.Insert(clamped, tab);
        _tabs.Add(tab);

        for (var i = 0; i < spaceTabs.Count; i++)
        {
            spaceTabs[i].OrderIndex = i;
        }
    }

    private void ReindexSpaceTabs(Guid spaceId)
    {
        var spaceTabs = GetTabsForSpace(spaceId);
        for (var i = 0; i < spaceTabs.Count; i++)
        {
            spaceTabs[i].OrderIndex = i;
        }
    }

    public void LoadClosedHistory(IEnumerable<ClosedTabEntry> entries)
    {
        _closedStack.Clear();
        // Entries ordered oldest->newest so the most recently closed entry sits on top of the stack
        foreach (var entry in entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Url))
            .OrderBy(e => e.ClosedUtc)
            .TakeLast(MaxClosedTabHistory))
        {
            _closedStack.Push(entry);
        }
        TabsChanged?.Invoke();
    }

    private void RecordClosedTab(BrowserTabModel tab)
    {
        if (tab.IsPrivate || tab.IsBlankStartPage)
        {
            return;
        }

        if (_closedStack.Count >= MaxClosedTabHistory)
        {
            var kept = _closedStack.Take(MaxClosedTabHistory - 1).Reverse().ToList();
            _closedStack.Clear();
            foreach (var item in kept)
            {
                _closedStack.Push(item);
            }
        }

        var entry = new ClosedTabEntry(
            tab.Url,
            tab.Title,
            tab.FaviconUrl,
            tab.SpaceId,
            tab.GroupId,
            tab.IsPinned,
            DateTimeOffset.UtcNow);
        _closedStack.Push(entry);
        TabClosedRecorded?.Invoke(entry);
    }
}
