using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Browser.AdBlocking;
using Browser.BrowserEngine;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Downloads;
using Browser.Privacy;
using Browser.Services;
using Browser.UI;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Browser.Views;

public sealed partial class PopupBrowserWindow : Window
{
    private readonly WebView2TabHost _host;
    private readonly PrivacyService _privacyService;
    private readonly BrowserSettings _settings;
    private readonly DownloadManagerService _downloadManager;
    private readonly Action<string>? _openInMainTabCallback;
    private readonly Func<string, Task>? _externalProtocolCallback;
    private readonly ILogger<PopupBrowserWindow> _logger;
    private readonly WindowPlacementHelper _placementHelper;
    private readonly bool _isPrivate;
    private readonly Guid _popupId = Guid.NewGuid();
    private readonly System.Threading.SemaphoreSlim _dialogGate = new(1, 1);
    private bool _hasCompletedDocumentNavigation;
    private int _activeDownloadCount;
    private bool _closeRequestedDuringDownload;
    private bool _closed;

    public CoreWebView2? Core => _host.Core;

    public PopupBrowserWindow(
        IWebView2EnvironmentService environmentService,
        FaviconCacheService faviconCache,
        WebResourceBlockerService blockerService,
        PrivacyService privacyService,
        DownloadManagerService downloadManager,
        BrowserSettings settings,
        ILoggerFactory loggerFactory,
        bool isPrivate,
        string profileName,
        AppThemeMode theme,
        CoreWebView2WindowFeatures? features,
        Action<string>? openInMainTabCallback,
        Func<string, Task>? externalProtocolCallback,
        Action<WebView2TabHost, CoreWebView2NewWindowRequestedEventArgs>? nestedNewWindowCallback)
    {
        _privacyService = privacyService;
        _settings = settings;
        _downloadManager = downloadManager;
        _openInMainTabCallback = openInMainTabCallback;
        _externalProtocolCallback = externalProtocolCallback;
        _isPrivate = isPrivate;
        _logger = loggerFactory.CreateLogger<PopupBrowserWindow>();

        InitializeComponent();
        _placementHelper = new WindowPlacementHelper(this);

        PrivateBadge.Visibility = isPrivate ? Visibility.Visible : Visibility.Collapsed;
        ApplyTheme(theme);
        ConfigureChromeAndBounds(features);

        WebView2TabHost? createdHost = null;
        createdHost = new WebView2TabHost(
            _popupId,
            environmentService,
            faviconCache,
            blockerService,
            privacyService,
            DispatcherQueue,
            () => Content?.XamlRoot,
            loggerFactory.CreateLogger<WebView2TabHost>(),
            isPrivate,
            profileName,
            () => settings.CommandPaletteShortcut,
            () => settings.CustomShortcuts,
            () => createdHost?.IsLoading == true,
            ShowPopupModalDialogQueuedAsync);
        _host = createdHost;

        _host.StateChanged += h => DispatcherQueue.TryEnqueue(() =>
        {
            if (!h.IsLoading &&
                !string.IsNullOrWhiteSpace(h.CurrentUrl) &&
                !h.CurrentUrl.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase))
            {
                _hasCompletedDocumentNavigation = true;
            }
            UpdateFromHost(h);
        });
        _host.WindowCloseRequested += _ => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            if (_activeDownloadCount > 0)
            {
                _closeRequestedDuringDownload = true;
                try { AppWindow?.Hide(); } catch { }
                return;
            }
            Close();
        });
        _host.DownloadStarting += (_, dlArgs) =>
        {
            var op = dlArgs.DownloadOperation;
            _downloadManager.HandleDownloadStarting(
                dlArgs,
                DispatcherQueue,
                _isPrivate,
                () => WinRT.Interop.WindowNative.GetWindowHandle(this));

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed) return;
                bool shouldTrack = !_hasCompletedDocumentNavigation || op is { State: CoreWebView2DownloadState.InProgress };
                if (!shouldTrack) return;

                _activeDownloadCount++;
                if (!_hasCompletedDocumentNavigation)
                {
                    _closeRequestedDuringDownload = true;
                    try { AppWindow?.Hide(); } catch { }
                }

                void FinishPopupDownload()
                {
                    _activeDownloadCount = Math.Max(0, _activeDownloadCount - 1);
                    if (_activeDownloadCount == 0 && (_closeRequestedDuringDownload || !_hasCompletedDocumentNavigation))
                    {
                        DispatcherQueue.TryEnqueue(async () =>
                        {
                            await Task.Delay(150);
                            if (!_closed)
                            {
                                Close();
                            }
                        });
                    }
                }

                if (op is null || op.State != CoreWebView2DownloadState.InProgress)
                {
                    FinishPopupDownload();
                }
                else
                {
                    void OnPopupDlStateChanged(CoreWebView2DownloadOperation senderOp, object _)
                    {
                        if (senderOp.State != CoreWebView2DownloadState.InProgress)
                        {
                            try { senderOp.StateChanged -= OnPopupDlStateChanged; } catch { }
                            DispatcherQueue.TryEnqueue(FinishPopupDownload);
                        }
                    }
                    op.StateChanged += OnPopupDlStateChanged;
                }
            });
        };
        _host.ExternalProtocolRequested += (_, extUri) => DispatcherQueue.TryEnqueue(async () =>
        {
            if (_externalProtocolCallback is not null)
            {
                await _externalProtocolCallback(extUri);
            }
        });
        _host.NewWindowRequested += (senderHost, nestedArgs) =>
        {
            nestedNewWindowCallback?.Invoke(senderHost, nestedArgs);
        };
        _host.ShellShortcutPressed += (_, k, mods) => DispatcherQueue.TryEnqueue(() => HandleShortcut(k, mods));

        var control = _host.EnsureControlCreated();
        control.Visibility = Visibility.Visible;
        ContentHost.Children.Add(control);

        HeaderGrid.SizeChanged += (_, _) => UpdateTitleBarPassthroughRegions();
        RootGrid.Loaded += (_, _) => UpdateTitleBarPassthroughRegions();
        Closed += OnPopupClosed;
    }

    private void UpdateTitleBarPassthroughRegions()
    {
        if (_closed || AppWindow is null || Content?.XamlRoot is null) return;
        try
        {
            var scale = Content.XamlRoot.RasterizationScale;
            var rects = new List<RectInt32>();
            void Add(FrameworkElement el)
            {
                if (el.Visibility != Visibility.Visible || el.ActualWidth <= 0 || el.ActualHeight <= 0) return;
                var pt = el.TransformToVisual(RootGrid).TransformPoint(new Point(0, 0));
                rects.Add(new RectInt32(
                    (int)Math.Floor(pt.X * scale),
                    (int)Math.Floor(pt.Y * scale),
                    (int)Math.Ceiling(el.ActualWidth * scale),
                    (int)Math.Ceiling(el.ActualHeight * scale)));
            }
            Add(BackBtn);
            Add(ForwardBtn);
            Add(ReloadBtn);
            Add(OpenInTabBtn);
            InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch
        {
        }
    }

    private async Task<ContentDialogResult> ShowPopupModalDialogQueuedAsync(ContentDialog dialog)
    {
        if (_closed || Content?.XamlRoot is null) return ContentDialogResult.None;
        await _dialogGate.WaitAsync();
        try
        {
            if (_closed || Content?.XamlRoot is null) return ContentDialogResult.None;
            dialog.XamlRoot = Content.XamlRoot;
            dialog.RequestedTheme = RootGrid.RequestedTheme;
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    public async Task<CoreWebView2?> PrepareNewWindowCoreAsync()
    {
        Activate();
        await _host.EnsureInitializedAsync();
        return _host.Core;
    }

    private void ConfigureChromeAndBounds(CoreWebView2WindowFeatures? features)
    {
        if (AppWindow is { } appWin)
        {
            appWin.Title = _isPrivate ? "Mew — Private Popup" : "Mew";

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                appWin.TitleBar.ExtendsContentIntoTitleBar = true;
                appWin.TitleBar.ButtonBackgroundColor = Colors.Transparent;
                appWin.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            }
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(DragRegion);

            var scale = _placementHelper.CurrentScale;
            var wa = _placementHelper.GetPrimaryOrWindowWorkArea();

            int logicalW = features is { HasSize: true } && features.Width > 0
                ? (int)features.Width
                : 540;
            int logicalH = features is { HasSize: true } && features.Height > 0
                ? (int)features.Height
                : 680;

            int physW = Math.Clamp((int)Math.Round(logicalW * scale), 380, Math.Max(420, wa.Width));
            int physH = Math.Clamp((int)Math.Round((logicalH + 40) * scale), 420, Math.Max(440, wa.Height));

            int x = features is { HasPosition: true }
                ? (int)Math.Round(features.Left * scale)
                : wa.X + (wa.Width - physW) / 2;
            int y = features is { HasPosition: true }
                ? (int)Math.Round(features.Top * scale)
                : wa.Y + (wa.Height - physH) / 2;

            var bounds = WindowPlacementHelper.ClampPopupBoundsToDisplay(x, y, physW, physH);
            appWin.MoveAndResize(bounds);
        }
    }

    public void ApplyExternalSettingsUpdate()
    {
        if (_closed) return;
        ApplyTheme(_settings.Theme);
        if (_host.Core is { } core)
        {
            _privacyService.ApplyProfileAndSecuritySettings(core, _isPrivate);
        }
    }

    private void ApplyTheme(AppThemeMode mode)
    {
        var (_, isLight, _) = ThemePaletteManager.ApplyTheme(mode, RootGrid, AppWindow);
        _host?.SetThemeBackground(isLight);
    }

    private void UpdateFromHost(WebView2TabHost h)
    {
        if (_closed) return;

        BackBtn.IsEnabled = h.CanGoBack;
        ForwardBtn.IsEnabled = h.CanGoForward;
        ReloadIcon.Glyph = h.IsLoading ? "\uE711" : "\uE72C";
        LoadingBar.Visibility = h.IsLoading ? Visibility.Visible : Visibility.Collapsed;

        var title = string.IsNullOrWhiteSpace(h.Title) ? "Mew" : h.Title;
        if (AppWindow is { } appWin)
        {
            appWin.Title = _isPrivate ? $"{title} — Mew (Private)" : $"{title} — Mew";
        }

        if (Uri.TryCreate(h.CurrentUrl, UriKind.Absolute, out var uri))
        {
            bool isHttps = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
            SecurityIcon.Glyph = isHttps ? "\uE72E" : "\uE7BA";
            OriginText.Text = string.IsNullOrEmpty(uri.Authority) ? h.CurrentUrl : uri.Authority;
        }
        else
        {
            SecurityIcon.Glyph = "\uE774";
            OriginText.Text = string.IsNullOrWhiteSpace(h.CurrentUrl) ? "Loading..." : h.CurrentUrl;
        }
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_host.CanGoBack) _host.GoBack();
    }

    private void ForwardBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_host.CanGoForward) _host.GoForward();
    }

    private void ReloadBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_host.IsLoading) _host.Stop();
        else _host.Reload();
    }

    private void OpenInTabBtn_Click(object sender, RoutedEventArgs e)
    {
        var url = _host.CurrentUrl;
        if (!string.IsNullOrWhiteSpace(url))
        {
            _openInMainTabCallback?.Invoke(url);
        }
        Close();
    }

    private void RootGrid_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        var alt = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);

        var mods = ShortcutModifiers.None;
        if (ctrl) mods |= ShortcutModifiers.Control;
        if (shift) mods |= ShortcutModifiers.Shift;
        if (alt) mods |= ShortcutModifiers.Alt;

        if (HandleShortcut(e.Key, mods))
        {
            e.Handled = true;
        }
    }

    private bool HandleShortcut(VirtualKey key, ShortcutModifiers mods)
    {
        if (key == VirtualKey.Escape && _host.IsLoading)
        {
            _host.Stop();
            return true;
        }

        var cmd = ShortcutRegistry.Resolve(
            (int)key,
            mods,
            ShortcutFocusContext.WebPage,
            _settings.CommandPaletteShortcut,
            _settings.CustomShortcuts);

        switch (cmd)
        {
            case BrowserShortcutCommand.CloseTab:
            case BrowserShortcutCommand.CloseWindow:
                Close();
                return true;
            case BrowserShortcutCommand.Reload:
                _host.Reload();
                return true;
            case BrowserShortcutCommand.HardReload:
                _ = _host.HardReloadAsync();
                return true;
            case BrowserShortcutCommand.GoBack:
                if (_host.CanGoBack) _host.GoBack();
                return true;
            case BrowserShortcutCommand.GoForward:
                if (_host.CanGoForward) _host.GoForward();
                return true;
            case BrowserShortcutCommand.OpenDevTools:
                _host.OpenDevTools();
                return true;
            case BrowserShortcutCommand.Print:
                _host.Print();
                return true;
            case BrowserShortcutCommand.SavePage:
                _ = _host.SavePageAsync();
                return true;
            case BrowserShortcutCommand.ZoomIn:
                _ = _host.SetZoomFactorAsync(Math.Min(2.5, _host.ZoomFactor + 0.1));
                return true;
            case BrowserShortcutCommand.ZoomOut:
                _ = _host.SetZoomFactorAsync(Math.Max(0.5, _host.ZoomFactor - 0.1));
                return true;
            case BrowserShortcutCommand.ResetZoom:
                _ = _host.SetZoomFactorAsync(1.0);
                return true;
            default:
                return false;
        }
    }

    private void OnPopupClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        _placementHelper.Dispose();
        _host.Dispose();
    }
}
