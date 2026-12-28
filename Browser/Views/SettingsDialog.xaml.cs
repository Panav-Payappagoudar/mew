using System;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Utilities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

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
}
