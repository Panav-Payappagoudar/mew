using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Utilities;
using Browser.Services;
using Browser.UI;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Browser.Views;

public sealed partial class SettingsWindow : Window
{
    public sealed class ThemeSwatchItem
    {
        public required ThemeDefinition Def { get; init; }
        public AppThemeMode Mode => Def.Mode;
        public string Name => Def.Name;
        public string Tagline => Def.Tagline;
        public SolidColorBrush ShellBrush => new(ThemePaletteManager.ParseHexColor(Def.ShellHex));
        public SolidColorBrush SidebarBrush => new(ThemePaletteManager.ParseHexColor(Def.SidebarHex));
        public SolidColorBrush AccentBrush => new(ThemePaletteManager.ParseHexColor(Def.AccentHex));
        public SolidColorBrush HairlineBrush => new(ThemePaletteManager.ParseHexColor(Def.BorderHex));
        public SolidColorBrush CardBackground => new(ThemePaletteManager.ParseHexColor(Def.SurfaceHex));
        public SolidColorBrush TitleBrush => new(ThemePaletteManager.ParseHexColor(Def.TextPrimaryHex));
        public SolidColorBrush SubtitleBrush => new(ThemePaletteManager.ParseHexColor(Def.TextSecondaryHex));
        public SolidColorBrush BorderBrush => new(ThemePaletteManager.ParseHexColor(Def.BorderHex));
    }

    public sealed class ExtensionRowItem
    {
        public required InstalledWebView2ExtensionInfo Info { get; init; }
        public string Name => Info.Name;
        public string StateLabel => Info.IsEnabled ? $"Enabled · ID {Info.Id}" : $"Disabled · ID {Info.Id}";
        public string ToggleLabel => Info.IsEnabled ? "Disable" : "Enable";
    }

    public sealed class ShortcutRowItem
    {
        public required ShortcutCatalogEntry Entry { get; init; }
        public string Label => Entry.Label;
        public string Category => Entry.Category;
        public string ChordBadge => Entry.IsCustomized ? $"{Entry.EffectiveChordDisplay} (Custom)" : Entry.EffectiveChordDisplay;
    }

    private readonly BrowserSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly Action _broadcastSettingsChanged;
    private readonly Func<string, string?>? _backupDbCallback;
    private readonly Action? _gracefulShutdownCallback;
    private readonly string _updatesBaseDirectory;
    private readonly Func<Task<CoreWebView2Profile?>>? _profileProvider;
    private readonly Action? _openPrivacyCallback;
    private readonly bool _isPrivateWindow;
    private readonly Dictionary<string, string> _workingCustomShortcuts;

    private string _activeSection = "general";
    private bool _isLoadingValues;
    private bool _isClosed;
    private string? _latestReleaseUrl;
    private UpdateCheckResult? _latestUpdate;
    private UpdateDownloadVerificationResult? _verifiedDownload;
    private CancellationTokenSource? _downloadCts;
    private string? _pendingExtensionFolder;

    public SettingsWindow(
        BrowserSettings settings,
        SettingsStore settingsStore,
        Action broadcastSettingsChanged,
        Func<string, string?>? backupDbCallback = null,
        Action? gracefulShutdownCallback = null,
        string? updatesBaseDirectory = null,
        Func<Task<CoreWebView2Profile?>>? profileProvider = null,
        Action? openPrivacyCallback = null,
        string initialSection = "general",
        bool isPrivateWindow = false)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _broadcastSettingsChanged = broadcastSettingsChanged;
        _backupDbCallback = backupDbCallback;
        _gracefulShutdownCallback = gracefulShutdownCallback;
        _updatesBaseDirectory = string.IsNullOrWhiteSpace(updatesBaseDirectory)
            ? new AppPaths().UpdatesDirectory
            : updatesBaseDirectory;
        _profileProvider = profileProvider;
        _openPrivacyCallback = openPrivacyCallback;
        _isPrivateWindow = isPrivateWindow;
        _workingCustomShortcuts = new Dictionary<string, string>(_settings.CustomShortcuts, StringComparer.OrdinalIgnoreCase);

        InitializeComponent();
        ConfigureWindowChrome();
        ApplyTheme(_settings.Theme);

        TitleBarGrid.SizeChanged += (_, _) => UpdateTitleBarPassthroughRegions();
        RootGrid.Loaded += (_, _) =>
        {
            UpdateTitleBarPassthroughRegions();
            _ = RefreshExtensionsListAsync();
        };
        Closed += (_, _) =>
        {
            _isClosed = true;
            _downloadCts?.Cancel();
        };

        LoadValues();
        SelectSection(initialSection, animate: false);
    }

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragTitleBar);

        if (AppWindow is { } appWindow)
        {
            appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            appWindow.Title = "Settings — Mew";
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mew.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMinimizable = true;
                presenter.IsMaximizable = true;
            }

            var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
            var wa = displayArea.WorkArea;
            int w = Math.Min(920, Math.Max(720, wa.Width - 120));
            int h = Math.Min(650, Math.Max(520, wa.Height - 100));
            appWindow.Resize(new SizeInt32(w, h));
            appWindow.Move(new PointInt32(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2));
        }
    }

    private void UpdateTitleBarPassthroughRegions()
    {
        if (AppWindow is null || Content?.XamlRoot is null) return;
        try
        {
            var scale = Content.XamlRoot.RasterizationScale;
            if (AppWindow.TitleBar.RightInset > 0)
            {
                RightCaptionInsetColumn.Width = new GridLength(AppWindow.TitleBar.RightInset / scale);
            }

            var rects = new List<RectInt32>();
            if (TitleSearchHost.ActualWidth > 0 && TitleSearchHost.ActualHeight > 0)
            {
                var tr = TitleSearchHost.TransformToVisual(null);
                var bounds = tr.TransformBounds(new Windows.Foundation.Rect(0, 0, TitleSearchHost.ActualWidth, TitleSearchHost.ActualHeight));
                rects.Add(new RectInt32(
                    (int)Math.Floor(bounds.X * scale),
                    (int)Math.Floor(bounds.Y * scale),
                    (int)Math.Ceiling(bounds.Width * scale),
                    (int)Math.Ceiling(bounds.Height * scale)));
            }
            InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch
        {
        }
    }

    public void ApplyTheme(AppThemeMode mode)
    {
        ThemePaletteManager.ApplyTheme(mode, RootGrid, AppWindow);
        UpdateNavButtonStyles();
    }

    public void SelectSection(string section, bool animate = true)
    {
        _activeSection = section.Trim().ToLowerInvariant() switch
        {
            "appearance" => "appearance",
            "tabs" => "tabs",
            "search" => "search",
            "privacy" => "privacy",
            "downloads" => "downloads",
            "extensions" => "extensions",
            "keyboard" => "keyboard",
            "updates" => "updates",
            _ => "general"
        };

        (string title, string subtitle, StackPanel activePanel, bool canReset) = _activeSection switch
        {
            "appearance" => ("Appearance & Workspace", "Theme, vertical sidebar behaviour, toolbar buttons, default zoom, and Reader Mode.", PanelAppearance, true),
            "tabs" => ("Tabs, Windows & Performance", "Tab creation order, close confirmations, background suspension, and WebView limits.", PanelTabs, true),
            "search" => ("Search & Address Bar", "Default search engine, custom query template, and omnibox suggestions.", PanelSearch, true),
            "privacy" => ("Privacy & Security", "Tracker blocking, HTTPS upgrades, tracking prevention, autofill, and site permissions.", PanelPrivacy, true),
            "downloads" => ("Downloads", "Download folder, Save As prompt, and download completion banners.", PanelDownloads, true),
            "extensions" => ("Extensions", "Manage local unpacked WebView2 extensions and inspect declared permissions.", PanelExtensions, true),
            "keyboard" => ("Keyboard & Accessibility", "Reduced animations, Command Palette shortcut, custom keybindings, and full shortcut reference.", PanelKeyboard, true),
            "updates" => ("Updates & Reset", "Check GitHub Releases for verified updates or restore default settings.", PanelUpdates, false),
            _ => ("General", "Startup behaviour, homepage, preferred language, and Windows default browser.", PanelGeneral, true)
        };

        SectionTitleText.Text = title;
        SectionSubtitleText.Text = subtitle;
        ResetSectionBtn.Visibility = canReset ? Visibility.Visible : Visibility.Collapsed;

        StackPanel[] allPanels = [PanelGeneral, PanelAppearance, PanelTabs, PanelSearch, PanelPrivacy, PanelDownloads, PanelExtensions, PanelKeyboard, PanelUpdates];
        foreach (var p in allPanels)
        {
            p.Visibility = ReferenceEquals(p, activePanel) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (animate)
        {
            MotionSystem.AnimateFadeSlideIn(activePanel, fromOffsetY: 8, durationMs: MotionSystem.OverlayDurationMs);
        }

        UpdateNavButtonStyles();
        ContentScroll.ChangeView(null, 0, null, disableAnimation: !MotionSystem.AnimationsEnabled);
    }

    private void UpdateNavButtonStyles()
    {
        Button[] navButtons = [NavGeneral, NavAppearance, NavTabs, NavSearch, NavPrivacy, NavDownloads, NavExtensions, NavKeyboard, NavUpdates];
        Application.Current.Resources.TryGetValue("SurfaceElevatedBrush", out var activeBgObj);
        Application.Current.Resources.TryGetValue("TextPrimaryBrush", out var primaryFgObj);
        Application.Current.Resources.TryGetValue("TextSecondaryBrush", out var secFgObj);

        foreach (var btn in navButtons)
        {
            bool isSelected = string.Equals(btn.Tag?.ToString(), _activeSection, StringComparison.OrdinalIgnoreCase) &&
                              string.IsNullOrWhiteSpace(SettingsSearchBox.Text);
            btn.Background = isSelected && activeBgObj is Brush bg ? bg : new SolidColorBrush(Colors.Transparent);
            btn.Foreground = isSelected && primaryFgObj is Brush pf ? pf : (secFgObj as Brush ?? btn.Foreground);
            btn.FontWeight = isSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private void NavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string sec })
        {
            if (!string.IsNullOrEmpty(SettingsSearchBox.Text))
            {
                SettingsSearchBox.Text = string.Empty;
            }
            SelectSection(sec, animate: true);
        }
    }

    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var q = SettingsSearchBox.Text.Trim();
        StackPanel[] allPanels = [PanelGeneral, PanelAppearance, PanelTabs, PanelSearch, PanelPrivacy, PanelDownloads, PanelExtensions, PanelKeyboard, PanelUpdates];

        if (string.IsNullOrEmpty(q))
        {
            SelectSection(_activeSection, animate: false);
            return;
        }

        SectionTitleText.Text = $"Search: \"{q}\"";
        SectionSubtitleText.Text = "Showing matching sections across all Mew settings.";
        ResetSectionBtn.Visibility = Visibility.Collapsed;

        int matchCount = 0;
        foreach (var panel in allPanels)
        {
            var keywords = panel.Tag?.ToString() ?? string.Empty;
            bool match = keywords.Contains(q, StringComparison.OrdinalIgnoreCase) || ContainsText(panel, q);
            panel.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) matchCount++;
        }

        if (matchCount == 0)
        {
            SectionSubtitleText.Text = "No matching settings found. Try another keyword.";
        }
        UpdateNavButtonStyles();
    }

    private static bool ContainsText(DependencyObject root, string q)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && tb.Text.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
            if (ContainsText(child, q)) return true;
        }
        return false;
    }

    private void LoadValues()
    {
        _isLoadingValues = true;
        try
        {
            SelectComboByTag(StartupBehaviorCombo, _settings.StartupBehavior.ToString());
            HomepageUrlBox.Text = string.IsNullOrWhiteSpace(_settings.HomepageUrl) ? "mew://newtab" : _settings.HomepageUrl;
            HomeButtonOpensNewTabToggle.IsOn = _settings.HomeButtonOpensNewTab;
            PreferredLanguageBox.Text = _settings.PreferredLanguage;

            ThemeSwatchGrid.ItemsSource = ThemePaletteManager.Catalog.Select(def => new ThemeSwatchItem { Def = def }).ToList();
            ThemeSwatchGrid.SelectedItem = (ThemeSwatchGrid.ItemsSource as IEnumerable<ThemeSwatchItem>)?.FirstOrDefault(t => t.Mode == _settings.Theme);
            SelectComboByTag(SidebarBehaviorCombo, _settings.SidebarMode.ToString());
            SidebarHoverDelayBox.Value = _settings.SidebarHoverCollapseDelayMs;
            SidebarHoverDelayRow.Visibility = _settings.SidebarMode == SidebarBehaviorMode.ExpandOnHover ? Visibility.Visible : Visibility.Collapsed;
            CompactTabsToggle.IsOn = _settings.CompactTabRows;
            ShowQuickPinsToggle.IsOn = _settings.ShowQuickPinsOnStartPage;
            ShowBookmarksBarToggle.IsOn = _settings.ShowBookmarksBar;
            ShowHomeBtnToggle.IsOn = _settings.ShowHomeButtonOnToolbar;
            ShowSidebarBtnToggle.IsOn = _settings.ShowSidebarButtonOnToolbar;
            ShowBookmarksBtnToggle.IsOn = _settings.ShowBookmarksButtonOnToolbar;
            ShowHistoryBtnToggle.IsOn = _settings.ShowHistoryButtonOnToolbar;
            ShowDownloadsBtnToggle.IsOn = _settings.ShowDownloadsButtonOnToolbar;
            ShowSplitViewBtnToggle.IsOn = _settings.ShowSplitViewButtonOnToolbar;

            DefaultZoomCombo.SelectedItem = null;
            foreach (ComboBoxItem item in DefaultZoomCombo.Items)
            {
                if (double.TryParse(item.Tag?.ToString(), CultureInfo.InvariantCulture, out var val) &&
                    Math.Abs(val - _settings.DefaultZoomFactor) < 0.02)
                {
                    DefaultZoomCombo.SelectedItem = item;
                    break;
                }
            }
            if (DefaultZoomCombo.SelectedItem is null && DefaultZoomCombo.Items.Count > 2)
            {
                DefaultZoomCombo.SelectedIndex = 2;
            }
            ReaderFontSizeBox.Value = _settings.ReaderFontSize;
            ReaderDarkBgToggle.IsOn = _settings.ReaderDarkBackground;

            OpenNewTabsAtEndToggle.IsOn = _settings.OpenNewTabsAtEnd;
            ConfirmCloseMultipleTabsToggle.IsOn = _settings.ConfirmCloseMultipleTabs;
            AutoSuspendToggle.IsOn = _settings.AutoSuspendBackgroundTabs;
            SuspendTimeoutBox.Value = _settings.SuspensionTimeoutSeconds;
            MaxLiveWebViewsBox.Value = _settings.MaxActiveLiveWebViews;

            SearchEngineCombo.Items.Clear();
            foreach (var engine in SearchEngineRegistry.BuiltInEngines)
            {
                SearchEngineCombo.Items.Add(new ComboBoxItem { Content = engine.Name, Tag = engine.Id });
            }
            SearchEngineCombo.Items.Add(new ComboBoxItem { Content = "Custom", Tag = "custom" });
            SelectComboByTag(SearchEngineCombo, _settings.DefaultSearchEngineId);
            CustomSearchTemplateBox.Text = _settings.CustomSearchUrlTemplate;
            CustomSearchTemplateBox.Visibility = string.Equals(_settings.DefaultSearchEngineId, "custom", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
            AddressBarSearchToggle.IsOn = _settings.AddressBarSearchEnabled;
            SearchSuggestionsToggle.IsOn = _settings.SearchSuggestionsEnabled;

            AdBlockingToggle.IsOn = _settings.AdBlockingEnabled;
            SelectComboByTag(TrackingPreventionCombo, _settings.TrackingPrevention.ToString());
            HttpsUpgradeToggle.IsOn = _settings.HttpsUpgradeEnabled;
            PasswordAutosaveToggle.IsOn = _settings.PasswordAutosaveEnabled;
            GeneralAutofillToggle.IsOn = _settings.GeneralAutofillEnabled;
            OpenPrivacyPermissionsBtn.IsEnabled = _openPrivacyCallback is not null;

            DownloadFolderBox.Text = _settings.CustomDownloadDirectory ?? string.Empty;
            AskWhereToSaveToggle.IsOn = _settings.AskWhereToSaveDownloads;
            ShowDownloadNotificationsToggle.IsOn = _settings.ShowDownloadNotifications;

            BrowserExtensionsToggle.IsOn = _settings.BrowserExtensionsEnabled;
            if (_isPrivateWindow)
            {
                InstallUnpackedExtensionBtn.IsEnabled = false;
                ExtensionStatusText.Text = "Extensions cannot be modified from a Private window. Open a normal Mew window to manage extensions.";
            }
            else if (_profileProvider is null)
            {
                InstallUnpackedExtensionBtn.IsEnabled = false;
            }

            TouchpadGesturesToggle.IsOn = _settings.TouchpadGesturesEnabled;
            ReducedAnimationsToggle.IsOn = _settings.ReducedAnimationsOverride;
            CommandPaletteShortcutCombo.Items.Clear();
            var activePaletteShortcut = ShortcutRegistry.NormalizeCommandPaletteShortcut(_settings.CommandPaletteShortcut);
            foreach (var candidate in ShortcutRegistry.RecommendedCommandPaletteShortcuts)
            {
                var label = candidate == ShortcutRegistry.DefaultCommandPaletteShortcut ? $"{candidate} (Default)" : candidate;
                CommandPaletteShortcutCombo.Items.Add(new ComboBoxItem { Content = label, Tag = candidate });
            }
            SelectComboByTag(CommandPaletteShortcutCombo, activePaletteShortcut);
            RefreshShortcutCatalog();

            UpdateResultText.Text = $"Version {AppUpdateChecker.CurrentAppVersion} · {UpdateManifestParser.DetectInstalledFlavor()} ({UpdateManifestParser.GetCurrentArchitectureTag()})";
        }
        finally
        {
            _isLoadingValues = false;
        }
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0 && combo.SelectedItem is null)
        {
            combo.SelectedIndex = 0;
        }
    }

    private async Task PersistAndBroadcastAsync()
    {
        if (_isLoadingValues || _isClosed) return;

        if (StartupBehaviorCombo.SelectedItem is ComboBoxItem { Tag: string sbTag } &&
            Enum.TryParse<StartupBehavior>(sbTag, out var sbMode))
        {
            _settings.StartupBehavior = sbMode;
            _settings.RestoreLastSession = sbMode == StartupBehavior.RestorePreviousSession;
        }
        _settings.HomepageUrl = string.IsNullOrWhiteSpace(HomepageUrlBox.Text) ? "mew://newtab" : HomepageUrlBox.Text.Trim();
        _settings.HomeButtonOpensNewTab = HomeButtonOpensNewTabToggle.IsOn;
        _settings.PreferredLanguage = PreferredLanguageBox.Text.Trim();

        if (ThemeSwatchGrid.SelectedItem is ThemeSwatchItem swatch)
        {
            _settings.Theme = swatch.Mode;
        }
        if (SidebarBehaviorCombo.SelectedItem is ComboBoxItem { Tag: string sideTag } &&
            Enum.TryParse<SidebarBehaviorMode>(sideTag, out var sMode))
        {
            _settings.SidebarMode = sMode;
            _settings.IsSidebarExpanded = sMode == SidebarBehaviorMode.AlwaysExpanded;
        }
        _settings.SidebarHoverCollapseDelayMs = double.IsNaN(SidebarHoverDelayBox.Value)
            ? 250
            : Math.Clamp((int)SidebarHoverDelayBox.Value, 50, 2000);
        _settings.CompactTabRows = CompactTabsToggle.IsOn;
        _settings.ShowQuickPinsOnStartPage = ShowQuickPinsToggle.IsOn;
        _settings.ShowBookmarksBar = ShowBookmarksBarToggle.IsOn;
        _settings.ShowHomeButtonOnToolbar = ShowHomeBtnToggle.IsOn;
        _settings.ShowSidebarButtonOnToolbar = ShowSidebarBtnToggle.IsOn;
        _settings.ShowBookmarksButtonOnToolbar = ShowBookmarksBtnToggle.IsOn;
        _settings.ShowHistoryButtonOnToolbar = ShowHistoryBtnToggle.IsOn;
        _settings.ShowDownloadsButtonOnToolbar = ShowDownloadsBtnToggle.IsOn;
        _settings.ShowSplitViewButtonOnToolbar = ShowSplitViewBtnToggle.IsOn;
        if (DefaultZoomCombo.SelectedItem is ComboBoxItem { Tag: string zoomStr } &&
            double.TryParse(zoomStr, CultureInfo.InvariantCulture, out var zVal))
        {
            _settings.DefaultZoomFactor = Math.Clamp(zVal, 0.5, 2.5);
        }
        _settings.ReaderFontSize = double.IsNaN(ReaderFontSizeBox.Value) ? 18.0 : Math.Clamp(ReaderFontSizeBox.Value, 12.0, 32.0);
        _settings.ReaderDarkBackground = ReaderDarkBgToggle.IsOn;

        _settings.OpenNewTabsAtEnd = OpenNewTabsAtEndToggle.IsOn;
        _settings.ConfirmCloseMultipleTabs = ConfirmCloseMultipleTabsToggle.IsOn;
        _settings.AutoSuspendBackgroundTabs = AutoSuspendToggle.IsOn;
        _settings.SuspensionTimeoutSeconds = double.IsNaN(SuspendTimeoutBox.Value) ? 300 : (int)SuspendTimeoutBox.Value;
        _settings.MaxActiveLiveWebViews = double.IsNaN(MaxLiveWebViewsBox.Value) ? 8 : (int)MaxLiveWebViewsBox.Value;

        if (SearchEngineCombo.SelectedItem is ComboBoxItem { Tag: string engId })
        {
            _settings.DefaultSearchEngineId = engId;
        }
        if (!string.IsNullOrWhiteSpace(CustomSearchTemplateBox.Text))
        {
            _settings.CustomSearchUrlTemplate = CustomSearchTemplateBox.Text.Trim();
        }
        _settings.AddressBarSearchEnabled = AddressBarSearchToggle.IsOn;
        _settings.SearchSuggestionsEnabled = SearchSuggestionsToggle.IsOn;

        _settings.AdBlockingEnabled = AdBlockingToggle.IsOn;
        if (TrackingPreventionCombo.SelectedItem is ComboBoxItem { Tag: string tpTag } &&
            Enum.TryParse<TrackingPreventionMode>(tpTag, out var tpMode))
        {
            _settings.TrackingPrevention = tpMode;
        }
        _settings.HttpsUpgradeEnabled = HttpsUpgradeToggle.IsOn;
        _settings.PasswordAutosaveEnabled = PasswordAutosaveToggle.IsOn;
        _settings.GeneralAutofillEnabled = GeneralAutofillToggle.IsOn;

        _settings.CustomDownloadDirectory = string.IsNullOrWhiteSpace(DownloadFolderBox.Text) ? null : DownloadFolderBox.Text.Trim();
        _settings.AskWhereToSaveDownloads = AskWhereToSaveToggle.IsOn;
        _settings.ShowDownloadNotifications = ShowDownloadNotificationsToggle.IsOn;

        _settings.BrowserExtensionsEnabled = BrowserExtensionsToggle.IsOn;
        _settings.TouchpadGesturesEnabled = TouchpadGesturesToggle.IsOn;
        _settings.ReducedAnimationsOverride = ReducedAnimationsToggle.IsOn;
        if (CommandPaletteShortcutCombo.SelectedItem is ComboBoxItem { Tag: string paletteTag })
        {
            _settings.CommandPaletteShortcut = ShortcutRegistry.NormalizeCommandPaletteShortcut(paletteTag);
        }
        _settings.CustomShortcuts = new Dictionary<string, string>(_workingCustomShortcuts, StringComparer.OrdinalIgnoreCase);

        ApplyTheme(_settings.Theme);
        await _settingsStore.SaveAsync(_settings);
        _broadcastSettingsChanged();
        ShowSavedBadge();
    }

    private void ShowSavedBadge()
    {
        MotionSystem.AnimateOpacity(SavedBadge, 1.0, 110);
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(1200);
            if (!_isClosed)
            {
                MotionSystem.AnimateOpacity(SavedBadge, 0.0, 220);
            }
        });
    }

    private void ThemeSwatchGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _ = PersistAndBroadcastAsync();

    private void AnyControl_Changed(object sender, RoutedEventArgs e)
        => _ = PersistAndBroadcastAsync();

    private void TextSetting_LostFocus(object sender, RoutedEventArgs e)
        => _ = PersistAndBroadcastAsync();

    private void NumberSetting_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        => _ = PersistAndBroadcastAsync();

    private void SidebarBehaviorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool isHover = (SidebarBehaviorCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == nameof(SidebarBehaviorMode.ExpandOnHover);
        SidebarHoverDelayRow.Visibility = isHover ? Visibility.Visible : Visibility.Collapsed;
        _ = PersistAndBroadcastAsync();
    }

    private void SearchEngineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SearchEngineCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            CustomSearchTemplateBox.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
        }
        _ = PersistAndBroadcastAsync();
    }

    private void CommandPaletteShortcutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoadingValues)
        {
            RefreshShortcutCatalog();
            _ = PersistAndBroadcastAsync();
        }
    }

    private void RestoreToolbarBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.RestoreDefaultToolbar();
        LoadValues();
        _ = PersistAndBroadcastAsync();
    }

    private void ResetSectionBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetCategory(_activeSection);
        if (_activeSection == "keyboard") _workingCustomShortcuts.Clear();
        LoadValues();
        _ = PersistAndBroadcastAsync();
    }

    private void ResetSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetToDefaults();
        _workingCustomShortcuts.Clear();
        LoadValues();
        _ = PersistAndBroadcastAsync();
        UpdateResultText.Text = "All settings restored to defaults.";
    }

    private void OpenPrivacyPermissionsBtn_Click(object sender, RoutedEventArgs e)
        => _openPrivacyCallback?.Invoke();

    private async void SetDefaultBrowserBtn_Click(object sender, RoutedEventArgs e)
    {
        try { await Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps")); } catch { }
    }

    private async void BrowseDownloadFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero) InitializeWithWindow.Initialize(picker, hwnd);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
            {
                DownloadFolderBox.Text = folder.Path;
                await PersistAndBroadcastAsync();
            }
        }
        catch { }
    }

    private void RefreshShortcutCatalog()
    {
        var paletteTag = (CommandPaletteShortcutCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()
            ?? _settings.CommandPaletteShortcut;
        var catalog = ShortcutRegistry.GetShortcutCatalog(_workingCustomShortcuts, paletteTag);

        ShortcutCatalogList.ItemsSource = catalog.Select(entry => new ShortcutRowItem { Entry = entry }).ToList();

        var previousSelected = (ShortcutCommandCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        ShortcutCommandCombo.Items.Clear();
        foreach (var entry in catalog.Where(c => c.IsCustomizable && c.Command != BrowserShortcutCommand.OpenCommandPalette))
        {
            ShortcutCommandCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{entry.Label} ({entry.EffectiveChordDisplay})",
                Tag = entry.Command.ToString()
            });
        }
        if (previousSelected is not null) SelectComboByTag(ShortcutCommandCombo, previousSelected);
        else if (ShortcutCommandCombo.Items.Count > 0) ShortcutCommandCombo.SelectedIndex = 0;
    }

    private void AssignShortcutBtn_Click(object sender, RoutedEventArgs e)
    {
        ShortcutValidationText.Visibility = Visibility.Collapsed;
        if (ShortcutCommandCombo.SelectedItem is not ComboBoxItem { Tag: string cmdTag } ||
            !Enum.TryParse<BrowserShortcutCommand>(cmdTag, out var cmd))
        {
            return;
        }

        var paletteTag = (CommandPaletteShortcutCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()
            ?? _settings.CommandPaletteShortcut;

        if (!ShortcutRegistry.TryValidateCustomShortcut(cmd, ShortcutChordBox.Text, _workingCustomShortcuts, paletteTag, out var normalized, out var error))
        {
            ShortcutValidationText.Text = error ?? "Invalid shortcut combination.";
            ShortcutValidationText.Visibility = Visibility.Visible;
            return;
        }

        _workingCustomShortcuts[cmd.ToString()] = normalized;
        ShortcutChordBox.Text = string.Empty;
        RefreshShortcutCatalog();
        SelectComboByTag(ShortcutCommandCombo, cmd.ToString());
        ShortcutValidationText.Text = $"Assigned {normalized} cleanly.";
        ShortcutValidationText.Visibility = Visibility.Visible;
        _ = PersistAndBroadcastAsync();
    }

    private void ClearSelectedShortcutBtn_Click(object sender, RoutedEventArgs e)
    {
        ShortcutValidationText.Visibility = Visibility.Collapsed;
        if (ShortcutCommandCombo.SelectedItem is ComboBoxItem { Tag: string cmdTag })
        {
            _workingCustomShortcuts.Remove(cmdTag);
            RefreshShortcutCatalog();
            SelectComboByTag(ShortcutCommandCombo, cmdTag);
            _ = PersistAndBroadcastAsync();
        }
    }

    private async Task RefreshExtensionsListAsync()
    {
        if (_isPrivateWindow || _profileProvider is null || _isClosed) return;
        try
        {
            var profile = await _profileProvider();
            if (_isClosed) return;
            var installed = await WebView2ExtensionService.GetInstalledAsync(profile);
            if (_isClosed) return;

            ExtensionsList.ItemsSource = installed.Select(info => new ExtensionRowItem { Info = info }).ToList();
            ExtensionStatusText.Text = installed.Count == 0
                ? "No unpacked extensions installed in this profile."
                : $"{installed.Count} unpacked extension(s) installed.";
        }
        catch (Exception ex)
        {
            ExtensionStatusText.Text = $"Could not query WebView2 extensions: {ex.Message}";
        }
    }

    private async void RefreshExtensionsBtn_Click(object sender, RoutedEventArgs e)
        => await RefreshExtensionsListAsync();

    private async void InstallUnpackedExtensionBtn_Click(object sender, RoutedEventArgs e)
    {
        PendingExtensionReviewPanel.Visibility = Visibility.Collapsed;
        _pendingExtensionFolder = null;

        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero) InitializeWithWindow.Initialize(picker, hwnd);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null || string.IsNullOrWhiteSpace(folder.Path)) return;

            if (!WebView2ExtensionService.TryInspectUnpackedManifest(folder.Path, out var summary, out var err) || summary is null)
            {
                ExtensionStatusText.Text = err ?? "Invalid unpacked extension folder.";
                return;
            }

            _pendingExtensionFolder = folder.Path;
            var permsText = summary.Permissions.Count == 0 ? "None declared" : string.Join(", ", summary.Permissions);
            PendingExtensionSummaryText.Text =
                $"Install \"{summary.Name}\" v{summary.Version} (MV{summary.ManifestVersion})?\nDeclared permissions: {permsText}";
            PendingExtensionReviewPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ExtensionStatusText.Text = $"Extension selection failed: {ex.Message}";
        }
    }

    private async void ConfirmInstallExtensionBtn_Click(object sender, RoutedEventArgs e)
    {
        var folderPath = _pendingExtensionFolder;
        PendingExtensionReviewPanel.Visibility = Visibility.Collapsed;
        _pendingExtensionFolder = null;
        if (string.IsNullOrWhiteSpace(folderPath) || _profileProvider is null) return;

        try
        {
            var profile = await _profileProvider();
            if (profile is null)
            {
                ExtensionStatusText.Text = "No normal browser profile available.";
                return;
            }
            var installed = await profile.AddBrowserExtensionAsync(folderPath);
            ExtensionStatusText.Text = $"Installed extension \"{installed.Name}\".";
            await RefreshExtensionsListAsync();
        }
        catch (Exception ex)
        {
            ExtensionStatusText.Text = $"WebView2 rejected this extension: {ex.Message}";
        }
    }

    private void CancelInstallExtensionBtn_Click(object sender, RoutedEventArgs e)
    {
        _pendingExtensionFolder = null;
        PendingExtensionReviewPanel.Visibility = Visibility.Collapsed;
    }

    private async void ToggleExtensionRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionRowItem row }) return;
        try
        {
            await row.Info.Handle.EnableAsync(!row.Info.IsEnabled);
            await RefreshExtensionsListAsync();
        }
        catch (Exception ex)
        {
            ExtensionStatusText.Text = $"Failed updating extension state: {ex.Message}";
        }
    }

    private async void RemoveExtensionRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionRowItem row }) return;
        try
        {
            await row.Info.Handle.RemoveAsync();
            ExtensionStatusText.Text = $"Removed \"{row.Name}\".";
            await RefreshExtensionsListAsync();
        }
        catch (Exception ex)
        {
            ExtensionStatusText.Text = $"Failed removing extension: {ex.Message}";
        }
    }

    private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesBtn.IsEnabled = false;
        DownloadVerifyUpdateBtn.Visibility = Visibility.Collapsed;
        UpdateConsentPanel.Visibility = Visibility.Collapsed;
        UpdateResultText.Text = "Checking GitHub Releases...";
        var res = await AppUpdateChecker.CheckForUpdatesAsync();
        if (_isClosed) return;

        _latestUpdate = res;
        UpdateResultText.Text = res.StatusMessage;
        if (res.IsUpdateAvailable && AppUpdateChecker.IsSafeReleaseUrl(res.ReleaseUrl))
        {
            _latestReleaseUrl = res.ReleaseUrl;
            OpenReleasePageBtn.Visibility = Visibility.Visible;
            if (res.IsAutoInstallSupported && res.HasVerifiedMetadata && res.SelectedAsset is not null)
            {
                DownloadVerifyUpdateBtn.Visibility = Visibility.Visible;
            }
        }
        CheckUpdatesBtn.IsEnabled = true;
    }

    private async void DownloadVerifyUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdate?.IsAutoInstallSupported != true || _latestUpdate.SelectedAsset is not { } asset) return;

        _downloadCts?.Cancel();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        CheckUpdatesBtn.IsEnabled = false;
        DownloadVerifyUpdateBtn.IsEnabled = false;
        CancelUpdateDownloadBtn.Visibility = Visibility.Visible;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateConsentPanel.Visibility = Visibility.Collapsed;
        UpdateResultText.Text = $"Downloading {asset.Name}...";

        var safeVersionDir = AppUpdateChecker.SanitizeStagingVersionSegment(_latestUpdate.LatestVersion);
        var updatesDir = Path.Combine(_updatesBaseDirectory, safeVersionDir);
        var progress = new Progress<(long ReceivedBytes, long TotalBytes)>(p =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isClosed || p.TotalBytes <= 0) return;
                UpdateProgressBar.Value = Math.Clamp(p.ReceivedBytes * 100.0 / p.TotalBytes, 0, 100);
                UpdateResultText.Text = $"Downloading {asset.Name}: {p.ReceivedBytes / (1024.0 * 1024.0):F1} / {p.TotalBytes / (1024.0 * 1024.0):F1} MB";
            });
        });

        var verifyRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset, updatesDir, requireAuthenticodeSignature: true, progress: progress, cancellationToken: ct);
        if (_isClosed) return;

        CancelUpdateDownloadBtn.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        DownloadVerifyUpdateBtn.IsEnabled = true;
        CheckUpdatesBtn.IsEnabled = true;

        UpdateResultText.Text = verifyRes.StatusMessage;
        if (verifyRes.Succeeded && !string.IsNullOrWhiteSpace(verifyRes.VerifiedInstallerPath))
        {
            _verifiedDownload = verifyRes;
            UpdateConsentDetailsText.Text =
                $"Package: {asset.Name} ({asset.SizeBytes / (1024.0 * 1024.0):F2} MB)\n" +
                $"SHA-256: {verifyRes.ActualSha256}\n" +
                $"Signature: {verifyRes.Signature.Summary}\n" +
                "Your bookmarks, history, spaces, and settings will be backed up automatically before launching setup.";
            UpdateConsentPanel.Visibility = Visibility.Visible;
        }
    }

    private void CancelUpdateDownloadBtn_Click(object sender, RoutedEventArgs e)
        => _downloadCts?.Cancel();

    private async void LaunchVerifiedInstallerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdate?.SelectedAsset is not { } asset ||
            _verifiedDownload is not { Succeeded: true, VerifiedInstallerPath: { } installerPath } ||
            !File.Exists(installerPath))
        {
            UpdateResultText.Text = "Verified installer file missing; please download again.";
            return;
        }

        LaunchVerifiedInstallerBtn.IsEnabled = false;
        try
        {
            if (_backupDbCallback is not null)
            {
                var backupPath = _backupDbCallback.Invoke(_latestUpdate?.LatestVersion ?? "update");
                if (string.IsNullOrWhiteSpace(backupPath))
                {
                    UpdateResultText.Text = "Update launch aborted: failed to create and verify SQLite profile backup.";
                    return;
                }
                UpdateResultText.Text = "Profile backed up cleanly. Revalidating installer signature and integrity...";
            }

            var preLaunchCheck = await AppUpdateChecker.RevalidateAndLaunchStagedInstallerAsync(
                asset,
                installerPath,
                path => Process.Start(new ProcessStartInfo(path, "/CLOSEAPPLICATIONS") { UseShellExecute = true }),
                requireAuthenticodeSignature: true);
            if (_isClosed) return;

            if (!preLaunchCheck.Succeeded || string.IsNullOrWhiteSpace(preLaunchCheck.VerifiedInstallerPath))
            {
                _verifiedDownload = null;
                UpdateConsentPanel.Visibility = Visibility.Collapsed;
                UpdateResultText.Text = preLaunchCheck.StatusMessage;
                return;
            }

            _gracefulShutdownCallback?.Invoke();
            Close();
        }
        catch (Exception ex)
        {
            UpdateResultText.Text = $"Failed launching installer: {ex.Message}";
        }
        finally
        {
            LaunchVerifiedInstallerBtn.IsEnabled = true;
        }
    }

    private async void OpenReleasePageBtn_Click(object sender, RoutedEventArgs e)
    {
        if (AppUpdateChecker.IsSafeReleaseUrl(_latestReleaseUrl) &&
            Uri.TryCreate(_latestReleaseUrl, UriKind.Absolute, out var uri))
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }
}
