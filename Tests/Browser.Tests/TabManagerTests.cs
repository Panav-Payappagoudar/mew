using Browser.Core.Tabs;
using Xunit;

namespace Browser.Tests;

public class TabManagerTests
{
    [Fact]
    public void CreateTab_ActivatesAndOrdersCorrectly()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://example.com", "Example");
        var t2 = manager.CreateTab("https://github.com", "GitHub");

        Assert.Equal(2, manager.Tabs.Count);
        Assert.Equal(t2.Id, manager.ActiveTab?.Id);
        Assert.Equal(0, t1.OrderIndex);
        Assert.Equal(1, t2.OrderIndex);
    }

    [Fact]
    public void CloseTab_RecordsNonPrivateUrlAndReopensLastClosed()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://example.com", "Example");
        var t2 = manager.CreateTab("https://wikipedia.org", "Wikipedia");

        manager.CloseTab(t2.Id);

        Assert.Single(manager.Tabs);
        Assert.Equal(t1.Id, manager.ActiveTab?.Id);
        Assert.True(manager.CanReopenClosedTab);

        var reopened = manager.ReopenLastClosedTab();
        Assert.NotNull(reopened);
        Assert.Equal("https://wikipedia.org", reopened!.Url);
        Assert.Equal(reopened.Id, manager.ActiveTab?.Id);
    }

    [Fact]
    public void CloseLastTab_CreatesFreshStartTab()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://example.com", "Example");

        manager.CloseTab(t1.Id);

        Assert.Single(manager.Tabs);
        Assert.True(manager.Tabs[0].IsBlankStartPage);
    }

    [Fact]
    public void TogglePin_MovesPinnedTabsAheadOfUnpinned()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://a.com", "A");
        var t2 = manager.CreateTab("https://b.com", "B");
        var t3 = manager.CreateTab("https://c.com", "C");

        manager.TogglePin(t3.Id);

        var ordered = manager.GetTabsForSpace(manager.ActiveSpaceId);
        Assert.True(t3.IsPinned);
        Assert.Equal(t3.Id, ordered[0].Id);
        Assert.Equal(t1.Id, ordered[1].Id);
        Assert.Equal(t2.Id, ordered[2].Id);
    }

    [Fact]
    public void MoveTab_RespectsPinnedBoundary()
    {
        var manager = new TabManager();
        var pinned = manager.CreateTab("https://p.com", "Pinned", isPinned: true);
        var u1 = manager.CreateTab("https://u1.com", "U1");
        var u2 = manager.CreateTab("https://u2.com", "U2");

        // Attempt moving unpinned u2 to index 0 (before pinned) -> clamped to index 1
        manager.MoveTab(u2.Id, 0);

        var ordered = manager.GetTabsForSpace(manager.ActiveSpaceId);
        Assert.Equal(pinned.Id, ordered[0].Id);
        Assert.Equal(u2.Id, ordered[1].Id);
        Assert.Equal(u1.Id, ordered[2].Id);
    }

    [Fact]
    public void CloseOtherTabs_KeepsAnchorAndPinnedTabs()
    {
        var manager = new TabManager();
        var pinned = manager.CreateTab("https://p.com", "Pinned", isPinned: true);
        var keep = manager.CreateTab("https://keep.com", "Keep");
        manager.CreateTab("https://drop.com", "Drop");

        manager.CloseOtherTabs(keep.Id);

        Assert.Equal(2, manager.Tabs.Count);
        Assert.Contains(manager.Tabs, t => t.Id == pinned.Id);
        Assert.Contains(manager.Tabs, t => t.Id == keep.Id);
    }

    [Fact]
    public void TabGroup_AssignAndUngroupWorks()
    {
        var manager = new TabManager();
        var t1 = manager.CreateTab("https://a.com", "A");
        var t2 = manager.CreateTab("https://b.com", "B");

        var group = manager.CreateGroup("Work", "#5B8AF0", t1.Id, t2.Id);
        Assert.Equal(group.Id, t1.GroupId);
        Assert.Equal(group.Id, t2.GroupId);

        manager.Ungroup(group.Id);
        Assert.Null(t1.GroupId);
        Assert.Null(t2.GroupId);
        Assert.Empty(manager.Groups);
    }

    [Fact]
    public void PrivateTab_IsNotRecordedInClosedHistory()
    {
        var manager = new TabManager();
        var priv = manager.CreateTab("https://secret.example", "Secret", isPrivate: true);
        manager.CloseTab(priv.Id);

        Assert.False(manager.CanReopenClosedTab);
    }

    [Fact]
    public void WorkspaceDelete_RemovesSpaceTabsWithoutCreatingOrphanTabs()
    {
        var manager = new TabManager();
        var spaces = new Browser.Core.Workspaces.WorkspaceManager(manager);
        var personalId = spaces.ActiveSpace.Id;
        var work = spaces.CreateSpace("Work");
        manager.CreateTab("https://work.example", "Work Tab");
        manager.CreateGroup("WorkGroup", null, manager.ActiveTab!.Id);

        Assert.True(spaces.DeleteSpace(work.Id));
        Assert.Equal(personalId, spaces.ActiveSpace.Id);
        Assert.Empty(manager.GetTabsForSpace(work.Id));
        Assert.Empty(manager.GetGroupsForSpace(work.Id));
        Assert.All(manager.Tabs, t => Assert.Equal(personalId, t.SpaceId));
    }
}
