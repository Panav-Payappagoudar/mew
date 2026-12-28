using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Browser.Privacy;

public sealed record ClearDataOptions(
    bool ClearHistory,
    bool ClearCookies,
    bool ClearCache,
    bool ClearPermissions,
    bool ClearDownloads);

public sealed class PrivacyService
{
    private readonly BrowserSettings _settings;
    private readonly HistoryStore _historyStore;
    private readonly DownloadStore _downloadStore;
    private readonly ClosedTabStore _closedTabStore;
    private readonly SitePermissionStore _permissionStore;
    private readonly FaviconCacheService _faviconCache;
    private readonly ILogger<PrivacyService> _logger;
    private readonly SemaphoreSlim _promptLock = new(1, 1);

    public PrivacyService(
        BrowserSettings settings,
        HistoryStore historyStore,
        DownloadStore downloadStore,
        ClosedTabStore closedTabStore,
        SitePermissionStore permissionStore,
        FaviconCacheService faviconCache,
        ILogger<PrivacyService> logger)
    {
        _settings = settings;
        _historyStore = historyStore;
        _downloadStore = downloadStore;
        _closedTabStore = closedTabStore;
        _permissionStore = permissionStore;
        _faviconCache = faviconCache;
        _logger = logger;
    }

    public void ApplyProfileAndSecuritySettings(CoreWebView2 core, bool isPrivate)
    {
        core.Settings.IsPasswordAutosaveEnabled = !isPrivate && _settings.PasswordAutosaveEnabled;
        core.Settings.IsGeneralAutofillEnabled = !isPrivate && _settings.GeneralAutofillEnabled;

        core.Profile.PreferredTrackingPreventionLevel = _settings.TrackingPrevention switch
        {
            TrackingPreventionMode.None => CoreWebView2TrackingPreventionLevel.None,
            TrackingPreventionMode.Basic => CoreWebView2TrackingPreventionLevel.Basic,
            TrackingPreventionMode.Strict => CoreWebView2TrackingPreventionLevel.Strict,
            _ => CoreWebView2TrackingPreventionLevel.Balanced
        };

        core.Profile.PreferredColorScheme = _settings.Theme switch
        {
            AppThemeMode.Dark => CoreWebView2PreferredColorScheme.Dark,
            AppThemeMode.Light => CoreWebView2PreferredColorScheme.Light,
            _ => CoreWebView2PreferredColorScheme.Auto
        };
    }

    public void HandlePermissionRequested(
        CoreWebView2 core,
        CoreWebView2PermissionRequestedEventArgs args,
        DispatcherQueue dispatcher,
        Func<XamlRoot?> xamlRootProvider,
        bool isPrivate)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
        {
            args.State = CoreWebView2PermissionState.Deny;
            return;
        }

        var origin = $"{uri.Scheme}://{uri.Authority}";
        var kind = args.PermissionKind.ToString();

        // Check saved decision (non-private or read-only lookup)
        var saved = _permissionStore.GetDecision(origin, kind);
        if (saved == "Allow")
        {
            args.State = CoreWebView2PermissionState.Allow;
            return;
        }
        if (saved == "Deny")
        {
            args.State = CoreWebView2PermissionState.Deny;
            return;
        }

        // Prompt user cleanly using deferral (serialized so overlapping prompts never crash WinUI ContentDialog)
        var deferral = args.GetDeferral();
        dispatcher.TryEnqueue(async () =>
        {
            await _promptLock.WaitAsync();
            try
            {
                var root = xamlRootProvider();
                if (root is null)
                {
                    args.State = CoreWebView2PermissionState.Deny;
                    return;
                }

                var rememberCheck = new CheckBox
                {
                    Content = "Remember this decision for this site",
                    IsChecked = !isPrivate,
                    IsEnabled = !isPrivate
                };

                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock
                {
                    Text = $"{origin} wants permission to access: {kind}",
                    TextWrapping = TextWrapping.Wrap
                });
                panel.Children.Add(rememberCheck);

                var dialog = new ContentDialog
                {
                    Title = "Site Permission Request",
                    Content = panel,
                    PrimaryButtonText = "Allow",
                    CloseButtonText = "Block",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = root
                };

                var res = await dialog.ShowAsync();
                bool allow = res == ContentDialogResult.Primary;
                args.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;

                if (!isPrivate && rememberCheck.IsChecked == true)
                {
                    _permissionStore.SetDecision(origin, kind, allow ? "Allow" : "Deny");
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Permission prompt failed");
                args.State = CoreWebView2PermissionState.Deny;
            }
            finally
            {
                _promptLock.Release();
                deferral.Complete();
            }
        });
    }

    public async Task<IReadOnlyList<CoreWebView2Cookie>> GetCookiesForUrlAsync(CoreWebView2? core, string? url)
    {
        if (core is null || string.IsNullOrWhiteSpace(url))
        {
            return [];
        }

        try
        {
            return await core.Profile.CookieManager.GetCookiesAsync(url);
        }
        catch
        {
            return [];
        }
    }

    public async Task DeleteCookiesForUrlAsync(CoreWebView2? core, string? url)
    {
        if (core is null || string.IsNullOrWhiteSpace(url)) return;
        var cookies = await GetCookiesForUrlAsync(core, url);
        foreach (var cookie in cookies)
        {
            core.Profile.CookieManager.DeleteCookie(cookie);
        }
    }

    public async Task ClearBrowsingDataAsync(CoreWebView2? anyCore, ClearDataOptions options)
    {
        if (options.ClearHistory)
        {
            _historyStore.ClearAll();
            _closedTabStore.ClearAll();
        }
        if (options.ClearHistory || options.ClearCache)
        {
            _faviconCache.Clear();
        }
        if (options.ClearDownloads)
        {
            _downloadStore.ClearAll();
        }
        if (options.ClearPermissions)
        {
            _permissionStore.ClearAll();
        }

        if (anyCore is not null)
        {
            CoreWebView2BrowsingDataKinds kinds = 0;
            if (options.ClearHistory) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
            if (options.ClearCookies) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage;
            if (options.ClearCache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
            if (options.ClearDownloads) kinds |= CoreWebView2BrowsingDataKinds.DownloadHistory;

            if (kinds != 0)
            {
                await anyCore.Profile.ClearBrowsingDataAsync(kinds);
            }
        }
    }

    public async Task DisposePrivateProfileAsync(CoreWebView2? privateCore)
    {
        if (privateCore is null) return;
        try
        {
            await privateCore.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
            privateCore.Profile.Delete();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Cleanup of private WebView2 profile encountered warning");
        }
    }
}
