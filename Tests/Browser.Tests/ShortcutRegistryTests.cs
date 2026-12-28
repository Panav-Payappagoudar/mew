using Browser.Core.Navigation;
using Xunit;

namespace Browser.Tests;

public class ShortcutRegistryTests
{
    [Fact]
    public void CtrlK_And_CtrlE_FocusSearchBar_WhileCommandPaletteUsesConfigurableShortcut()
    {
        var ctrlK = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkK,
            ShortcutModifiers.Control,
            ShortcutFocusContext.WebPage);
        var ctrlE = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkE,
            ShortcutModifiers.Control,
            ShortcutFocusContext.WebPage);
        var ctrlShiftP = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkP,
            ShortcutModifiers.Control | ShortcutModifiers.Shift,
            ShortcutFocusContext.WebPage);

        Assert.Equal(BrowserShortcutCommand.FocusSearchBar, ctrlK);
        Assert.Equal(BrowserShortcutCommand.FocusSearchBar, ctrlE);
        Assert.Equal(BrowserShortcutCommand.OpenCommandPalette, ctrlShiftP);

        // User-configured non-conflicting Command Palette shortcut
        var custom = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkF2,
            ShortcutModifiers.None,
            ShortcutFocusContext.WebPage,
            "F2");
        Assert.Equal(BrowserShortcutCommand.OpenCommandPalette, custom);
    }

    [Fact]
    public void ModalDialogAndPopupContext_SuppressesAllBrowserShortcuts()
    {
        Assert.Equal(BrowserShortcutCommand.None, ShortcutRegistry.Resolve(
            ShortcutRegistry.VkT,
            ShortcutModifiers.Control,
            ShortcutFocusContext.ModalDialogOpen));

        Assert.Equal(BrowserShortcutCommand.None, ShortcutRegistry.Resolve(
            ShortcutRegistry.VkW,
            ShortcutModifiers.Control,
            ShortcutFocusContext.PopupMenuOpen));

        Assert.Equal(BrowserShortcutCommand.None, ShortcutRegistry.Resolve(
            ShortcutRegistry.VkL,
            ShortcutModifiers.Control,
            ShortcutFocusContext.ModalDialogOpen));
    }

    [Fact]
    public void WebEditableContext_DefersCtrlB_ButPreservesCoreBrowserShortcuts()
    {
        var bold = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkB,
            ShortcutModifiers.Control,
            ShortcutFocusContext.WebPageEditable);
        Assert.Equal(BrowserShortcutCommand.None, bold);

        var sidebarOnPage = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkB,
            ShortcutModifiers.Control,
            ShortcutFocusContext.WebPage);
        Assert.Equal(BrowserShortcutCommand.ToggleSidebar, sidebarOnPage);

        var reloadFromInput = ShortcutRegistry.Resolve(
            ShortcutRegistry.VkR,
            ShortcutModifiers.Control | ShortcutModifiers.Shift,
            ShortcutFocusContext.WebPageEditable);
        Assert.Equal(BrowserShortcutCommand.HardReload, reloadFromInput);
    }

    [Fact]
    public void StandardChromiumShortcuts_AllResolveAccurately()
    {
        Assert.Equal(BrowserShortcutCommand.NewTab, ShortcutRegistry.Resolve(ShortcutRegistry.VkT, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.CloseTab, ShortcutRegistry.Resolve(ShortcutRegistry.VkW, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ReopenClosedTab, ShortcutRegistry.Resolve(ShortcutRegistry.VkT, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.NextTab, ShortcutRegistry.Resolve(ShortcutRegistry.VkTab, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.PreviousTab, ShortcutRegistry.Resolve(ShortcutRegistry.VkTab, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.SwitchToTab1, ShortcutRegistry.Resolve(ShortcutRegistry.Vk1, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.SwitchToLastTab, ShortcutRegistry.Resolve(ShortcutRegistry.Vk9, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.FocusAddressBar, ShortcutRegistry.Resolve(ShortcutRegistry.VkL, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.Reload, ShortcutRegistry.Resolve(ShortcutRegistry.VkR, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.HardReload, ShortcutRegistry.Resolve(ShortcutRegistry.VkR, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.FindOnPage, ShortcutRegistry.Resolve(ShortcutRegistry.VkF, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.BookmarkPage, ShortcutRegistry.Resolve(ShortcutRegistry.VkD, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.OpenHistory, ShortcutRegistry.Resolve(ShortcutRegistry.VkH, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.OpenDownloads, ShortcutRegistry.Resolve(ShortcutRegistry.VkJ, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.NewWindow, ShortcutRegistry.Resolve(ShortcutRegistry.VkN, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.NewPrivateWindow, ShortcutRegistry.Resolve(ShortcutRegistry.VkN, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ToggleFullScreen, ShortcutRegistry.Resolve(ShortcutRegistry.VkF11, ShortcutModifiers.None, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ZoomIn, ShortcutRegistry.Resolve(ShortcutRegistry.VkOemPlus, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ZoomOut, ShortcutRegistry.Resolve(ShortcutRegistry.VkOemMinus, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ResetZoom, ShortcutRegistry.Resolve(ShortcutRegistry.VkNumPad0, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.Print, ShortcutRegistry.Resolve(ShortcutRegistry.VkP, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.SavePage, ShortcutRegistry.Resolve(ShortcutRegistry.VkS, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.OpenFile, ShortcutRegistry.Resolve(ShortcutRegistry.VkO, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ClearBrowsingData, ShortcutRegistry.Resolve(ShortcutRegistry.VkDelete, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.GoBack, ShortcutRegistry.Resolve(ShortcutRegistry.VkLeft, ShortcutModifiers.Alt, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.GoForward, ShortcutRegistry.Resolve(ShortcutRegistry.VkRight, ShortcutModifiers.Alt, ShortcutFocusContext.WebPage));
    }

    [Fact]
    public void CommandPaletteShortcutValidation_RejectsReservedBrowserChords()
    {
        Assert.Equal(ShortcutRegistry.DefaultCommandPaletteShortcut, ShortcutRegistry.NormalizeCommandPaletteShortcut("Ctrl+K"));
        Assert.Equal(ShortcutRegistry.DefaultCommandPaletteShortcut, ShortcutRegistry.NormalizeCommandPaletteShortcut("Alt+Space"));
        Assert.Equal(ShortcutRegistry.DefaultCommandPaletteShortcut, ShortcutRegistry.NormalizeCommandPaletteShortcut("Ctrl+C"));
        Assert.Equal("Ctrl+Shift+Space", ShortcutRegistry.NormalizeCommandPaletteShortcut("ctrl+shift+space"));
        Assert.Equal("Ctrl+Alt+K", ShortcutRegistry.NormalizeCommandPaletteShortcut("Ctrl+Alt+K"));
    }
}
