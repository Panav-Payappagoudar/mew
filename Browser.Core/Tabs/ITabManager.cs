using System;
using System.Collections.Generic;

namespace Browser.Core.Tabs;

public interface ITabManager
{
    IReadOnlyList<BrowserTabModel> Tabs { get; }
    IReadOnlyList<TabGroupModel> Groups { get; }
    BrowserTabModel? ActiveTab { get; }
    Guid ActiveSpaceId { get; }
    bool OpenNewTabsAtEnd { get; set; }
    bool CanReopenClosedTab { get; }
    IReadOnlyList<ClosedTabEntry> ClosedHistory { get; }

    event Action? TabsChanged;
    event Action<BrowserTabModel?>? ActiveTabChanged;
    event Action<BrowserTabModel>? TabClosing;
    event Action<BrowserTabModel>? TabRestored;
    event Action<ClosedTabEntry>? TabClosedRecorded;

    BrowserTabModel CreateTab(string url = "", string title = "New Tab", bool activate = true, bool isPinned = false, Guid? groupId = null, Guid? spaceId = null, bool isPrivate = false);
    BrowserTabModel DuplicateTab(Guid tabId, bool activate = true);
    void SelectTab(Guid tabId);
    void SelectNextTab();
    void SelectPreviousTab();
    void SelectTabByIndex(int zeroBasedIndex);
    void CloseTab(Guid tabId);
    bool TryCloseTabOrRequestWindowClose(Guid tabId);
    void RemoveTabWithoutRecordingHistory(Guid tabId);
    void CloseOtherTabs(Guid keepTabId);
    void CloseTabsBelow(Guid tabId);
    BrowserTabModel? ReopenLastClosedTab();
    void LoadClosedHistory(IEnumerable<ClosedTabEntry> entries);
    void TogglePin(Guid tabId);
    void MoveTab(Guid tabId, int targetIndexInCurrentSpace);

    TabGroupModel CreateGroup(string title, string? colorHex = null, params Guid[] tabIds);
    void AssignTabToGroup(Guid tabId, Guid? groupId);
    void ToggleGroupCollapsed(Guid groupId);
    void RenameGroup(Guid groupId, string newTitle);
    void Ungroup(Guid groupId);

    void SwitchSpace(Guid spaceId, Guid? preferredActiveTabId = null);
    void RemoveSpaceTabsAndGroups(Guid spaceId);
    IReadOnlyList<BrowserTabModel> GetTabsForSpace(Guid spaceId);
    IReadOnlyList<TabGroupModel> GetGroupsForSpace(Guid spaceId);
    void ReplaceState(IEnumerable<BrowserTabModel> tabs, IEnumerable<TabGroupModel> groups, Guid activeSpaceId, Guid? activeTabId);
}
