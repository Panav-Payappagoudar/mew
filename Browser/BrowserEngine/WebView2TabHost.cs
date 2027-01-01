using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Browser.AdBlocking;
using Browser.Core.Navigation;
using Browser.Core.Utilities;
using Browser.Privacy;
using Browser.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace Browser.BrowserEngine;

public sealed record SiteSecuritySnapshot(
    string SecurityState,
    string? Subject,
    string? Issuer,
    DateTimeOffset? ValidToUtc,
    string? MixedContentWarning,
    bool HasCertificateError,
    string? ErrorStatusText);

public sealed class WebView2TabHost : IDisposable
{
    private readonly IWebView2EnvironmentService _environmentService;
    private readonly FaviconCacheService _faviconCache;
    private readonly WebResourceBlockerService _blockerService;
    private readonly PrivacyService _privacyService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly Func<XamlRoot?> _xamlRootProvider;
    private readonly Func<string> _paletteShortcutProvider;
    private readonly Func<IReadOnlyDictionary<string, string>?> _customShortcutsProvider;
    private readonly Func<bool> _shouldInterceptEscapeProvider;
    private readonly Func<bool> _touchpadGesturesEnabledProvider;
    private readonly ILogger<WebView2TabHost> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly string _keyBridgeNonce = Guid.NewGuid().ToString("N");

    private WebView2? _webView;
    private IDisposable? _blockerAttachment;
    private bool _isInitialized;
    private bool _hasCrashed;
    private bool _disposed;
    private bool _isEditableFocused;
    private string? _pendingUrl;
    private string? _lastHostInitiatedUrl;
    private bool _isCurrentViewSource;
    private bool _isPrivate;
    private string _profileName = "Default";
    private double _pendingRestoreScrollY;
    private ulong _activeNavigationId;
    private DateTimeOffset _lastNavStartedUtc = DateTimeOffset.MinValue;
    private CoreWebView2DevToolsProtocolEventReceiver? _securityEventReceiver;
    private CoreWebView2DevToolsProtocolEventReceiver? _visibleSecurityEventReceiver;

    public Guid TabId { get; }
    public WebView2? Control => _webView;
    public CoreWebView2? Core => _webView?.CoreWebView2;
    public SiteSecuritySnapshot CurrentSecurityInfo { get; private set; } =
        new("neutral", null, null, null, null, false, null);
    public bool IsInitialized => _isInitialized;
    public bool IsSuspended => _webView?.CoreWebView2?.IsSuspended ?? false;
    public string CurrentUrl { get; private set; } = string.Empty;
    public string Title { get; private set; } = "New Tab";
    public string? FaviconUri { get; private set; }
    public ImageSource? FaviconImage { get; private set; }
    public bool IsLoading { get; private set; }
    public bool IsAudioPlaying { get; private set; }
    public bool IsMuted { get; private set; }
    public bool HasUnsavedInput { get; private set; }
    public int BlockedRequestCount { get; private set; }
    public double ZoomFactor { get; private set; } = 1.0;
    public bool IsEditableFocused => _isEditableFocused;
    public bool CanGoBack => _webView?.CanGoBack ?? false;
    public bool CanGoForward => _webView?.CanGoForward ?? false;

    public event Action<WebView2TabHost>? StateChanged;
    public event Action<WebView2TabHost, ImageSource?, string?>? FaviconUpdated;
    public event Action<WebView2TabHost, ErrorPageInfo>? NavigationFailed;
    public event Action<WebView2TabHost, CoreWebView2NewWindowRequestedEventArgs>? NewWindowRequested;
    public event Action<WebView2TabHost>? WindowCloseRequested;
    public event Action<WebView2TabHost, bool>? FullScreenChanged;
    public event Action<WebView2TabHost, CoreWebView2ProcessFailedKind>? ProcessCrashed;
    public event Action<WebView2TabHost, bool>? UnsavedInputChanged;
    public event Action<WebView2TabHost, CoreWebView2DownloadStartingEventArgs>? DownloadStarting;
    public event Action<WebView2TabHost, string>? ExternalProtocolRequested;
    public event Action<WebView2TabHost, int, int>? FindMatchCountChanged;
    public event Action<WebView2TabHost, int>? BlockedCountChanged;
    public event Action<WebView2TabHost, VirtualKey, ShortcutModifiers>? ShellShortcutPressed;
    public event Action<WebView2TabHost, BrowserShortcutCommand>? GestureTriggered;
    public event Action<WebView2TabHost, WebView2>? ControlRecreated;

    public bool IsSecureHttps => CurrentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public WebView2TabHost(
        Guid tabId,
        IWebView2EnvironmentService environmentService,
        FaviconCacheService faviconCache,
        WebResourceBlockerService blockerService,
        PrivacyService privacyService,
        DispatcherQueue dispatcherQueue,
        Func<XamlRoot?> xamlRootProvider,
        ILogger<WebView2TabHost> logger,
        bool isPrivate = false,
        string profileName = "Default",
        Func<string>? paletteShortcutProvider = null,
        Func<IReadOnlyDictionary<string, string>?>? customShortcutsProvider = null,
        Func<bool>? shouldInterceptEscapeProvider = null,
        Func<bool>? touchpadGesturesEnabledProvider = null)
    {
        TabId = tabId;
        _environmentService = environmentService;
        _faviconCache = faviconCache;
        _blockerService = blockerService;
        _privacyService = privacyService;
        _dispatcherQueue = dispatcherQueue;
        _xamlRootProvider = xamlRootProvider;
        _logger = logger;
        _isPrivate = isPrivate;
        _profileName = string.IsNullOrWhiteSpace(profileName) ? "Default" : profileName;
        _paletteShortcutProvider = paletteShortcutProvider ?? (() => ShortcutRegistry.DefaultCommandPaletteShortcut);
        _customShortcutsProvider = customShortcutsProvider ?? (() => null);
        _shouldInterceptEscapeProvider = shouldInterceptEscapeProvider ?? (() => false);
        _touchpadGesturesEnabledProvider = touchpadGesturesEnabledProvider ?? (() => true);
    }

    private KeyEventHandler? _webViewKeyDownHandler;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetKeyState")]
    private static extern short NativeGetKeyState(int nVirtKey);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short NativeGetAsyncKeyState(int nVirtKey);

    public WebView2 EnsureControlCreated()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_webView is not null)
        {
            return _webView;
        }

        _webView = new WebView2
        {
            DefaultBackgroundColor = ColorHelper.FromArgb(255, 17, 19, 22)
        };
        _webView.PreviewKeyDown += OnWebViewPreviewKeyDown;
        _webViewKeyDownHandler ??= new KeyEventHandler(OnWebViewKeyDownFallback);
        _webView.AddHandler(UIElement.KeyDownEvent, _webViewKeyDownHandler, true);
        return _webView;
    }

    public void SetThemeBackground(bool isLight)
    {
        if (_webView is not null)
        {
            _webView.DefaultBackgroundColor = isLight
                ? ColorHelper.FromArgb(255, 246, 247, 249)
                : ColorHelper.FromArgb(255, 17, 19, 22);
        }
    }

    private void OnWebViewKeyDownFallback(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled) return;
        OnWebViewPreviewKeyDown(sender, e);
    }

    private static bool IsModifierPressed(int nativeVk, VirtualKey xamlVk)
        => (NativeGetAsyncKeyState(nativeVk) & 0x8000) != 0 ||
           (NativeGetKeyState(nativeVk) & 0x8000) != 0 ||
           Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(xamlVk)
               .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnWebViewPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = IsModifierPressed(0x11 /* VK_CONTROL */, VirtualKey.Control);
        var shift = IsModifierPressed(0x10 /* VK_SHIFT */, VirtualKey.Shift);
        var alt = IsModifierPressed(0x12 /* VK_MENU */, VirtualKey.Menu);

        var modifiers = ShortcutModifiers.None;
        if (ctrl) modifiers |= ShortcutModifiers.Control;
        if (shift) modifiers |= ShortcutModifiers.Shift;
        if (alt) modifiers |= ShortcutModifiers.Alt;

        if (e.Key == VirtualKey.Escape && _shouldInterceptEscapeProvider())
        {
            e.Handled = true;
            ShellShortcutPressed?.Invoke(this, e.Key, modifiers);
            return;
        }

        if (ShortcutRegistry.ShouldInterceptInWebView(
                (int)e.Key,
                modifiers,
                _isEditableFocused,
                _paletteShortcutProvider(),
                _customShortcutsProvider()))
        {
            e.Handled = true;
            ShellShortcutPressed?.Invoke(this, e.Key, modifiers);
        }
    }

    public void SetVisible(bool isVisible)
    {
        if (_webView is not null)
        {
            _webView.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isInitialized)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_isInitialized)
            {
                return;
            }

            var webView = EnsureControlCreated();
            var env = await _environmentService.GetOrCreateEnvironmentAsync(cancellationToken);
            if (_disposed)
            {
                return;
            }

            var controllerOptions = env.CreateCoreWebView2ControllerOptions();
            controllerOptions.IsInPrivateModeEnabled = _isPrivate;
            controllerOptions.ProfileName = SanitizeProfileName(_profileName);

            await webView.EnsureCoreWebView2Async(env, controllerOptions);
            if (_disposed || webView.CoreWebView2 is not { } core)
            {
                return;
            }
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = true;
            core.Settings.IsZoomControlEnabled = true;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;

            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += OnNavigationCompleted;
            core.SourceChanged += OnSourceChanged;
            core.HistoryChanged += OnHistoryChanged;
            core.DocumentTitleChanged += OnDocumentTitleChanged;
            core.FaviconChanged += OnFaviconChanged;
            core.IsDocumentPlayingAudioChanged += OnAudioStateChanged;
            core.IsMutedChanged += OnAudioStateChanged;
            core.ContainsFullScreenElementChanged += OnFullScreenChanged;
            core.NewWindowRequested += OnNewWindowRequested;
            core.WindowCloseRequested += OnWindowCloseRequested;
            core.ProcessFailed += OnProcessFailed;
            core.WebMessageReceived += OnWebMessageReceived;
            core.DownloadStarting += OnDownloadStarting;
            core.PermissionRequested += OnPermissionRequested;
            core.ServerCertificateErrorDetected += OnServerCertificateErrorDetected;
            core.Find.MatchCountChanged += OnFindMatchesChanged;
            core.Find.ActiveMatchIndexChanged += OnFindMatchesChanged;

            _securityEventReceiver = core.GetDevToolsProtocolEventReceiver("Security.securityStateChanged");
            _securityEventReceiver.DevToolsProtocolEventReceived += OnSecurityStateChanged;
            _visibleSecurityEventReceiver = core.GetDevToolsProtocolEventReceiver("Security.visibleSecurityStateChanged");
            _visibleSecurityEventReceiver.DevToolsProtocolEventReceived += OnVisibleSecurityStateChanged;
            try
            {
                await core.CallDevToolsProtocolMethodAsync("Security.enable", "{}");
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "CDP Security.enable unavailable");
            }

            _privacyService.ApplyProfileAndSecuritySettings(core, _isPrivate);
            _blockerAttachment = _blockerService.AttachToWebView(
                core,
                () => CurrentUrl,
                _ =>
                {
                    BlockedRequestCount++;
                    BlockedCountChanged?.Invoke(this, BlockedRequestCount);
                });

            // Trusted per-frame shortcut bridge (runs in top document + subframes) + form/gesture tracking
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                $$"""
                (() => {
                    const isEditable = (el) => !!el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' || el.tagName === 'SELECT' || el.isContentEditable);
                    if (!window.__mewKeyHooked) {
                        window.__mewKeyHooked = true;
                        const __mewKeyNonce = '{{_keyBridgeNonce}}';
                        const __fnKeys = new Set([27, 113, 114, 116, 117, 122, 123, 166, 167]);
                        const __preventSet = new Set(['1:9','3:9','1:33','1:34','1:84','3:84','1:87','3:87','1:78','3:78','1:82','3:82','1:76','4:68','1:75','1:69','1:70','1:68','3:79','3:66','1:72','1:74','1:80','1:83','1:79','3:46','1:220','5:82','3:80','1:85','1:188','1:187','3:187','1:107','1:189','1:109','1:48','1:96','1:49','1:50','1:51','1:52','1:53','1:54','1:55','1:56','1:57','0:116','1:116','0:122','0:123','3:73','4:37','4:39','4:36']);
                        window.addEventListener('keydown', (e) => {
                            if (!e.isTrusted) return;
                            const vk = e.keyCode || 0;
                            if (!vk || vk === 16 || vk === 17 || vk === 18 || vk === 91 || vk === 92) return;
                            const mods = (e.ctrlKey ? 1 : 0) | (e.shiftKey ? 2 : 0) | (e.altKey ? 4 : 0);
                            if (mods === 0 && !__fnKeys.has(vk)) return;
                            if (mods === 1 && (vk === 65 || vk === 67 || vk === 86 || vk === 88 || vk === 89 || vk === 90)) return;
                            const ed = isEditable(e.target) || isEditable(document.activeElement);
                            if (ed && mods === 1 && vk === 66) return;
                            if (__preventSet.has(mods + ':' + vk)) {
                                e.preventDefault();
                                e.stopPropagation();
                            }
                            try { window.chrome?.webview?.postMessage('mew:key:' + __mewKeyNonce + ':' + vk + ':' + mods + ':' + (ed ? '1' : '0')); } catch {}
                        }, { capture: true, passive: false });
                    }

                    let isSameOriginTop = false;
                    try { isSameOriginTop = window.top === window.self || window.top.location.origin === window.location.origin; } catch { isSameOriginTop = false; }
                    if (!isSameOriginTop || window.__mewDirtyHooked) return;
                    window.__mewDirtyHooked = true;
                    let dirtySent = false;
                    let editSent = false;
                    const notify = (flag) => {
                        if (dirtySent === flag) return;
                        dirtySent = flag;
                        try { window.chrome?.webview?.postMessage(flag ? 'mew:dirty:1' : 'mew:dirty:0'); } catch {}
                    };
                    const notifyEdit = (flag) => {
                        if (editSent === flag) return;
                        editSent = flag;
                        try { window.chrome?.webview?.postMessage(flag ? 'mew:edit:1' : 'mew:edit:0'); } catch {}
                    };
                    document.addEventListener('focusin', (e) => notifyEdit(isEditable(e.target)), { passive: true, capture: true });
                    document.addEventListener('focusout', () => setTimeout(() => notifyEdit(isEditable(document.activeElement)), 0), { passive: true, capture: true });
                    document.addEventListener('input', (e) => {
                        const t = e.target;
                        if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.isContentEditable)) {
                            if (t.type !== 'search' && t.value !== '') notify(true);
                        }
                    }, { passive: true, capture: true });
                    document.addEventListener('submit', () => notify(false), { passive: true, capture: true });

                    let gAccX = 0, gAccY = 0, gLastTs = 0, gCooldownUntil = 0;
                    const canAncestorConsume = (startEl, dx, dy) => {
                        let el = startEl && startEl.nodeType === 1 ? startEl : startEl?.parentElement;
                        while (el && el !== document.documentElement && el !== document.body) {
                            const cs = getComputedStyle(el);
                            if (Math.abs(dy) > Math.abs(dx) && (cs.overflowY === 'auto' || cs.overflowY === 'scroll') && el.scrollHeight > el.clientHeight + 2) {
                                if ((dy < 0 && el.scrollTop > 1) || (dy > 0 && el.scrollTop + el.clientHeight < el.scrollHeight - 1)) return true;
                            }
                            if (Math.abs(dx) > Math.abs(dy) && (cs.overflowX === 'auto' || cs.overflowX === 'scroll') && el.scrollWidth > el.clientWidth + 2) {
                                if ((dx < 0 && el.scrollLeft > 1) || (dx > 0 && el.scrollLeft + el.clientWidth < el.scrollWidth - 1)) return true;
                            }
                            el = el.parentElement;
                        }
                        return false;
                    };
                    window.addEventListener('wheel', (e) => {
                        if (e.ctrlKey || e.shiftKey) return;
                        const now = Date.now();
                        if (now < gCooldownUntil) return;
                        if (gLastTs && now - gLastTs > 240) { gAccX = 0; gAccY = 0; }
                        gLastTs = now;
                        const doc = document.scrollingElement || document.documentElement;
                        const dx = e.deltaX || 0, dy = e.deltaY || 0;
                        if (canAncestorConsume(e.target, dx, dy)) { gAccX = 0; gAccY = 0; return; }
                        const atTop = (window.scrollY || doc.scrollTop || 0) <= 1;
                        const atLeft = (window.scrollX || doc.scrollLeft || 0) <= 1;
                        const atRight = (window.scrollX || doc.scrollLeft || 0) + window.innerWidth >= (doc.scrollWidth || 0) - 2;
                        if (atTop && dy < 0 && Math.abs(dy) > Math.abs(dx) * 1.6) {
                            gAccY += -dy; gAccX = 0;
                            if (gAccY >= 220) {
                                gAccX = 0; gAccY = 0; gCooldownUntil = now + 700;
                                try { window.chrome?.webview?.postMessage('mew:gesture:reload'); } catch {}
                            }
                        } else if (atLeft && dx < 0 && Math.abs(dx) > Math.abs(dy) * 1.6) {
                            gAccX += -dx; gAccY = 0;
                            if (gAccX >= 180) {
                                gAccX = 0; gAccY = 0; gCooldownUntil = now + 700;
                                try { window.chrome?.webview?.postMessage('mew:gesture:back'); } catch {}
                            }
                        } else if (atRight && dx > 0 && Math.abs(dx) > Math.abs(dy) * 1.6) {
                            gAccX += dx; gAccY = 0;
                            if (gAccX >= 180) {
                                gAccX = 0; gAccY = 0; gCooldownUntil = now + 700;
                                try { window.chrome?.webview?.postMessage('mew:gesture:forward'); } catch {}
                            }
                        } else {
                            gAccX = 0; gAccY = 0;
                        }
                    }, { passive: true, capture: true });
                })();
                """);

            _isInitialized = true;
            _logger.LogInformation("WebView2TabHost initialized for tab {TabId} (Private={Private}, Profile={Profile})",
                TabId, _isPrivate, controllerOptions.ProfileName);
        }
        finally
        {
            try
            {
                _initLock.Release();
            }
            catch (ObjectDisposedException)
            {
            }

            if (_disposed)
            {
                try { _initLock.Dispose(); } catch { }
            }
        }
    }

    public async Task NavigateAsync(string url, double restoreScrollY = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) || _disposed)
        {
            return;
        }

        if (_hasCrashed)
        {
            RecreateWebViewControl();
        }

        _pendingRestoreScrollY = restoreScrollY;
        HasUnsavedInput = false;
        _pendingUrl = url;
        _lastHostInitiatedUrl = url;
        CurrentUrl = url;
        IsLoading = true;
        StateChanged?.Invoke(this);

        try
        {
            await EnsureInitializedAsync(cancellationToken);
        }
        catch (Exception ex) when (!_disposed && ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "WebView2 initialization failed for tab {TabId}", TabId);
            IsLoading = false;
            StateChanged?.Invoke(this);
            NavigationFailed?.Invoke(
                this,
                new ErrorPageInfo(
                    url,
                    ex.GetType().Name,
                    "Browser engine failed to initialize",
                    "Microsoft Edge WebView2 Runtime could not be started cleanly. Verify WebView2 Runtime is installed and try reloading."));
            return;
        }
        catch (Exception)
        {
            IsLoading = false;
            StateChanged?.Invoke(this);
            return;
        }

        if (_disposed || _webView?.CoreWebView2 is null)
        {
            IsLoading = false;
            StateChanged?.Invoke(this);
            return;
        }

        if (_webView.CoreWebView2.IsSuspended)
        {
            _webView.CoreWebView2.Resume();
        }

        _webView.CoreWebView2.Navigate(url);
    }

    private void RecreateWebViewControl()
    {
        if (_disposed) return;

        DetachCoreHandlers();
        if (_webView is not null)
        {
            _webView.PreviewKeyDown -= OnWebViewPreviewKeyDown;
            if (_webViewKeyDownHandler is not null)
            {
                _webView.RemoveHandler(UIElement.KeyDownEvent, _webViewKeyDownHandler);
            }
            try { _webView.Close(); } catch { }
            _webView = null;
        }

        _isInitialized = false;
        _hasCrashed = false;
        var fresh = EnsureControlCreated();
        ControlRecreated?.Invoke(this, fresh);
    }

    public async Task<double> CaptureScrollYAsync()
    {
        if (_webView?.CoreWebView2 is not { } core || core.IsSuspended)
        {
            return 0;
        }

        try
        {
            var json = await core.ExecuteScriptAsync("String(window.scrollY || 0)");
            var cleaned = json?.Trim().Trim('"');
            return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ? y : 0;
        }
        catch
        {
            return 0;
        }
    }

    public void GoBack()
    {
        if (_webView?.CanGoBack == true)
        {
            _webView.GoBack();
        }
    }

    public void GoForward()
    {
        if (_webView?.CanGoForward == true)
        {
            _webView.GoForward();
        }
    }

    public void Reload()
    {
        if (!_hasCrashed && _webView?.CoreWebView2 is { } core)
        {
            try
            {
                if (core.IsSuspended)
                {
                    core.Resume();
                }

                core.Reload();
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "WebView2 Reload failed for tab {TabId}; recreating host", TabId);
                _hasCrashed = true;
            }
        }

        var target = !string.IsNullOrWhiteSpace(_pendingUrl) ? _pendingUrl : CurrentUrl;
        if (!string.IsNullOrWhiteSpace(target))
        {
            _ = NavigateAsync(target);
        }
    }

    public async Task HardReloadAsync()
    {
        if (!_hasCrashed && _webView?.CoreWebView2 is { } core)
        {
            try
            {
                if (core.IsSuspended)
                {
                    core.Resume();
                }

                await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Hard reload CDP call fell back for tab {TabId}", TabId);
                try
                {
                    core.Reload();
                    return;
                }
                catch
                {
                    _hasCrashed = true;
                }
            }
        }

        var target = !string.IsNullOrWhiteSpace(_pendingUrl) ? _pendingUrl : CurrentUrl;
        if (!string.IsNullOrWhiteSpace(target))
        {
            await NavigateAsync(target);
        }
    }

    public void Print()
    {
        _webView?.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
    }

    public async Task SavePageAsync()
    {
        if (_webView?.CoreWebView2 is { } core)
        {
            try
            {
                await core.ShowSaveAsUIAsync();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ShowSaveAsUIAsync failed");
            }
        }
    }

    public void Stop()
    {
        _webView?.CoreWebView2?.Stop();
        IsLoading = false;
        StateChanged?.Invoke(this);
    }

    public void ToggleMute()
    {
        if (_webView?.CoreWebView2 is { } core)
        {
            core.IsMuted = !core.IsMuted;
            IsMuted = core.IsMuted;
            StateChanged?.Invoke(this);
        }
    }

    public async Task SetZoomFactorAsync(double factor)
    {
        ZoomFactor = Math.Clamp(factor, 0.5, 2.5);
        if (_webView?.CoreWebView2 is { } core)
        {
            var zoomStr = ZoomFactor.ToString("0.##", CultureInfo.InvariantCulture);
            await core.ExecuteScriptAsync($"document.documentElement.style.zoom = '{zoomStr}';");
        }
        StateChanged?.Invoke(this);
    }

    public async Task StartFindAsync(string term)
    {
        if (_webView?.CoreWebView2 is not { } core)
        {
            return;
        }

        if (string.IsNullOrEmpty(term))
        {
            core.Find.Stop();
            FindMatchCountChanged?.Invoke(this, 0, 0);
            return;
        }

        var options = core.Environment.CreateFindOptions();
        options.FindTerm = term;
        options.ShouldHighlightAllMatches = true;
        options.SuppressDefaultFindDialog = true;
        await core.Find.StartAsync(options);
    }

    public void FindNext() => _webView?.CoreWebView2?.Find.FindNext();
    public void FindPrevious() => _webView?.CoreWebView2?.Find.FindPrevious();
    public void StopFind() => _webView?.CoreWebView2?.Find.Stop();

    public void OpenDevTools()
    {
        if (!_hasCrashed && _webView?.CoreWebView2 is { } core)
        {
            try
            {
                core.OpenDevToolsWindow();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "OpenDevToolsWindow failed");
            }
        }
    }

    public void InitializeDefaultZoomFactor(double defaultFactor)
    {
        if (Math.Abs(ZoomFactor - 1.0) < 0.001 && Math.Abs(defaultFactor - 1.0) > 0.01)
        {
            ZoomFactor = Math.Clamp(defaultFactor, 0.5, 2.5);
        }
    }

    public void ApplyOriginZoomBeforeNavigation(double factor)
    {
        ZoomFactor = Math.Clamp(factor, 0.5, 2.5);
    }

    public async Task<string?> ExecuteScriptRawAsync(string script)
    {
        if (_webView?.CoreWebView2 is not { } core || core.IsSuspended)
        {
            return null;
        }

        return await core.ExecuteScriptAsync(script);
    }

    public async Task<bool> TrySuspendAsync()
    {
        if (_webView?.CoreWebView2 is not { } core || core.IsSuspended)
        {
            return _webView?.CoreWebView2?.IsSuspended ?? false;
        }

        try
        {
            SetVisible(false);
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            return await core.TrySuspendAsync();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "TrySuspendAsync failed for tab {TabId}", TabId);
            return false;
        }
    }

    public void SetLowMemoryMode(bool lowMemory)
    {
        if (_webView?.CoreWebView2 is { } core && !core.IsSuspended)
        {
            core.MemoryUsageTargetLevel = lowMemory
                ? CoreWebView2MemoryUsageTargetLevel.Low
                : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
    }

    public void ResumeIfSuspended()
    {
        if (_webView?.CoreWebView2 is { } core)
        {
            if (core.IsSuspended)
            {
                core.Resume();
            }

            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        }
    }

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
        {
            if (SecurityNavigationPolicy.ShouldBlockRendererFileNavigation(
                    CurrentUrl,
                    args.Uri,
                    _lastHostInitiatedUrl,
                    args.IsRedirected))
            {
                args.Cancel = true;
                _logger.LogWarning("Blocked remote-to-file navigation attempt: {Target}", LogSanitizer.SanitizeUrlForLog(args.Uri, _isPrivate));
                return;
            }

            if (string.Equals(uri.Scheme, "view-source", StringComparison.OrdinalIgnoreCase))
            {
                var inner = args.Uri["view-source:".Length..];
                if (!Uri.TryCreate(inner, UriKind.Absolute, out var innerUri) ||
                    innerUri.Scheme is not ("http" or "https" or "file"))
                {
                    args.Cancel = true;
                    return;
                }

                var hostInitInner = _lastHostInitiatedUrl is { } hostInit &&
                    hostInit.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase)
                        ? hostInit["view-source:".Length..]
                        : _lastHostInitiatedUrl;

                if (SecurityNavigationPolicy.ShouldBlockRendererFileNavigation(
                        CurrentUrl,
                        inner,
                        hostInitInner,
                        args.IsRedirected))
                {
                    args.Cancel = true;
                    _logger.LogWarning("Blocked remote-to-view-source-file navigation attempt: {Target}", LogSanitizer.SanitizeUrlForLog(args.Uri, _isPrivate));
                    return;
                }
            }
            else if (uri.Scheme is not ("http" or "https" or "file" or "about" or "data" or "blob" or "javascript"))
            {
                // Intercept non-browser external protocols (mailto:, tel:, etc.) cleanly
                args.Cancel = true;
                ExternalProtocolRequested?.Invoke(this, args.Uri);
                return;
            }
        }

        var hostViewSourceTarget = _lastHostInitiatedUrl is { } initUrl &&
            initUrl.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase)
                ? initUrl["view-source:".Length..]
                : null;
        bool hostViewSourceStart = hostViewSourceTarget is not null &&
            (string.Equals(hostViewSourceTarget, args.Uri, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(hostViewSourceTarget.TrimEnd('/'), args.Uri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

        _lastHostInitiatedUrl = null;
        _isCurrentViewSource = hostViewSourceStart ||
                               args.Uri.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase);
        var displayUrl = _isCurrentViewSource && !args.Uri.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase)
            ? "view-source:" + args.Uri
            : args.Uri;
        _activeNavigationId = args.NavigationId;
        _lastNavStartedUtc = DateTimeOffset.UtcNow;
        CurrentSecurityInfo = new SiteSecuritySnapshot(
            "neutral",
            null, null, null, null, false, null);
        IsLoading = true;
        _isEditableFocused = false;
        BlockedRequestCount = 0;
        BlockedCountChanged?.Invoke(this, 0);
        HasUnsavedInput = false;
        UnsavedInputChanged?.Invoke(this, false);
        CurrentUrl = displayUrl;
        _pendingUrl = displayUrl;
        StateChanged?.Invoke(this);
    }

    private string EffectiveSourceUrl(CoreWebView2 sender)
    {
        var src = sender.Source;
        if (_isCurrentViewSource &&
            !string.IsNullOrWhiteSpace(src) &&
            !src.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase) &&
            (sender.DocumentTitle?.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase) == true ||
             (_pendingUrl?.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            return "view-source:" + src;
        }
        return src;
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        // Ignore completion events from navigations already superseded by a newer navigation
        if (_activeNavigationId != 0 && args.NavigationId != _activeNavigationId)
        {
            return;
        }

        IsLoading = false;
        CurrentUrl = EffectiveSourceUrl(sender);
        Title = string.IsNullOrWhiteSpace(sender.DocumentTitle) ? CurrentUrl : sender.DocumentTitle;

        if (args.IsSuccess)
        {
            var cosmeticCss = _isCurrentViewSource ? string.Empty : _blockerService.GetCosmeticHideCss(sender.Source);
            if (!string.IsNullOrEmpty(cosmeticCss))
            {
                try
                {
                    var escapedCss = System.Text.Json.JsonSerializer.Serialize(cosmeticCss);
                    await sender.ExecuteScriptAsync(
                        $"(() => {{ const s = document.getElementById('__mew_cosmetic') || document.createElement('style'); s.id='__mew_cosmetic'; s.textContent = {escapedCss}; (document.head || document.documentElement).appendChild(s); }})();");
                }
                catch
                {
                }
            }

            if (Math.Abs(ZoomFactor - 1.0) > 0.01)
            {
                try
                {
                    var zoomStr = ZoomFactor.ToString("0.##", CultureInfo.InvariantCulture);
                    await sender.ExecuteScriptAsync($"document.documentElement.style.zoom = '{zoomStr}';");
                }
                catch
                {
                    // Ignore script injection failures on restricted pages
                }
            }

            if (_pendingRestoreScrollY > 1)
            {
                var y = _pendingRestoreScrollY;
                _pendingRestoreScrollY = 0;
                try
                {
                    var yStr = y.ToString("0.##", CultureInfo.InvariantCulture);
                    await sender.ExecuteScriptAsync($"window.scrollTo(0, {yStr});");
                }
                catch
                {
                    // Ignore scroll restore errors
                }
            }
        }

        if (!args.IsSuccess &&
            args.HttpStatusCode == 0 &&
            (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled || CurrentSecurityInfo.HasCertificateError))
        {
            if (CurrentSecurityInfo.HasCertificateError)
            {
                var certCode = CurrentSecurityInfo.ErrorStatusText ?? args.WebErrorStatus.ToString();
                var certDetail =
                    $"The site's TLS security certificate could not be verified ({certCode}).\n" +
                    $"Subject: {CurrentSecurityInfo.Subject ?? "Unknown"} · Issuer: {CurrentSecurityInfo.Issuer ?? "Unknown"}";
                _logger.LogWarning("TLS certificate blocked for {Target}: {Status}",
                    LogSanitizer.SanitizeUrlForLog(CurrentUrl, _isPrivate), certCode);
                NavigationFailed?.Invoke(
                    this,
                    new ErrorPageInfo(
                        CurrentUrl,
                        certCode,
                        "Your connection is not private",
                        certDetail));
            }
            else
            {
                var errorText = FormatWebError(args.WebErrorStatus);
                _logger.LogWarning("Navigation failed for {Target}: {Status}", LogSanitizer.SanitizeUrlForLog(CurrentUrl, _isPrivate), args.WebErrorStatus);
                NavigationFailed?.Invoke(
                    this,
                    new ErrorPageInfo(
                        CurrentUrl,
                        args.WebErrorStatus.ToString(),
                        "Unable to reach this page",
                        errorText));
            }
        }

        StateChanged?.Invoke(this);
    }

    private void OnSourceChanged(CoreWebView2 sender, CoreWebView2SourceChangedEventArgs args)
    {
        CurrentUrl = EffectiveSourceUrl(sender);
        StateChanged?.Invoke(this);
    }

    private void OnHistoryChanged(CoreWebView2 sender, object args) => StateChanged?.Invoke(this);

    private void OnDocumentTitleChanged(CoreWebView2 sender, object args)
    {
        Title = string.IsNullOrWhiteSpace(sender.DocumentTitle) ? CurrentUrl : sender.DocumentTitle;
        StateChanged?.Invoke(this);
    }

    private async void OnFaviconChanged(CoreWebView2 sender, object args)
    {
        FaviconUri = sender.FaviconUri;
        if (string.IsNullOrWhiteSpace(FaviconUri))
        {
            FaviconImage = null;
            FaviconUpdated?.Invoke(this, null, null);
            return;
        }

        if (_faviconCache.TryGetCached(FaviconUri, out var cached))
        {
            FaviconImage = cached;
            FaviconUpdated?.Invoke(this, cached, FaviconUri);
            return;
        }

        try
        {
            using var stream = await sender.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            var img = await _faviconCache.DecodeAndCacheAsync(FaviconUri, stream, persistToDisk: !_isPrivate);
            if (!_disposed && img is not null)
            {
                FaviconImage = img;
                FaviconUpdated?.Invoke(this, img, FaviconUri);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not load favicon for {Target}", LogSanitizer.SanitizeUrlForLog(FaviconUri, _isPrivate));
        }
    }

    private void OnAudioStateChanged(CoreWebView2 sender, object args)
    {
        IsAudioPlaying = sender.IsDocumentPlayingAudio;
        IsMuted = sender.IsMuted;
        StateChanged?.Invoke(this);
    }

    private void OnFullScreenChanged(CoreWebView2 sender, object args)
        => FullScreenChanged?.Invoke(this, sender.ContainsFullScreenElement);

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        NewWindowRequested?.Invoke(this, args);
    }

    private void OnWindowCloseRequested(CoreWebView2 sender, object args)
    {
        WindowCloseRequested?.Invoke(this);
    }

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        _logger.LogError("WebView2 process failed: {Kind}, Reason: {Reason}", args.ProcessFailedKind, args.Reason);

        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
        {
            // Subframe crashes should not replace the top-level document
            return;
        }

        IsLoading = false;
        _hasCrashed = true;
        _isInitialized = false;
        DetachCoreHandlers();

        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _environmentService.InvalidateEnvironment();
        }

        ProcessCrashed?.Invoke(this, args.ProcessFailedKind);
        StateChanged?.Invoke(this);
    }

    private void OnDownloadStarting(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs args)
        => DownloadStarting?.Invoke(this, args);

    private void OnPermissionRequested(CoreWebView2 sender, CoreWebView2PermissionRequestedEventArgs args)
        => _privacyService.HandlePermissionRequested(sender, args, _dispatcherQueue, _xamlRootProvider, _isPrivate, _profileName);

    private void OnServerCertificateErrorDetected(CoreWebView2 sender, CoreWebView2ServerCertificateErrorDetectedEventArgs args)
    {
        var cert = args.ServerCertificate;
        DateTimeOffset? validTo = null;
        string? subject = cert?.Subject;
        string? issuer = cert?.Issuer;

        if (cert is not null)
        {
            if (cert.ValidTo > 0)
            {
                validTo = DateTimeOffset.FromUnixTimeSeconds((long)cert.ValidTo);
            }
            if (string.IsNullOrWhiteSpace(subject)) subject = cert.DisplayName;
        }

        var reqNorm = args.RequestUri?.TrimEnd('/');
        var curNorm = CurrentUrl?.TrimEnd('/');
        var pendNorm = _pendingUrl?.TrimEnd('/');
        bool isTopLevel = (!string.IsNullOrEmpty(curNorm) && string.Equals(reqNorm, curNorm, StringComparison.OrdinalIgnoreCase)) ||
                          (!string.IsNullOrEmpty(pendNorm) && string.Equals(reqNorm, pendNorm, StringComparison.OrdinalIgnoreCase));

        if (isTopLevel)
        {
            CurrentSecurityInfo = new SiteSecuritySnapshot(
                "insecure-broken",
                subject,
                issuer,
                validTo,
                null,
                true,
                args.ErrorStatus.ToString());
            StateChanged?.Invoke(this);
        }

        _privacyService.HandleCertificateErrorRequested(args, isTopLevel, _dispatcherQueue, _xamlRootProvider, _isPrivate, _profileName);
    }

    private void OnSecurityStateChanged(CoreWebView2 sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.ParameterObjectAsJson))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(args.ParameterObjectAsJson);
            var root = doc.RootElement;
            var secState = root.TryGetProperty("securityState", out var stEl)
                ? stEl.GetString() ?? "neutral"
                : "neutral";

            string? subject = CurrentSecurityInfo.Subject;
            string? issuer = CurrentSecurityInfo.Issuer;
            DateTimeOffset? validTo = CurrentSecurityInfo.ValidToUtc;
            string? mixedWarn = null;

            if (root.TryGetProperty("explanations", out var expEl) && expEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var exp in expEl.EnumerateArray())
                {
                    if (exp.TryGetProperty("mixedContentType", out var mcEl))
                    {
                        var mc = mcEl.GetString();
                        if (!string.IsNullOrWhiteSpace(mc) && !mc.Equals("none", StringComparison.OrdinalIgnoreCase))
                        {
                            mixedWarn = exp.TryGetProperty("summary", out var sumEl)
                                ? sumEl.GetString()
                                : $"Mixed content detected ({mc})";
                        }
                    }

                    if (exp.TryGetProperty("certificate", out var certArr) &&
                        certArr.ValueKind == JsonValueKind.Array &&
                        certArr.GetArrayLength() > 0)
                    {
                        var b64 = certArr[0].GetString();
                        if (!string.IsNullOrWhiteSpace(b64))
                        {
                            try
                            {
                                var rawBytes = Convert.FromBase64String(b64);
                                using var cert = X509CertificateLoader.LoadCertificate(rawBytes);
                                subject = cert.GetNameInfo(X509NameType.SimpleName, false);
                                issuer = cert.GetNameInfo(X509NameType.SimpleName, true);
                                validTo = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }

            if (CurrentSecurityInfo.HasCertificateError)
            {
                return;
            }

            // Do not let deprecated Security.securityStateChanged downgrade an already-verified HTTPS
            // visibleSecurityStateChanged ("secure" + valid certificate) to "neutral"/"unknown" unless mixed content was reported.
            string effectiveState = secState;
            if ((string.Equals(secState, "neutral", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(secState, "unknown", StringComparison.OrdinalIgnoreCase)) &&
                string.Equals(CurrentSecurityInfo.SecurityState, "secure", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(CurrentSecurityInfo.Issuer) &&
                string.IsNullOrWhiteSpace(mixedWarn))
            {
                effectiveState = CurrentSecurityInfo.SecurityState;
            }

            CurrentSecurityInfo = CurrentSecurityInfo with
            {
                SecurityState = effectiveState,
                Subject = subject,
                Issuer = issuer,
                ValidToUtc = validTo,
                MixedContentWarning = mixedWarn ?? CurrentSecurityInfo.MixedContentWarning
            };
            StateChanged?.Invoke(this);
        }
        catch
        {
        }
    }

    private void OnVisibleSecurityStateChanged(CoreWebView2 sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.ParameterObjectAsJson))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(args.ParameterObjectAsJson);
            if (!doc.RootElement.TryGetProperty("visibleSecurityState", out var vss))
            {
                return;
            }

            var secState = vss.TryGetProperty("securityState", out var stEl)
                ? stEl.GetString() ?? CurrentSecurityInfo.SecurityState
                : CurrentSecurityInfo.SecurityState;

            string? subject = CurrentSecurityInfo.Subject;
            string? issuer = CurrentSecurityInfo.Issuer;
            DateTimeOffset? validTo = CurrentSecurityInfo.ValidToUtc;
            string? mixedWarn = CurrentSecurityInfo.MixedContentWarning;

            if (vss.TryGetProperty("certificateSecurityState", out var css) && css.ValueKind == JsonValueKind.Object)
            {
                if (css.TryGetProperty("subjectName", out var subEl) && !string.IsNullOrWhiteSpace(subEl.GetString()))
                {
                    subject = subEl.GetString();
                }

                var rawIssuer = css.TryGetProperty("issuer", out var issEl) ? issEl.GetString() : null;
                var protocol = css.TryGetProperty("protocol", out var protoEl) ? protoEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(rawIssuer))
                {
                    issuer = string.IsNullOrWhiteSpace(protocol) ? rawIssuer : $"{rawIssuer} ({protocol})";
                }

                if (css.TryGetProperty("validTo", out var vtEl) && vtEl.TryGetDouble(out double validToEpoch) && validToEpoch > 0)
                {
                    validTo = DateTimeOffset.FromUnixTimeSeconds((long)validToEpoch);
                }
            }

            if (vss.TryGetProperty("securityStateIssueIds", out var issuesEl) && issuesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var iss in issuesEl.EnumerateArray())
                {
                    var id = iss.GetString() ?? string.Empty;
                    if (id.Contains("mixed-content", StringComparison.OrdinalIgnoreCase))
                    {
                        mixedWarn = "Mixed HTTP subresource content detected on HTTPS page";
                    }
                }
            }

            if (CurrentSecurityInfo.HasCertificateError && !string.Equals(secState, "secure", StringComparison.OrdinalIgnoreCase))
            {
                secState = "insecure-broken";
            }

            CurrentSecurityInfo = CurrentSecurityInfo with
            {
                SecurityState = secState,
                Subject = subject,
                Issuer = issuer,
                ValidToUtc = validTo,
                MixedContentWarning = mixedWarn
            };
            StateChanged?.Invoke(this);
        }
        catch
        {
        }
    }

    private void OnFindMatchesChanged(CoreWebView2Find sender, object args)
    {
        FindMatchCountChanged?.Invoke(this, sender.ActiveMatchIndex, sender.MatchCount);
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var msg = args.TryGetWebMessageAsString();
            if (SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage(msg, _keyBridgeNonce, out int vk, out var mods, out bool frameEditable))
            {
                _isEditableFocused = frameEditable;
                if (vk == (int)VirtualKey.Escape)
                {
                    if (_shouldInterceptEscapeProvider())
                    {
                        ShellShortcutPressed?.Invoke(this, VirtualKey.Escape, mods);
                    }
                    return;
                }
                if (ShortcutRegistry.ShouldInterceptInWebView(
                        vk,
                        mods,
                        frameEditable,
                        _paletteShortcutProvider(),
                        _customShortcutsProvider()))
                {
                    ShellShortcutPressed?.Invoke(this, (VirtualKey)vk, mods);
                }
                return;
            }

            if (!SecurityNavigationPolicy.IsAllowedTopLevelWebMessage(sender.Source, args.Source, msg))
            {
                return;
            }

            if (msg == "mew:dirty:1")
            {
                HasUnsavedInput = true;
                UnsavedInputChanged?.Invoke(this, true);
            }
            else if (msg == "mew:dirty:0")
            {
                HasUnsavedInput = false;
                UnsavedInputChanged?.Invoke(this, false);
            }
            else if (msg == "mew:edit:1")
            {
                _isEditableFocused = true;
            }
            else if (msg == "mew:edit:0")
            {
                _isEditableFocused = false;
            }
            else if (msg == "mew:gesture:reload")
            {
                if (_touchpadGesturesEnabledProvider())
                {
                    GestureTriggered?.Invoke(this, BrowserShortcutCommand.Reload);
                }
            }
            else if (msg == "mew:gesture:back")
            {
                if (_touchpadGesturesEnabledProvider() && CanGoBack &&
                    (DateTimeOffset.UtcNow - _lastNavStartedUtc).TotalMilliseconds >= 650)
                {
                    GestureTriggered?.Invoke(this, BrowserShortcutCommand.GoBack);
                }
            }
            else if (msg == "mew:gesture:forward")
            {
                if (_touchpadGesturesEnabledProvider() && CanGoForward &&
                    (DateTimeOffset.UtcNow - _lastNavStartedUtc).TotalMilliseconds >= 650)
                {
                    GestureTriggered?.Invoke(this, BrowserShortcutCommand.GoForward);
                }
            }
        }
        catch
        {
            // Ignore non-string messages from page scripts
        }
    }

    private static string SanitizeProfileName(string raw)
    {
        var chars = new char[Math.Min(raw.Length, 48)];
        int count = 0;
        foreach (var c in raw)
        {
            if (count >= chars.Length) break;
            chars[count++] = char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_';
        }
        return count == 0 ? "Default" : new string(chars, 0, count);
    }

    private static string FormatWebError(CoreWebView2WebErrorStatus status) => status switch
    {
        CoreWebView2WebErrorStatus.HostNameNotResolved => "The server address could not be resolved. Check the URL or your network connection.",
        CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset => "The connection to the server was interrupted.",
        CoreWebView2WebErrorStatus.CannotConnect => "Could not establish a connection to the destination server.",
        CoreWebView2WebErrorStatus.Timeout => "The server took too long to respond.",
        CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or
        CoreWebView2WebErrorStatus.CertificateExpired or
        CoreWebView2WebErrorStatus.CertificateIsInvalid or
        CoreWebView2WebErrorStatus.CertificateRevoked => "The site's TLS security certificate could not be verified.",
        CoreWebView2WebErrorStatus.Disconnected => "Your device appears to be offline.",
        _ => $"Network error ({status})."
    };

    private void DetachCoreHandlers()
    {
        _blockerAttachment?.Dispose();
        _blockerAttachment = null;

        if (_securityEventReceiver is not null)
        {
            try { _securityEventReceiver.DevToolsProtocolEventReceived -= OnSecurityStateChanged; } catch { }
            _securityEventReceiver = null;
        }
        if (_visibleSecurityEventReceiver is not null)
        {
            try { _visibleSecurityEventReceiver.DevToolsProtocolEventReceived -= OnVisibleSecurityStateChanged; } catch { }
            _visibleSecurityEventReceiver = null;
        }

        if (_webView?.CoreWebView2 is { } core)
        {
            core.NavigationStarting -= OnNavigationStarting;
            core.NavigationCompleted -= OnNavigationCompleted;
            core.SourceChanged -= OnSourceChanged;
            core.HistoryChanged -= OnHistoryChanged;
            core.DocumentTitleChanged -= OnDocumentTitleChanged;
            core.FaviconChanged -= OnFaviconChanged;
            core.IsDocumentPlayingAudioChanged -= OnAudioStateChanged;
            core.IsMutedChanged -= OnAudioStateChanged;
            core.ContainsFullScreenElementChanged -= OnFullScreenChanged;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.WindowCloseRequested -= OnWindowCloseRequested;
            core.ProcessFailed -= OnProcessFailed;
            core.WebMessageReceived -= OnWebMessageReceived;
            core.DownloadStarting -= OnDownloadStarting;
            core.PermissionRequested -= OnPermissionRequested;
            core.ServerCertificateErrorDetected -= OnServerCertificateErrorDetected;
            core.Find.MatchCountChanged -= OnFindMatchesChanged;
            core.Find.ActiveMatchIndexChanged -= OnFindMatchesChanged;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachCoreHandlers();

        if (_webView is not null)
        {
            _webView.PreviewKeyDown -= OnWebViewPreviewKeyDown;
            if (_webViewKeyDownHandler is not null)
            {
                _webView.RemoveHandler(UIElement.KeyDownEvent, _webViewKeyDownHandler);
            }
            try { _webView.Close(); } catch { }
            _webView = null;
        }

        if (_initLock.Wait(0))
        {
            _initLock.Dispose();
        }
    }
}
