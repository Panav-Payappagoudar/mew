using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Privacy;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Browser.Views;

public sealed partial class PrivacyDialog : ContentDialog
{
    public sealed record CookieRow(CoreWebView2Cookie Cookie, string DisplayTitle, string DisplaySubtitle);

    public sealed record PermissionRow(string Origin, string PermissionKind, string Decision, string Detail, string ToggleLabel);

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
    private readonly string? _currentOrigin;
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

        _currentOrigin = SecurityNavigationPolicy.NormalizeOrigin(currentUrl);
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

        bool isPrivateProfile = _activeCore?.Profile.IsInPrivateModeEnabled == true;
        CurrentSitePermRow.Visibility = _currentOrigin is not null && !isPrivateProfile
            ? Visibility.Visible
            : Visibility.Collapsed;

        foreach (ComboBoxItem item in TrackingCombo.Items)
        {
            if (item.Tag?.ToString() == _settings.TrackingPrevention.ToString())
            {
                TrackingCombo.SelectedItem = item;
                break;
            }
        }

        RefreshPermissionsList();
        await RefreshCookiesUIAsync();
    }

    private async Task RefreshCookiesUIAsync()
    {
        var siteCookies = await _privacyService.GetCookiesForUrlAsync(_activeCore, _currentUrl);
        CookieCountText.Text = string.IsNullOrWhiteSpace(_currentHost)
            ? "Open an HTTP/HTTPS site to clear its origin storage"
            : $"Cookies on {_currentHost}: {siteCookies.Count}";
        ClearSiteStorageBtn.IsEnabled = _activeCore is not null && _currentOrigin is not null;

        var filter = string.IsNullOrWhiteSpace(CookieSearchBox.Text) ? _currentHost : CookieSearchBox.Text;
        var allCookies = await _privacyService.GetAllCookiesAsync(_activeCore, filter);
        CookiesList.ItemsSource = allCookies.Take(60).Select(c =>
        {
            var attrs = new List<string>();
            if (c.IsSecure) attrs.Add("Secure");
            if (c.IsHttpOnly) attrs.Add("HttpOnly");
            if (c.IsSession) attrs.Add("Session");
            var attrText = attrs.Count == 0 ? "Standard" : string.Join(" · ", attrs);
            return new CookieRow(c, $"{c.Name} ({c.Domain})", $"{c.Path} · {attrText}");
        }).ToList();
    }

    private void UpdateAllowlistButton()
    {
        bool allowlisted = _filterEngine.IsSiteAllowlisted(_currentHost);
        AllowlistBtn.Content = allowlisted ? "Resume Blocking on Site" : "Pause on This Site";
    }

    private void RefreshPermissionsList()
    {
        var all = _permissionStore.GetAll();
        var rows = all.Select(p =>
        {
            var friendly = PrivacyService.GetFriendlyPermissionName(p.PermissionKind);
            var toggleLabel = p.Decision == "Allow" ? "Block" : "Allow";
            return new PermissionRow(
                p.Origin,
                p.PermissionKind,
                p.Decision,
                $"{friendly}: {p.Decision}",
                toggleLabel);
        }).ToList();

        PermissionsList.ItemsSource = rows;
        PermissionsEmptyText.Text = rows.Count == 0
            ? "No saved site permission overrides."
            : string.Empty;
        PermissionsEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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

    private async void CookieSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => await RefreshCookiesUIAsync();

    private async void DeleteCookie_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CookieRow row })
        {
            _privacyService.DeleteCookie(_activeCore, row.Cookie);
            await RefreshCookiesUIAsync();
        }
    }

    private async void ClearSiteStorageBtn_Click(object sender, RoutedEventArgs e)
    {
        await _privacyService.ClearOriginStorageAsync(_activeCore, _currentUrl);
        await RefreshCookiesUIAsync();
    }

    private async void ResetCertExceptionsBtn_Click(object sender, RoutedEventArgs e)
    {
        await _privacyService.ClearCertificateExceptionsAsync(_activeCore);
        CertStatusText.Text = "Cleared temporary TLS certificate exceptions.";
    }

    private void ApplySitePermBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentOrigin is null) return;
        var kind = (QuickPermKindCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var decision = (QuickPermDecisionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(decision)) return;

        if (decision == "Default")
        {
            _permissionStore.Remove(_currentOrigin, kind);
        }
        else
        {
            _permissionStore.SetDecision(_currentOrigin, kind, decision);
        }
        RefreshPermissionsList();
    }

    private void TogglePermissionRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: PermissionRow row }) return;
        var next = row.Decision == "Allow" ? "Deny" : "Allow";
        _permissionStore.SetDecision(row.Origin, row.PermissionKind, next);
        RefreshPermissionsList();
    }

    private void RevokePermissionRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: PermissionRow row }) return;
        _permissionStore.Remove(row.Origin, row.PermissionKind);
        RefreshPermissionsList();
    }

    private void ClearPermissionsBtn_Click(object sender, RoutedEventArgs e)
    {
        _permissionStore.ClearAll();
        RefreshPermissionsList();
    }

    private async void ClearDataBtn_Click(object sender, RoutedEventArgs e)
    {
        ClearDataBtn.IsEnabled = false;
        ClearDataStatusText.Text = "Clearing...";

        var rangeTag = (ClearRangeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? startUtc = rangeTag switch
        {
            "1h" => now.AddHours(-1),
            "24h" => now.AddHours(-24),
            "7d" => now.AddDays(-7),
            "4w" => now.AddDays(-28),
            _ => null
        };

        await _privacyService.ClearBrowsingDataAsync(_activeCore, new ClearDataOptions(
            ClearHistoryCheck.IsChecked == true,
            ClearCookiesCheck.IsChecked == true,
            ClearCacheCheck.IsChecked == true,
            ClearPermissionsCheck.IsChecked == true,
            ClearDownloadsCheck.IsChecked == true,
            startUtc));

        RefreshPermissionsList();
        await RefreshCookiesUIAsync();
        ClearDataStatusText.Text = "Selected browsing data cleared.";
        ClearDataBtn.IsEnabled = true;
    }
}
