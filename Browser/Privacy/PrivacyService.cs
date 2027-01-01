using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Core;
using Browser.Core.Navigation;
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
    bool ClearDownloads,
    DateTimeOffset? StartTimeUtc = null);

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
    private readonly ConcurrentDictionary<(string Scope, string Origin, string Kind), string> _privateSessionPermissions = new();
    private readonly ConcurrentDictionary<(string Scope, string Origin), string> _sessionAllowedUntrustedCerts = new();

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

    public static string GetFriendlyPermissionName(string kind) => kind switch
    {
        nameof(CoreWebView2PermissionKind.Camera) => "Camera",
        nameof(CoreWebView2PermissionKind.Microphone) => "Microphone",
        nameof(CoreWebView2PermissionKind.Geolocation) => "Location",
        nameof(CoreWebView2PermissionKind.Notifications) => "Notifications",
        nameof(CoreWebView2PermissionKind.ClipboardRead) => "Clipboard Read",
        nameof(CoreWebView2PermissionKind.MultipleAutomaticDownloads) => "Automatic Downloads",
        nameof(CoreWebView2PermissionKind.Autoplay) => "Autoplay Media",
        nameof(CoreWebView2PermissionKind.FileReadWrite) => "File Access",
        nameof(CoreWebView2PermissionKind.LocalFonts) => "Local Fonts",
        nameof(CoreWebView2PermissionKind.OtherSensors) => "Device Sensors",
        nameof(CoreWebView2PermissionKind.MidiSystemExclusiveMessages) => "MIDI Devices",
        nameof(CoreWebView2PermissionKind.WindowManagement) => "Window Placement",
        PopupPolicy.PermissionKind => "Pop-ups",
        _ => kind
    };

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
            AppThemeMode.Light or AppThemeMode.Paper => CoreWebView2PreferredColorScheme.Light,
            AppThemeMode.System => CoreWebView2PreferredColorScheme.Auto,
            _ => CoreWebView2PreferredColorScheme.Dark
        };
    }

    public string? GetEffectivePermissionDecision(string origin, string kind, bool isPrivate, string? privateScopeKey = null)
    {
        if (SecurityNavigationPolicy.ShouldReadPersistedSitePermission(isPrivate))
        {
            return _permissionStore.GetDecision(origin, kind);
        }

        if (!string.IsNullOrWhiteSpace(privateScopeKey) &&
            _privateSessionPermissions.TryGetValue((privateScopeKey, origin, kind), out var privDecision))
        {
            return privDecision;
        }

        return null;
    }

    public void RecordPrivatePermissionDecision(string? privateScopeKey, string origin, string kind, bool allow)
    {
        if (!string.IsNullOrWhiteSpace(privateScopeKey))
        {
            _privateSessionPermissions[(privateScopeKey, origin, kind)] = allow ? "Allow" : "Deny";
        }
    }

    public void ClearPrivatePermissions(string? privateScopeKey)
    {
        if (string.IsNullOrWhiteSpace(privateScopeKey)) return;
        foreach (var key in _privateSessionPermissions.Keys.Where(k => k.Scope == privateScopeKey).ToList())
        {
            _privateSessionPermissions.TryRemove(key, out _);
        }
    }

    public void HandlePermissionRequested(
        CoreWebView2 core,
        CoreWebView2PermissionRequestedEventArgs args,
        DispatcherQueue dispatcher,
        Func<XamlRoot?> xamlRootProvider,
        bool isPrivate,
        string? privateScopeKey = null,
        Func<ContentDialog, Task<ContentDialogResult>>? modalDialogHost = null)
    {
        var origin = SecurityNavigationPolicy.NormalizeOrigin(args.Uri);
        if (origin is null)
        {
            _logger.LogInformation("Permission denied (invalid origin): Kind={Kind}", args.PermissionKind);
            args.State = CoreWebView2PermissionState.Deny;
            return;
        }

        var kind = args.PermissionKind.ToString();
        _logger.LogInformation("Permission requested: Kind={Kind}, Origin={Origin}, Private={Private}",
            kind, Browser.Core.Utilities.LogSanitizer.SanitizeUrlForLog(origin, isPrivate), isPrivate);
        var saved = GetEffectivePermissionDecision(origin, kind, isPrivate, privateScopeKey);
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

        if (xamlRootProvider() is null)
        {
            args.State = CoreWebView2PermissionState.Deny;
            return;
        }

        var deferral = args.GetDeferral();
        bool deferralCompleted = false;
        void CompleteDeferral()
        {
            if (!deferralCompleted)
            {
                deferralCompleted = true;
                try { deferral.Complete(); } catch { }
            }
        }

        bool enqueued = dispatcher.TryEnqueue(async () =>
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
                    Content = isPrivate
                        ? "Private sessions remember choices only until this window closes"
                        : "Remember this decision for this site",
                    IsChecked = true,
                    IsEnabled = !isPrivate
                };

                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock
                {
                    Text = $"{origin} wants permission to access: {GetFriendlyPermissionName(kind)}",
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

                var res = modalDialogHost is not null
                    ? await modalDialogHost(dialog)
                    : await dialog.ShowAsync();
                bool allow = res == ContentDialogResult.Primary;
                args.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;

                if (isPrivate)
                {
                    RecordPrivatePermissionDecision(privateScopeKey, origin, kind, allow);
                }
                else if (rememberCheck.IsChecked == true)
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
                CompleteDeferral();
            }
        });

        if (!enqueued)
        {
            args.State = CoreWebView2PermissionState.Deny;
            CompleteDeferral();
        }
    }

    public void HandleCertificateErrorRequested(
        CoreWebView2ServerCertificateErrorDetectedEventArgs args,
        bool isTopLevel,
        DispatcherQueue dispatcher,
        Func<XamlRoot?> xamlRootProvider,
        bool isPrivate = false,
        string? privateScopeKey = null)
    {
        _ = dispatcher;
        _ = xamlRootProvider;
        var origin = SecurityNavigationPolicy.NormalizeOrigin(args.RequestUri);
        var scope = isPrivate ? (privateScopeKey ?? "private") : "normal";
        var certFingerprint = args.ServerCertificate?.ToPemEncoding() ??
                              $"{args.ErrorStatus}|{args.ServerCertificate?.Subject}|{args.ServerCertificate?.Issuer}";

        if (isTopLevel &&
            origin is not null &&
            _sessionAllowedUntrustedCerts.TryGetValue((scope, origin), out var allowedKey) &&
            string.Equals(allowedKey, certFingerprint, StringComparison.Ordinal))
        {
            args.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            return;
        }

        // Fail closed by default: cancel immediately without stalling WebView2 in a modal deferral
        // and never allow Escape / dialog dismissal to bypass TLS certificate validation.
        args.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
    }

    public async Task<bool> ConfirmProceedUntrustedCertificateAsync(
        string requestUri,
        string? errorStatus,
        string? subject,
        string? issuer,
        XamlRoot xamlRoot,
        bool isPrivate = false,
        string? privateScopeKey = null,
        string? certKey = null)
    {
        await _promptLock.WaitAsync();
        try
        {
            var detail = $"Connection to {requestUri} is not private.\n\n" +
                         $"Error: {errorStatus ?? "Untrusted certificate"}\n" +
                         $"Subject: {subject ?? "Unknown"}\n" +
                         $"Issuer: {issuer ?? "Unknown"}";

            var dialog = new ContentDialog
            {
                Title = "Security Certificate Warning",
                Content = new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = "Go Back (Safe)",
                SecondaryButtonText = "Proceed Anyway (Unsafe)",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot
            };

            var res = await dialog.ShowAsync();
            // Strictly require explicit SecondaryButton confirmation; Escape/Cancel/Primary all fail closed.
            if (res == ContentDialogResult.Secondary)
            {
                var origin = SecurityNavigationPolicy.NormalizeOrigin(requestUri);
                if (origin is not null)
                {
                    var scope = isPrivate ? (privateScopeKey ?? "private") : "normal";
                    _sessionAllowedUntrustedCerts[(scope, origin)] = certKey ??
                        $"{errorStatus}|{subject}|{issuer}";
                }
                return true;
            }
            return false;
        }
        finally
        {
            _promptLock.Release();
        }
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

    public async Task<IReadOnlyList<CoreWebView2Cookie>> GetAllCookiesAsync(CoreWebView2? core, string? filter = null)
    {
        if (core is null)
        {
            return [];
        }

        try
        {
            var all = await core.Profile.CookieManager.GetCookiesAsync(string.Empty);
            if (string.IsNullOrWhiteSpace(filter))
            {
                return all;
            }

            var q = filter.Trim();
            return all.Where(c =>
                c.Domain.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public void DeleteCookie(CoreWebView2? core, CoreWebView2Cookie cookie)
    {
        if (core is null) return;
        try
        {
            core.Profile.CookieManager.DeleteCookie(cookie);
        }
        catch
        {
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

    public async Task ClearOriginStorageAsync(CoreWebView2? core, string? url)
    {
        if (core is null || string.IsNullOrWhiteSpace(url)) return;
        await DeleteCookiesForUrlAsync(core, url);

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            try
            {
                await core.ExecuteScriptAsync(
                    """
                    (async () => {
                        try { localStorage.clear(); } catch {}
                        try { sessionStorage.clear(); } catch {}
                        try {
                            if (window.caches) {
                                const keys = await caches.keys();
                                await Promise.all(keys.map(k => caches.delete(k)));
                            }
                        } catch {}
                        try {
                            if (navigator.serviceWorker) {
                                const regs = await navigator.serviceWorker.getRegistrations();
                                await Promise.all(regs.map(r => r.unregister()));
                            }
                        } catch {}
                        try {
                            if (indexedDB && indexedDB.databases) {
                                const dbs = await indexedDB.databases();
                                for (const db of dbs) {
                                    if (db.name) indexedDB.deleteDatabase(db.name);
                                }
                            }
                        } catch {}
                    })();
                    """);
            }
            catch
            {
            }
        }
    }

    public async Task ClearCertificateExceptionsAsync(CoreWebView2? core)
    {
        _sessionAllowedUntrustedCerts.Clear();
        if (core is null) return;
        try
        {
            await core.ClearServerCertificateErrorActionsAsync();
        }
        catch
        {
        }
    }

    public async Task ClearBrowsingDataAsync(CoreWebView2? anyCore, ClearDataOptions options)
    {
        if (options.ClearHistory)
        {
            if (options.StartTimeUtc is { } start)
            {
                _historyStore.DeleteSince(start);
            }
            else
            {
                _historyStore.ClearAll();
            }
            _closedTabStore.ClearAll();
        }
        if ((options.ClearHistory || options.ClearCache) && options.StartTimeUtc is null)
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
                if (options.StartTimeUtc is { } startUtc)
                {
                    await anyCore.Profile.ClearBrowsingDataAsync(kinds, startUtc.UtcDateTime, DateTime.UtcNow);
                }
                else
                {
                    await anyCore.Profile.ClearBrowsingDataAsync(kinds);
                }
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
