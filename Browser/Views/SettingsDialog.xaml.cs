using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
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
    private readonly Func<string, string?>? _backupDbCallback;
    private readonly Action? _gracefulShutdownCallback;
    private readonly string _updatesBaseDirectory;
    private string? _latestReleaseUrl;
    private UpdateCheckResult? _latestUpdate;
    private UpdateDownloadVerificationResult? _verifiedDownload;
    private CancellationTokenSource? _downloadCts;

    public SettingsDialog(
        BrowserSettings settings,
        Func<string, string?>? backupDbCallback = null,
        Action? gracefulShutdownCallback = null,
        string? updatesBaseDirectory = null)
    {
        _settings = settings;
        _backupDbCallback = backupDbCallback;
        _gracefulShutdownCallback = gracefulShutdownCallback;
        _updatesBaseDirectory = string.IsNullOrWhiteSpace(updatesBaseDirectory)
            ? new AppPaths().UpdatesDirectory
            : updatesBaseDirectory;
        InitializeComponent();
        LoadValues();
        PrimaryButtonClick += OnSaveClicked;
        Closed += (_, _) => _downloadCts?.Cancel();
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
        UpdateResultText.Text = $"Version {AppUpdateChecker.CurrentAppVersion} · {UpdateManifestParser.DetectInstalledFlavor()} ({UpdateManifestParser.GetCurrentArchitectureTag()})";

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
        DownloadVerifyUpdateBtn.Visibility = Visibility.Collapsed;
        UpdateConsentPanel.Visibility = Visibility.Collapsed;
        UpdateResultText.Text = "Checking GitHub Releases...";
        var res = await AppUpdateChecker.CheckForUpdatesAsync();
        if (!IsLoaded) return;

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
                if (p.TotalBytes > 0)
                {
                    UpdateProgressBar.Value = Math.Clamp(p.ReceivedBytes * 100.0 / p.TotalBytes, 0, 100);
                    UpdateResultText.Text = $"Downloading {asset.Name}: {p.ReceivedBytes / (1024.0 * 1024.0):F1} / {p.TotalBytes / (1024.0 * 1024.0):F1} MB";
                }
            });
        });

        var verifyRes = await AppUpdateChecker.DownloadAndVerifyUpdateAsync(
            asset,
            updatesDir,
            requireAuthenticodeSignature: true,
            progress: progress,
            cancellationToken: ct);

        if (!IsLoaded) return;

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
    {
        _downloadCts?.Cancel();
    }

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
            // 1. Back up and verify SQLite profile before final pre-launch verification and execution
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
            else
            {
                UpdateResultText.Text = "Revalidating installer signature and integrity...";
            }

            // 2. Revalidate SHA-256 & pinned Authenticode and launch while holding FileShare.Read lock
            var preLaunchCheck = await AppUpdateChecker.RevalidateAndLaunchStagedInstallerAsync(
                asset,
                installerPath,
                path => Process.Start(new ProcessStartInfo(path, "/CLOSEAPPLICATIONS")
                {
                    UseShellExecute = true
                }),
                requireAuthenticodeSignature: true);
            if (!IsLoaded) return;

            if (!preLaunchCheck.Succeeded || string.IsNullOrWhiteSpace(preLaunchCheck.VerifiedInstallerPath))
            {
                _verifiedDownload = null;
                UpdateConsentPanel.Visibility = Visibility.Collapsed;
                UpdateResultText.Text = preLaunchCheck.StatusMessage;
                return;
            }

            _gracefulShutdownCallback?.Invoke();
            Hide();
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
