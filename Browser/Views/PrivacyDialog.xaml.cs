using System;
using System.Linq;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Privacy;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Browser.Views;

public sealed partial class PrivacyDialog : ContentDialog
{
    private readonly BrowserSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly FilterEngine _filterEngine;
    private readonly FilterListUpdater _filterUpdater;
    private readonly AdBlockStore _adBlockStore;
    private readonly SitePermissionStore _permissionStore;
    private readonly PrivacyService _privacyService;
    private readonly CoreWebView2? _activeCore;
    private readonly string? _currentUrl;
    private readonly string? _currentHost;
    private readonly int _blockedOnTab;
    private bool _initializing = true;

    public PrivacyDialog(
        BrowserSettings settings,
        SettingsStore settingsStore,
        FilterEngine filterEngine,
        FilterListUpdater filterUpdater,
        AdBlockStore adBlockStore,
        SitePermissionStore permissionStore,
        PrivacyService privacyService,
        CoreWebView2? activeCore,
        string? currentUrl,
        int blockedOnTab,
        bool focusClearDataSection = false)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _filterEngine = filterEngine;
        _filterUpdater = filterUpdater;
        _adBlockStore = adBlockStore;
        _permissionStore = permissionStore;
        _privacyService = privacyService;
        _activeCore = activeCore;
        _currentUrl = currentUrl;
        _blockedOnTab = blockedOnTab;

        if (Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri))
        {
            _currentHost = uri.Host;
        }

        InitializeComponent();
        LoadState();
        _initializing = false;

        if (focusClearDataSection)
        {
            Loaded += (_, _) => ClearDataBtn.Focus(FocusState.Programmatic);
        }
    }

    private async void LoadState()
    {
        AdBlockToggle.IsOn = _settings.AdBlockingEnabled;
        RuleCountText.Text = $"{_filterEngine.RuleCount} rules active · {_blockedOnTab} blocked on this tab";

        if (string.IsNullOrWhiteSpace(_currentHost))
        {
            SiteAllowlistRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            CurrentHostText.Text = $"Site: {_currentHost}";
            UpdateAllowlistButton();
        }

        foreach (ComboBoxItem item in TrackingCombo.Items)
        {
            if (item.Tag?.ToString() == _settings.TrackingPrevention.ToString())
            {
                TrackingCombo.SelectedItem = item;
                break;
            }
        }

        RefreshPermissionsSummary();

        var cookies = await _privacyService.GetCookiesForUrlAsync(_activeCore, _currentUrl);
        CookieCountText.Text = string.IsNullOrWhiteSpace(_currentHost)
            ? "Open a site to inspect cookies"
            : $"Cookies for {_currentHost}: {cookies.Count}";
        ClearSiteCookiesBtn.IsEnabled = cookies.Count > 0;
    }

    private void UpdateAllowlistButton()
    {
        bool allowlisted = _filterEngine.IsSiteAllowlisted(_currentHost);
        AllowlistBtn.Content = allowlisted ? "Resume Blocking on Site" : "Pause on This Site";
    }

    private void RefreshPermissionsSummary()
    {
        var all = _permissionStore.GetAll();
        PermissionsSummaryText.Text = all.Count == 0
            ? "No saved site permission overrides."
            : string.Join("\n", all.Take(8).Select(p => $"{p.Origin} · {p.PermissionKind}: {p.Decision}"));
    }

    private void AdBlockToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.AdBlockingEnabled = AdBlockToggle.IsOn;
        _settingsStore.Save(_settings);
    }

    private void AllowlistBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentHost)) return;
        if (_filterEngine.IsSiteAllowlisted(_currentHost))
        {
            _adBlockStore.RemoveFromAllowlist(_currentHost);
        }
        else
        {
            _adBlockStore.AddToAllowlist(_currentHost);
        }

        _filterEngine.SetAllowlist(_adBlockStore.GetAllowlist());
        UpdateAllowlistButton();
    }

    private async void UpdateListsBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdateListsBtn.IsEnabled = false;
        UpdateStatusText.Text = "Downloading tracker list...";
        try
        {
            int rules = await _filterUpdater.UpdateFilterListAsync(DefaultTrackerRules.PeterLoweListUrl);
            UpdateStatusText.Text = $"Updated ({rules} rules active).";
            RuleCountText.Text = $"{_filterEngine.RuleCount} rules active · {_blockedOnTab} blocked on this tab";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Update failed: {ex.Message}";
        }
        finally
        {
            UpdateListsBtn.IsEnabled = true;
        }
    }

    private void TrackingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (TrackingCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<TrackingPreventionMode>(tag, out var mode))
        {
            _settings.TrackingPrevention = mode;
            _settingsStore.Save(_settings);
            if (_activeCore is not null)
            {
                _privacyService.ApplyProfileAndSecuritySettings(_activeCore, _activeCore.Profile.IsInPrivateModeEnabled);
            }
        }
    }

    private async void ClearSiteCookiesBtn_Click(object sender, RoutedEventArgs e)
    {
        await _privacyService.DeleteCookiesForUrlAsync(_activeCore, _currentUrl);
        CookieCountText.Text = $"Cookies for {_currentHost}: 0";
        ClearSiteCookiesBtn.IsEnabled = false;
    }

    private void ClearPermissionsBtn_Click(object sender, RoutedEventArgs e)
    {
        _permissionStore.ClearAll();
        RefreshPermissionsSummary();
    }

    private async void ClearDataBtn_Click(object sender, RoutedEventArgs e)
    {
        ClearDataBtn.IsEnabled = false;
        ClearDataStatusText.Text = "Clearing...";
        await _privacyService.ClearBrowsingDataAsync(_activeCore, new ClearDataOptions(
            ClearHistoryCheck.IsChecked == true,
            ClearCookiesCheck.IsChecked == true,
            ClearCacheCheck.IsChecked == true,
            false,
            ClearDownloadsCheck.IsChecked == true));
        ClearDataStatusText.Text = "Selected browsing data cleared.";
        ClearDataBtn.IsEnabled = true;
    }
}
