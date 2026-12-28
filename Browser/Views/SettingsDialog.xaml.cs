using System;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Utilities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Browser.Views;

public sealed partial class SettingsDialog : ContentDialog
{
    private readonly BrowserSettings _settings;
    private string? _latestReleaseUrl;

    public SettingsDialog(BrowserSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        LoadValues();
        PrimaryButtonClick += OnSaveClicked;
    }

    private void LoadValues()
    {
        foreach (ComboBoxItem item in ThemeCombo.Items)
        {
            if (item.Tag?.ToString() == _settings.Theme.ToString())
            {
                ThemeCombo.SelectedItem = item;
                break;
            }
        }

        SidebarExpandedToggle.IsOn = _settings.IsSidebarExpanded;
        ShowBookmarksBarToggle.IsOn = _settings.ShowBookmarksBar;
        UpdateResultText.Text = $"Version {AppUpdateChecker.CurrentAppVersion}";

        var zoomTarget = _settings.DefaultZoomFactor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        foreach (ComboBoxItem item in DefaultZoomCombo.Items)
        {
            if (double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var val) &&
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

        HomepageUrlBox.Text = string.IsNullOrWhiteSpace(_settings.HomepageUrl) ? "mew://newtab" : _settings.HomepageUrl;

        foreach (var engine in SearchEngineRegistry.BuiltInEngines)
        {
            SearchEngineCombo.Items.Add(new ComboBoxItem { Content = engine.Name, Tag = engine.Id });
        }
        SearchEngineCombo.Items.Add(new ComboBoxItem { Content = "Custom", Tag = "custom" });

        foreach (ComboBoxItem item in SearchEngineCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), _settings.DefaultSearchEngineId, StringComparison.OrdinalIgnoreCase))
            {
                SearchEngineCombo.SelectedItem = item;
                break;
            }
        }

        CustomSearchTemplateBox.Text = _settings.CustomSearchUrlTemplate;
        CustomSearchTemplateBox.Visibility = string.Equals(_settings.DefaultSearchEngineId, "custom", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

        HttpsUpgradeToggle.IsOn = _settings.HttpsUpgradeEnabled;

        var activePaletteShortcut = ShortcutRegistry.NormalizeCommandPaletteShortcut(_settings.CommandPaletteShortcut);
        foreach (var candidate in ShortcutRegistry.RecommendedCommandPaletteShortcuts)
        {
            var label = candidate == ShortcutRegistry.DefaultCommandPaletteShortcut
                ? $"{candidate} (Default)"
                : candidate;
            CommandPaletteShortcutCombo.Items.Add(new ComboBoxItem { Content = label, Tag = candidate });
        }
        foreach (ComboBoxItem item in CommandPaletteShortcutCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), activePaletteShortcut, StringComparison.OrdinalIgnoreCase))
            {
                CommandPaletteShortcutCombo.SelectedItem = item;
                break;
            }
        }

        RestoreSessionToggle.IsOn = _settings.RestoreLastSession;
        AutoSuspendToggle.IsOn = _settings.AutoSuspendBackgroundTabs;
        SuspendTimeoutBox.Value = _settings.SuspensionTimeoutSeconds;
        MaxLiveWebViewsBox.Value = _settings.MaxActiveLiveWebViews;
        PasswordAutosaveToggle.IsOn = _settings.PasswordAutosaveEnabled;
        GeneralAutofillToggle.IsOn = _settings.GeneralAutofillEnabled;
        DownloadFolderBox.Text = _settings.CustomDownloadDirectory ?? string.Empty;
    }

    private void SearchEngineCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SearchEngineCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            CustomSearchTemplateBox.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnSaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (ThemeCombo.SelectedItem is ComboBoxItem { Tag: string themeTag } &&
            Enum.TryParse<AppThemeMode>(themeTag, out var mode))
        {
            _settings.Theme = mode;
        }

        _settings.IsSidebarExpanded = SidebarExpandedToggle.IsOn;
        _settings.ShowBookmarksBar = ShowBookmarksBarToggle.IsOn;
        if (DefaultZoomCombo.SelectedItem is ComboBoxItem { Tag: string zoomStr } &&
            double.TryParse(zoomStr, System.Globalization.CultureInfo.InvariantCulture, out var zVal))
        {
            _settings.DefaultZoomFactor = Math.Clamp(zVal, 0.5, 2.5);
        }
        _settings.HomepageUrl = string.IsNullOrWhiteSpace(HomepageUrlBox.Text)
            ? "mew://newtab"
            : HomepageUrlBox.Text.Trim();

        if (SearchEngineCombo.SelectedItem is ComboBoxItem { Tag: string engId })
        {
            _settings.DefaultSearchEngineId = engId;
        }
        if (!string.IsNullOrWhiteSpace(CustomSearchTemplateBox.Text))
        {
            _settings.CustomSearchUrlTemplate = CustomSearchTemplateBox.Text.Trim();
        }

        _settings.HttpsUpgradeEnabled = HttpsUpgradeToggle.IsOn;
        if (CommandPaletteShortcutCombo.SelectedItem is ComboBoxItem { Tag: string paletteTag })
        {
            _settings.CommandPaletteShortcut = ShortcutRegistry.NormalizeCommandPaletteShortcut(paletteTag);
        }
        _settings.RestoreLastSession = RestoreSessionToggle.IsOn;
        _settings.AutoSuspendBackgroundTabs = AutoSuspendToggle.IsOn;
        _settings.SuspensionTimeoutSeconds = double.IsNaN(SuspendTimeoutBox.Value) ? 300 : (int)SuspendTimeoutBox.Value;
        _settings.MaxActiveLiveWebViews = double.IsNaN(MaxLiveWebViewsBox.Value) ? 8 : (int)MaxLiveWebViewsBox.Value;
        _settings.PasswordAutosaveEnabled = PasswordAutosaveToggle.IsOn;
        _settings.GeneralAutofillEnabled = GeneralAutofillToggle.IsOn;
        _settings.CustomDownloadDirectory = string.IsNullOrWhiteSpace(DownloadFolderBox.Text)
            ? null
            : DownloadFolderBox.Text.Trim();
    }

    private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesBtn.IsEnabled = false;
        UpdateResultText.Text = "Checking GitHub Releases...";
        var res = await AppUpdateChecker.CheckForUpdatesAsync();
        if (!IsLoaded) return;

        UpdateResultText.Text = res.StatusMessage;
        if (res.IsUpdateAvailable && AppUpdateChecker.IsSafeReleaseUrl(res.ReleaseUrl))
        {
            _latestReleaseUrl = res.ReleaseUrl;
            OpenReleasePageBtn.Visibility = Visibility.Visible;
        }
        CheckUpdatesBtn.IsEnabled = true;
    }

    private async void OpenReleasePageBtn_Click(object sender, RoutedEventArgs e)
    {
        if (AppUpdateChecker.IsSafeReleaseUrl(_latestReleaseUrl) &&
            Uri.TryCreate(_latestReleaseUrl, UriKind.Absolute, out var uri))
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private async void SetDefaultBrowserBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps"));
        }
        catch
        {
        }
    }

    private void ResetSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetToDefaults();
        SearchEngineCombo.Items.Clear();
        CommandPaletteShortcutCombo.Items.Clear();
        LoadValues();
        UpdateResultText.Text = "Settings restored to defaults (click Save to apply).";
    }

    private async void BrowseDownloadFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads
            };
            picker.FileTypeFilter.Add("*");
            var hwnd = NativeWin32.GetActiveWindow();
            if (hwnd != IntPtr.Zero)
            {
                InitializeWithWindow.Initialize(picker, hwnd);
            }
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
            {
                DownloadFolderBox.Text = folder.Path;
            }
        }
        catch
        {
        }
    }
}

internal static class NativeWin32
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern IntPtr GetActiveWindow();
}
