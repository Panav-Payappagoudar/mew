using System;
using System.Collections.Generic;

namespace Browser.Core.Core;

public enum AppThemeMode
{
    Dark = 0,
    Light = 1,
    System = 2,
    Obsidian = 3,
    Nord = 4,
    RosePine = 5,
    Mocha = 6,
    Forest = 7,
    Paper = 8
}

public enum TrackingPreventionMode
{
    None = 0,
    Basic = 1,
    Balanced = 2,
    Strict = 3
}

public enum StartupBehavior
{
    RestorePreviousSession = 0,
    OpenNewTabPage = 1,
    OpenHomepage = 2
}

public enum SidebarBehaviorMode
{
    AlwaysExpanded = 0,
    AlwaysCollapsed = 1,
    ExpandOnHover = 2
}

public sealed class BrowserSettings
{
    // General & Startup
    public StartupBehavior StartupBehavior { get; set; } = StartupBehavior.RestorePreviousSession;
    public bool RestoreLastSession { get; set; } = true;
    public string HomepageUrl { get; set; } = "mew://newtab";
    public bool HomeButtonOpensNewTab { get; set; } = false;
    public string PreferredLanguage { get; set; } = string.Empty;

    // Appearance, Toolbar & Sidebar
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public SidebarBehaviorMode SidebarMode { get; set; } = SidebarBehaviorMode.AlwaysExpanded;
    public int SidebarHoverCollapseDelayMs { get; set; } = 250;
    public bool IsSidebarExpanded { get; set; } = true;
    public bool CompactTabRows { get; set; } = false;
    public bool ShowBookmarksBar { get; set; } = false;
    public bool ShowHomeButtonOnToolbar { get; set; } = true;
    public bool ShowSidebarButtonOnToolbar { get; set; } = true;
    public bool ShowBookmarksButtonOnToolbar { get; set; } = true;
    public bool ShowHistoryButtonOnToolbar { get; set; } = true;
    public bool ShowDownloadsButtonOnToolbar { get; set; } = true;
    public bool ShowSplitViewButtonOnToolbar { get; set; } = true;
    public bool ShowQuickPinsOnStartPage { get; set; } = true;
    public double DefaultZoomFactor { get; set; } = 1.0;
    public double ReaderFontSize { get; set; } = 18.0;
    public bool ReaderDarkBackground { get; set; } = true;

    // Tabs & Performance
    public bool OpenNewTabsAtEnd { get; set; } = true;
    public bool ConfirmCloseMultipleTabs { get; set; } = false;
    public bool AutoSuspendBackgroundTabs { get; set; } = true;
    public int SuspensionTimeoutSeconds { get; set; } = 300;
    public int MaxActiveLiveWebViews { get; set; } = 8;

    // Search
    public string DefaultSearchEngineId { get; set; } = "google";
    public string CustomSearchUrlTemplate { get; set; } = "https://www.google.com/search?q={query}";
    public bool SearchSuggestionsEnabled { get; set; } = true;
    public bool AddressBarSearchEnabled { get; set; } = true;

    // Privacy, Security & Downloads
    public bool AdBlockingEnabled { get; set; } = true;
    public TrackingPreventionMode TrackingPrevention { get; set; } = TrackingPreventionMode.Balanced;
    public bool HttpsUpgradeEnabled { get; set; } = true;
    public bool PasswordAutosaveEnabled { get; set; } = true;
    public bool GeneralAutofillEnabled { get; set; } = true;
    public string? CustomDownloadDirectory { get; set; }
    public bool AskWhereToSaveDownloads { get; set; } = false;
    public bool ShowDownloadNotifications { get; set; } = true;

    // Extensions & Accessibility
    public bool BrowserExtensionsEnabled { get; set; } = true;
    public bool ReducedAnimationsOverride { get; set; } = false;
    public bool TouchpadGesturesEnabled { get; set; } = true;
    public string CommandPaletteShortcut { get; set; } = Navigation.ShortcutRegistry.DefaultCommandPaletteShortcut;
    public Dictionary<string, string> CustomShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void RestoreDefaultToolbar()
    {
        ShowHomeButtonOnToolbar = true;
        ShowSidebarButtonOnToolbar = true;
        ShowBookmarksButtonOnToolbar = true;
        ShowHistoryButtonOnToolbar = true;
        ShowDownloadsButtonOnToolbar = true;
        ShowSplitViewButtonOnToolbar = true;
        ShowBookmarksBar = false;
    }

    public void ResetCategory(string category)
    {
        switch (category.Trim().ToLowerInvariant())
        {
            case "general":
                StartupBehavior = StartupBehavior.RestorePreviousSession;
                RestoreLastSession = true;
                HomepageUrl = "mew://newtab";
                HomeButtonOpensNewTab = false;
                PreferredLanguage = string.Empty;
                break;
            case "appearance":
                Theme = AppThemeMode.Dark;
                SidebarMode = SidebarBehaviorMode.AlwaysExpanded;
                SidebarHoverCollapseDelayMs = 250;
                IsSidebarExpanded = true;
                CompactTabRows = false;
                RestoreDefaultToolbar();
                ShowQuickPinsOnStartPage = true;
                DefaultZoomFactor = 1.0;
                ReaderFontSize = 18.0;
                ReaderDarkBackground = true;
                break;
            case "tabs":
                StartupBehavior = StartupBehavior.RestorePreviousSession;
                RestoreLastSession = true;
                OpenNewTabsAtEnd = true;
                ConfirmCloseMultipleTabs = false;
                AutoSuspendBackgroundTabs = true;
                SuspensionTimeoutSeconds = 300;
                MaxActiveLiveWebViews = 8;
                break;
            case "search":
                DefaultSearchEngineId = "google";
                CustomSearchUrlTemplate = "https://www.google.com/search?q={query}";
                SearchSuggestionsEnabled = true;
                AddressBarSearchEnabled = true;
                break;
            case "privacy":
                AdBlockingEnabled = true;
                TrackingPrevention = TrackingPreventionMode.Balanced;
                HttpsUpgradeEnabled = true;
                PasswordAutosaveEnabled = true;
                GeneralAutofillEnabled = true;
                break;
            case "downloads":
                CustomDownloadDirectory = null;
                AskWhereToSaveDownloads = false;
                ShowDownloadNotifications = true;
                break;
            case "extensions":
                BrowserExtensionsEnabled = true;
                break;
            case "keyboard":
                ReducedAnimationsOverride = false;
                TouchpadGesturesEnabled = true;
                CommandPaletteShortcut = Navigation.ShortcutRegistry.DefaultCommandPaletteShortcut;
                CustomShortcuts.Clear();
                break;
        }
    }

    public void ResetToDefaults()
    {
        ResetCategory("general");
        ResetCategory("appearance");
        ResetCategory("tabs");
        ResetCategory("search");
        ResetCategory("privacy");
        ResetCategory("downloads");
        ResetCategory("extensions");
        ResetCategory("keyboard");
    }
}
