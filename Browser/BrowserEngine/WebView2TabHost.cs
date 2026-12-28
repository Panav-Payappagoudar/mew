using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Browser.AdBlocking;
using Browser.Core.Navigation;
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

public sealed class WebView2TabHost : IDisposable
{
    private readonly IWebView2EnvironmentService _environmentService;
    private readonly FaviconCacheService _faviconCache;
    private readonly WebResourceBlockerService _blockerService;
    private readonly PrivacyService _privacyService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly Func<XamlRoot?> _xamlRootProvider;
    private readonly Func<string> _paletteShortcutProvider;
    private readonly ILogger<WebView2TabHost> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    private WebView2? _webView;
    private IDisposable? _blockerAttachment;
    private bool _isInitialized;
    private bool _disposed;
    private bool _isEditableFocused;
    private string? _pendingUrl;
    private bool _isPrivate;
    private string _profileName = "Default";
    private double _pendingRestoreScrollY;
    private ulong _activeNavigationId;

    public Guid TabId { get; }
    public WebView2? Control => _webView;
    public CoreWebView2? Core => _webView?.CoreWebView2;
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
    public bool CanGoBack => _webView?.CanGoBack ?? false;
    public bool CanGoForward => _webView?.CanGoForward ?? false;

    public event Action<WebView2TabHost>? StateChanged;
    public event Action<WebView2TabHost, ImageSource?, string?>? FaviconUpdated;
    public event Action<WebView2TabHost, ErrorPageInfo>? NavigationFailed;
    public event Action<WebView2TabHost, string>? NewWindowRequested;
    public event Action<WebView2TabHost, bool>? FullScreenChanged;
    public event Action<WebView2TabHost, CoreWebView2ProcessFailedKind>? ProcessCrashed;
    public event Action<WebView2TabHost, bool>? UnsavedInputChanged;
    public event Action<WebView2TabHost, CoreWebView2DownloadStartingEventArgs>? DownloadStarting;
    public event Action<WebView2TabHost, string>? ExternalProtocolRequested;
    public event Action<WebView2TabHost, int, int>? FindMatchCountChanged;
    public event Action<WebView2TabHost, int>? BlockedCountChanged;
    public event Action<WebView2TabHost, VirtualKey, ShortcutModifiers>? ShellShortcutPressed;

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
        Func<string>? paletteShortcutProvider = null)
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
    }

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

    private void OnWebViewPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        var modifiers = ShortcutModifiers.None;
        if (ctrl) modifiers |= ShortcutModifiers.Control;
        if (shift) modifiers |= ShortcutModifiers.Shift;
        if (alt) modifiers |= ShortcutModifiers.Alt;

        if (ShortcutRegistry.ShouldInterceptInWebView(
                (int)e.Key,
                modifiers,
                _isEditableFocused,
                _paletteShortcutProvider()))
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
            core.ProcessFailed += OnProcessFailed;
            core.WebMessageReceived += OnWebMessageReceived;
            core.DownloadStarting += OnDownloadStarting;
            core.PermissionRequested += OnPermissionRequested;
            core.Find.MatchCountChanged += OnFindMatchesChanged;
            core.Find.ActiveMatchIndexChanged += OnFindMatchesChanged;

            _privacyService.ApplyProfileAndSecuritySettings(core, _isPrivate);
            _blockerAttachment = _blockerService.AttachToWebView(
                core,
                () => CurrentUrl,
                _ =>
                {
                    BlockedRequestCount++;
                    BlockedCountChanged?.Invoke(this, BlockedRequestCount);
                });

            // Lightweight form-input + editable-focus tracking (zero polling) so background suspension protects unsaved input
            // and web editors receive formatting shortcuts like Ctrl+B
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                """
                (() => {
                    if (window.__mewDirtyHooked) return;
                    window.__mewDirtyHooked = true;
                    let dirtySent = false;
                    let editSent = false;
                    const isEditable = (el) => !!el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' || el.tagName === 'SELECT' || el.isContentEditable);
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
        }
    }

    public async Task NavigateAsync(string url, double restoreScrollY = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) || _disposed)
        {
            return;
        }

        _pendingRestoreScrollY = restoreScrollY;
        HasUnsavedInput = false;
        _pendingUrl = url;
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
        if (_webView?.CoreWebView2 is not null)
        {
            if (_webView.CoreWebView2.IsSuspended)
            {
                _webView.CoreWebView2.Resume();
            }

            _webView.CoreWebView2.Reload();
        }
        else if (!string.IsNullOrWhiteSpace(_pendingUrl))
        {
            _ = NavigateAsync(_pendingUrl);
        }
    }

    public async Task HardReloadAsync()
    {
        if (_webView?.CoreWebView2 is { } core)
        {
            if (core.IsSuspended)
            {
                core.Resume();
            }

            try
            {
                await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Hard reload CDP call fell back to standard Reload");
            }
            core.Reload();
        }
        else if (!string.IsNullOrWhiteSpace(_pendingUrl))
        {
            await NavigateAsync(_pendingUrl);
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
            // Prevent remote http/https documents from navigating into local filesystem paths
            bool isRemoteOrigin = !string.IsNullOrEmpty(CurrentUrl) &&
                                  (CurrentUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                   CurrentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
            if (isRemoteOrigin && uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase) && args.IsRedirected)
            {
                args.Cancel = true;
                return;
            }

            // Intercept non-browser external protocols (mailto:, tel:, etc.) cleanly
            if (uri.Scheme is not ("http" or "https" or "file" or "about" or "data" or "blob" or "javascript"))
            {
                args.Cancel = true;
                ExternalProtocolRequested?.Invoke(this, args.Uri);
                return;
            }
        }

        _activeNavigationId = args.NavigationId;
        IsLoading = true;
        _isEditableFocused = false;
        BlockedRequestCount = 0;
        BlockedCountChanged?.Invoke(this, 0);
        HasUnsavedInput = false;
        UnsavedInputChanged?.Invoke(this, false);
        CurrentUrl = args.Uri;
        _pendingUrl = args.Uri;
        StateChanged?.Invoke(this);
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        // Ignore completion events from navigations already superseded by a newer navigation
        if (_activeNavigationId != 0 && args.NavigationId != _activeNavigationId)
        {
            return;
        }

        IsLoading = false;
        CurrentUrl = sender.Source;
        Title = string.IsNullOrWhiteSpace(sender.DocumentTitle) ? CurrentUrl : sender.DocumentTitle;

        if (args.IsSuccess)
        {
            var cosmeticCss = _blockerService.GetCosmeticHideCss(sender.Source);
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
            args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled &&
            args.HttpStatusCode == 0)
        {
            var errorText = FormatWebError(args.WebErrorStatus);
            _logger.LogWarning("Navigation failed for {Url}: {Status}", CurrentUrl, args.WebErrorStatus);
            NavigationFailed?.Invoke(
                this,
                new ErrorPageInfo(
                    CurrentUrl,
                    args.WebErrorStatus.ToString(),
                    "Unable to reach this page",
                    errorText));
        }

        StateChanged?.Invoke(this);
    }

    private void OnSourceChanged(CoreWebView2 sender, CoreWebView2SourceChangedEventArgs args)
    {
        CurrentUrl = sender.Source;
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
            _logger.LogDebug(ex, "Could not load favicon for {Uri}", FaviconUri);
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
        if (!string.IsNullOrWhiteSpace(args.Uri))
        {
            args.Handled = true;
            NewWindowRequested?.Invoke(this, args.Uri);
        }
    }

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        _logger.LogError("WebView2 process failed: {Kind}, Reason: {Reason}", args.ProcessFailedKind, args.Reason);
        IsLoading = false;

        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _isInitialized = false;
            _blockerAttachment?.Dispose();
            _blockerAttachment = null;
            _environmentService.InvalidateEnvironment();
        }

        ProcessCrashed?.Invoke(this, args.ProcessFailedKind);
        StateChanged?.Invoke(this);
    }

    private void OnDownloadStarting(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs args)
        => DownloadStarting?.Invoke(this, args);

    private void OnPermissionRequested(CoreWebView2 sender, CoreWebView2PermissionRequestedEventArgs args)
        => _privacyService.HandlePermissionRequested(sender, args, _dispatcherQueue, _xamlRootProvider, _isPrivate);

    private void OnFindMatchesChanged(CoreWebView2Find sender, object args)
    {
        FindMatchCountChanged?.Invoke(this, sender.ActiveMatchIndex, sender.MatchCount);
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sender.Source) ||
                (!sender.Source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                 !sender.Source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            var msg = args.TryGetWebMessageAsString();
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _blockerAttachment?.Dispose();
        _blockerAttachment = null;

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
            core.ProcessFailed -= OnProcessFailed;
            core.WebMessageReceived -= OnWebMessageReceived;
            core.DownloadStarting -= OnDownloadStarting;
            core.PermissionRequested -= OnPermissionRequested;
            core.Find.MatchCountChanged -= OnFindMatchesChanged;
            core.Find.ActiveMatchIndexChanged -= OnFindMatchesChanged;
        }

        if (_webView is not null)
        {
            _webView.PreviewKeyDown -= OnWebViewPreviewKeyDown;
        }
        _webView?.Close();
        _webView = null;
        if (_initLock.Wait(0))
        {
            _initLock.Dispose();
        }
    }
}
