namespace Browser.Core.Core;

public enum AppThemeMode
{
    Dark = 0,
    Light = 1,
    System = 2
}

public enum TrackingPreventionMode
{
    None = 0,
    Basic = 1,
    Balanced = 2,
    Strict = 3
}

public sealed class BrowserSettings
{
    public string DefaultSearchEngineId { get; set; } = "google";
    public string CustomSearchUrlTemplate { get; set; } = "https://www.google.com/search?q={query}";
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public bool IsSidebarExpanded { get; set; } = true;
    public bool RestoreLastSession { get; set; } = true;
    public bool AutoSuspendBackgroundTabs { get; set; } = true;
    public int SuspensionTimeoutSeconds { get; set; } = 300;
    public int MaxActiveLiveWebViews { get; set; } = 8;
    public bool AdBlockingEnabled { get; set; } = true;
    public TrackingPreventionMode TrackingPrevention { get; set; } = TrackingPreventionMode.Balanced;
    public bool HttpsUpgradeEnabled { get; set; } = true;
    public bool PasswordAutosaveEnabled { get; set; } = true;
    public bool GeneralAutofillEnabled { get; set; } = true;
    public double DefaultZoomFactor { get; set; } = 1.0;
    public string? CustomDownloadDirectory { get; set; }
    public double ReaderFontSize { get; set; } = 18.0;
    public bool ReaderDarkBackground { get; set; } = true;
    public string CommandPaletteShortcut { get; set; } = Navigation.ShortcutRegistry.DefaultCommandPaletteShortcut;
}
