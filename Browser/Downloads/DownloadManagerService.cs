using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Browser.Core.Core;
using Browser.Core.Storage;
using Browser.Core.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;

namespace Browser.Downloads;

public sealed partial class DownloadItemViewModel : ObservableObject
{
    private long _lastSpeedSampleMs;
    private long _lastSpeedSampleBytes;
    private double _smoothedBytesPerSec;

    public Guid Id { get; }
    public string Url { get; }
    public string FileName { get; }
    public string FilePath { get; }
    public DateTimeOffset StartedUtc { get; }
    public bool IsPrivate { get; }

    [ObservableProperty]
    public partial long TotalBytes { get; set; }

    [ObservableProperty]
    public partial long ReceivedBytes { get; set; }

    [ObservableProperty]
    public partial string State { get; set; } = "InProgress";

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Starting...";

    [ObservableProperty]
    public partial double ProgressPercent { get; set; }

    [ObservableProperty]
    public partial bool IsInProgress { get; set; } = true;

    [ObservableProperty]
    public partial bool IsCompleted { get; set; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial bool CanPause { get; set; }

    [ObservableProperty]
    public partial bool CanResume { get; set; }

    [ObservableProperty]
    public partial bool CanCancel { get; set; }

    [ObservableProperty]
    public partial bool CanRetry { get; set; }

    public Visibility PauseVisibility => CanPause ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ResumeVisibility => CanResume ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CancelVisibility => CanCancel ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RetryVisibility => CanRetry ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OpenVisibility => IsCompleted ? Visibility.Visible : Visibility.Collapsed;

    public CoreWebView2DownloadOperation? Operation { get; set; }

    public DownloadItemViewModel(
        Guid id,
        string url,
        string fileName,
        string filePath,
        long totalBytes,
        long receivedBytes,
        string state,
        DateTimeOffset startedUtc,
        bool isPrivate = false)
    {
        Id = id;
        Url = url;
        FileName = fileName;
        FilePath = filePath;
        TotalBytes = totalBytes;
        ReceivedBytes = receivedBytes;
        State = state;
        StartedUtc = startedUtc;
        IsPrivate = isPrivate;
        _lastSpeedSampleMs = Environment.TickCount64;
        _lastSpeedSampleBytes = receivedBytes;
        RefreshLabels();
    }

    public void UpdateSpeedSample(long receivedBytes)
    {
        long now = Environment.TickCount64;
        long dtMs = now - _lastSpeedSampleMs;
        if (dtMs >= 250)
        {
            long deltaBytes = Math.Max(0, receivedBytes - _lastSpeedSampleBytes);
            double instantRate = deltaBytes * 1000.0 / dtMs;
            _smoothedBytesPerSec = _smoothedBytesPerSec <= 0
                ? instantRate
                : _smoothedBytesPerSec * 0.6 + instantRate * 0.4;
            _lastSpeedSampleMs = now;
            _lastSpeedSampleBytes = receivedBytes;
        }
    }

    public void RefreshLabels()
    {
        IsInProgress = State == "InProgress";
        IsPaused = State == "Paused";
        IsCompleted = State == "Completed";
        CanPause = IsInProgress && Operation is not null;
        CanResume = State is "Paused" or "Interrupted" && (Operation?.CanResume ?? false);
        CanCancel = (IsInProgress || IsPaused) && Operation is not null;
        CanRetry = !CanResume &&
                   (State is "Interrupted" or "Cancelled" or "Paused") &&
                   Uri.TryCreate(Url, UriKind.Absolute, out var uri) &&
                   uri.Scheme is "http" or "https";
        ProgressPercent = IsCompleted
            ? 100
            : (TotalBytes > 0 ? Math.Clamp(ReceivedBytes * 100.0 / TotalBytes, 0, 100) : 0);

        string speedSuffix = string.Empty;
        if (IsInProgress && _smoothedBytesPerSec > 1024)
        {
            speedSuffix = $" · {FormatBytes((long)_smoothedBytesPerSec)}/s";
            if (TotalBytes > ReceivedBytes)
            {
                long remSec = (long)Math.Ceiling((TotalBytes - ReceivedBytes) / _smoothedBytesPerSec);
                if (remSec > 0 && remSec < 36000)
                {
                    speedSuffix += $" · {remSec}s left";
                }
            }
        }

        StatusText = State switch
        {
            "Completed" => $"{FormatBytes(TotalBytes > 0 ? TotalBytes : ReceivedBytes)} · Completed",
            "Paused" => TotalBytes > 0
                ? $"Paused · {FormatBytes(ReceivedBytes)} / {FormatBytes(TotalBytes)} ({ProgressPercent:F0}%)"
                : $"Paused · {FormatBytes(ReceivedBytes)}",
            "Interrupted" => "Interrupted",
            "Cancelled" => "Cancelled",
            _ when TotalBytes > 0 => $"{FormatBytes(ReceivedBytes)} / {FormatBytes(TotalBytes)} ({ProgressPercent:F0}%){speedSuffix}",
            _ => $"{FormatBytes(ReceivedBytes)} downloaded{speedSuffix}"
        };

        OnPropertyChanged(nameof(PauseVisibility));
        OnPropertyChanged(nameof(ResumeVisibility));
        OnPropertyChanged(nameof(CancelVisibility));
        OnPropertyChanged(nameof(RetryVisibility));
        OnPropertyChanged(nameof(OpenVisibility));
    }

    public DownloadRecord ToRecord() => new(
        Id, Url, FileName, FilePath, TotalBytes, ReceivedBytes, State, StartedUtc,
        IsCompleted ? DateTimeOffset.UtcNow : null);

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024.0):F1} MB",
        _ => $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB"
    };
}

public sealed class DownloadManagerService
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".scr", ".com", ".pif", ".lnk", ".reg", ".hta"
    };

    private readonly AppPaths _paths;
    private readonly BrowserSettings _settings;
    private readonly DownloadStore _store;
    private readonly ILogger<DownloadManagerService> _logger;
    private readonly HashSet<Guid> _userPausedIds = [];

    public ObservableCollection<DownloadItemViewModel> Downloads { get; } = [];
    public event Action<DownloadItemViewModel>? DownloadStarted;
    public event Action<DownloadItemViewModel>? DownloadCompleted;
    public int SubscriberCount => DownloadStarted?.GetInvocationList().Length ?? 0;

    public DownloadManagerService(
        AppPaths paths,
        BrowserSettings settings,
        DownloadStore store,
        ILogger<DownloadManagerService> logger)
    {
        _paths = paths;
        _settings = settings;
        _store = store;
        _logger = logger;
    }

    public void LoadRecent()
    {
        Downloads.Clear();
        foreach (var rec in _store.GetRecent(40))
        {
            var effectiveState = rec.State is "InProgress" or "Paused" ? "Interrupted" : rec.State;
            var vm = new DownloadItemViewModel(
                rec.Id, rec.Url, rec.FileName, rec.FilePath,
                rec.TotalBytes, rec.ReceivedBytes, effectiveState, rec.StartedUtc);
            Downloads.Add(vm);
            if (!string.Equals(effectiveState, rec.State, StringComparison.Ordinal))
            {
                _store.Upsert(vm.ToRecord());
            }
        }
    }

    public bool HasActiveDownloads(bool? privateOnly = null)
    {
        return Downloads.Any(d =>
            (d.IsInProgress || d.IsPaused) &&
            (privateOnly is null || d.IsPrivate == privateOnly.Value));
    }

    private static readonly Dictionary<string, string> MimeExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = ".pdf",
        ["application/zip"] = ".zip",
        ["application/x-zip-compressed"] = ".zip",
        ["application/gzip"] = ".gz",
        ["application/x-msdownload"] = ".exe",
        ["application/vnd.microsoft.portable-executable"] = ".exe",
        ["application/x-msi"] = ".msi",
        ["application/json"] = ".json",
        ["text/plain"] = ".txt",
        ["text/csv"] = ".csv",
        ["text/html"] = ".html",
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/webp"] = ".webp",
        ["image/svg+xml"] = ".svg",
        ["audio/mpeg"] = ".mp3",
        ["video/mp4"] = ".mp4",
        ["application/octet-stream"] = ".bin"
    };

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    private static IntPtr ResolveBestOwnerWindowHwnd(Func<IntPtr>? ownerHwndProvider)
    {
        try
        {
            if (ownerHwndProvider is not null)
            {
                var supplied = ownerHwndProvider();
                if (supplied != IntPtr.Zero) return supplied;
            }
        }
        catch
        {
        }

        var active = NativeWin32WindowHelper.GetActiveWindow();
        if (active != IntPtr.Zero)
        {
            var root = GetAncestor(active, 2 /* GA_ROOT */);
            if (root != IntPtr.Zero) return root;
            return active;
        }

        try
        {
            using var current = Process.GetCurrentProcess();
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                var root = GetAncestor(fg, 2 /* GA_ROOT */);
                if (root != IntPtr.Zero && root == current.MainWindowHandle)
                {
                    return root;
                }
            }
            if (current.MainWindowHandle != IntPtr.Zero)
            {
                return current.MainWindowHandle;
            }
        }
        catch
        {
        }

        return IntPtr.Zero;
    }

    private static string ResolveDownloadFileName(CoreWebView2DownloadStartingEventArgs args, CoreWebView2DownloadOperation op)
    {
        var rawFromResult = string.IsNullOrWhiteSpace(args.ResultFilePath)
            ? null
            : Path.GetFileName(args.ResultFilePath);

        string candidate = !string.IsNullOrWhiteSpace(rawFromResult) ? rawFromResult : string.Empty;
        if (string.IsNullOrWhiteSpace(candidate) &&
            Uri.TryCreate(op.Uri, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https")
        {
            var lastSeg = uri.Segments.LastOrDefault()?.Trim('/');
            if (!string.IsNullOrWhiteSpace(lastSeg))
            {
                candidate = Uri.UnescapeDataString(lastSeg);
            }
        }

        var sanitized = SanitizeFileName(candidate);
        if (string.IsNullOrWhiteSpace(Path.GetExtension(sanitized)) &&
            !string.IsNullOrWhiteSpace(op.MimeType))
        {
            var mimeBase = op.MimeType.Split(';', 2)[0].Trim();
            if (MimeExtensionMap.TryGetValue(mimeBase, out var ext) &&
                sanitized.Equals("download", StringComparison.OrdinalIgnoreCase))
            {
                sanitized += ext;
            }
        }

        // Guard against excessively long filenames hitting Windows MAX_PATH inside deep download directories
        if (sanitized.Length > 120)
        {
            var ext = Path.GetExtension(sanitized);
            int stemLen = Math.Max(12, 120 - ext.Length);
            sanitized = Path.GetFileNameWithoutExtension(sanitized)[..stemLen].TrimEnd(' ', '.') + ext;
        }

        return sanitized;
    }

    public async void HandleDownloadStarting(
        CoreWebView2DownloadStartingEventArgs args,
        DispatcherQueue dispatcher,
        bool isPrivate,
        Func<IntPtr>? ownerHwndProvider = null)
    {
        CoreWebView2DownloadOperation? op = null;
        try
        {
            op = args.DownloadOperation;
            var targetDir = ResolveSafeDownloadDirectory();
            var defaultFileName = ResolveDownloadFileName(args, op);
            var uniquePath = GetUniquePath(targetDir, defaultFileName);

            var ownerHwnd = _settings.AskWhereToSaveDownloads
                ? ResolveBestOwnerWindowHwnd(ownerHwndProvider)
                : IntPtr.Zero;

            if (_settings.AskWhereToSaveDownloads && ownerHwnd != IntPtr.Zero)
            {
                var deferral = args.GetDeferral();
                bool deferralCompleted = false;
                try
                {
                    var tcs = new System.Threading.Tasks.TaskCompletionSource<string?>(
                        System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);

                    bool enqueued = dispatcher.TryEnqueue(async () =>
                    {
                        try
                        {
                            var picker = new Windows.Storage.Pickers.FileSavePicker
                            {
                                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
                                SuggestedFileName = Path.GetFileNameWithoutExtension(defaultFileName)
                            };
                            var ext = Path.GetExtension(defaultFileName);
                            if (!string.IsNullOrWhiteSpace(ext) && ext.Length > 1)
                            {
                                picker.FileTypeChoices.Add($"{ext.TrimStart('.').ToUpperInvariant()} File (*{ext})", [ext]);
                                picker.DefaultFileExtension = ext;
                            }
                            else
                            {
                                picker.FileTypeChoices.Add("Common Files", [".bin", ".txt", ".pdf", ".zip"]);
                            }
                            WinRT.Interop.InitializeWithWindow.Initialize(picker, ownerHwnd);
                            var picked = await picker.PickSaveFileAsync();
                            tcs.TrySetResult(picked?.Path);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "FileSavePicker failed; falling back to default downloads folder");
                            tcs.TrySetResult(uniquePath);
                        }
                    });

                    if (!enqueued)
                    {
                        tcs.TrySetResult(uniquePath);
                    }

                    var chosenPath = await tcs.Task;
                    if (string.IsNullOrWhiteSpace(chosenPath))
                    {
                        args.Cancel = true;
                        args.Handled = true;
                        deferral.Complete();
                        deferralCompleted = true;
                        return;
                    }

                    try
                    {
                        if (Path.GetDirectoryName(chosenPath) is { Length: > 0 } chosenDir)
                        {
                            Directory.CreateDirectory(chosenDir);
                        }
                        uniquePath = chosenPath;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Chosen download path directory unavailable; using default downloads folder");
                    }

                    args.ResultFilePath = uniquePath;
                    args.Handled = true;
                    deferral.Complete();
                    deferralCompleted = true;
                }
                finally
                {
                    if (!deferralCompleted)
                    {
                        try { deferral.Complete(); } catch { }
                    }
                }
            }
            else
            {
                args.ResultFilePath = uniquePath;
                args.Handled = true;
            }

            var vm = new DownloadItemViewModel(
                Guid.NewGuid(),
                op.Uri,
                Path.GetFileName(uniquePath),
                uniquePath,
                op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0,
                op.BytesReceived,
                "InProgress",
                DateTimeOffset.UtcNow,
                isPrivate)
            {
                Operation = op
            };

            if (!isPrivate)
            {
                try { _store.Upsert(vm.ToRecord()); }
                catch (Exception ex) { _logger.LogWarning(ex, "Failed persisting initial download record"); }
            }

            dispatcher.TryEnqueue(() =>
            {
                Downloads.Insert(0, vm);
                DownloadStarted?.Invoke(vm);
                if (op.State != CoreWebView2DownloadState.InProgress)
                {
                    SyncOperationStateToVm(op, vm, isPrivate);
                }
            });

            op.BytesReceivedChanged += (_, _) =>
            {
                dispatcher.TryEnqueue(() =>
                {
                    vm.TotalBytes = op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0;
                    vm.ReceivedBytes = op.BytesReceived;
                    vm.UpdateSpeedSample(op.BytesReceived);
                    vm.RefreshLabels();
                });
            };

            op.StateChanged += (_, _) =>
            {
                dispatcher.TryEnqueue(() => SyncOperationStateToVm(op, vm, isPrivate));
            };

            _logger.LogInformation(
                "Download started: Id={DownloadId}, Source={Source}, Type={FileType}, Private={IsPrivate}",
                vm.Id,
                LogSanitizer.SanitizeUrlForLog(vm.Url, isPrivate),
                LogSanitizer.SanitizeFileExtensionForLog(vm.FileName, isPrivate),
                isPrivate);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "HandleDownloadStarting failed unexpectedly (Private={IsPrivate})", isPrivate);
            if (op is not null && string.IsNullOrWhiteSpace(args.ResultFilePath))
            {
                try
                {
                    var fallback = GetUniquePath(_paths.DownloadsFallbackDirectory, SanitizeFileName(null));
                    args.ResultFilePath = fallback;
                    args.Handled = true;
                }
                catch { }
            }
        }
    }

    private void SyncOperationStateToVm(CoreWebView2DownloadOperation op, DownloadItemViewModel vm, bool isPrivate)
    {
        var previousState = vm.State;
        vm.TotalBytes = op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0;
        vm.ReceivedBytes = op.BytesReceived;

        string nextState;
        if (op.State == CoreWebView2DownloadState.Completed)
        {
            _userPausedIds.Remove(vm.Id);
            nextState = "Completed";
        }
        else if (op.State == CoreWebView2DownloadState.Interrupted)
        {
            if (op.InterruptReason == CoreWebView2DownloadInterruptReason.UserPaused ||
                _userPausedIds.Contains(vm.Id))
            {
                nextState = "Paused";
            }
            else
            {
                nextState = op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                    ? "Cancelled"
                    : "Interrupted";
            }
        }
        else
        {
            _userPausedIds.Remove(vm.Id);
            nextState = "InProgress";
        }

        vm.State = nextState;
        vm.RefreshLabels();
        if (nextState is "Completed" or "Cancelled")
        {
            // Release the native WebView2 COM wrapper once no further resume/progress operations apply
            vm.Operation = null;
        }
        if (!isPrivate)
        {
            try { _store.Upsert(vm.ToRecord()); }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed updating download record for {DownloadId}", vm.Id); }
        }

        if (nextState != previousState)
        {
            if (nextState == "Completed")
            {
                _logger.LogInformation("Download completed: Id={DownloadId}, Bytes={Bytes}, Private={IsPrivate}",
                    vm.Id, vm.ReceivedBytes, isPrivate);
                DownloadCompleted?.Invoke(vm);
            }
            else if (nextState is "Cancelled" or "Interrupted")
            {
                _logger.LogInformation("Download ended: Id={DownloadId}, State={State}, Reason={Reason}, Private={IsPrivate}",
                    vm.Id, nextState, op.InterruptReason, isPrivate);
            }
        }
    }

    public bool PauseDownload(DownloadItemViewModel item)
    {
        if (item.Operation is not { State: CoreWebView2DownloadState.InProgress } op)
        {
            return false;
        }

        try
        {
            _userPausedIds.Add(item.Id);
            op.Pause();
            item.State = "Paused";
            item.RefreshLabels();
            return true;
        }
        catch (Exception ex)
        {
            _userPausedIds.Remove(item.Id);
            _logger.LogDebug(ex, "PauseDownload failed for {DownloadId}", item.Id);
            return false;
        }
    }

    public bool ResumeDownload(DownloadItemViewModel item)
    {
        if (item.Operation is not { CanResume: true } op)
        {
            return false;
        }

        try
        {
            _userPausedIds.Remove(item.Id);
            op.Resume();
            item.State = "InProgress";
            item.RefreshLabels();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ResumeDownload failed for {DownloadId}", item.Id);
            return false;
        }
    }

    public void CancelDownload(DownloadItemViewModel item)
    {
        _userPausedIds.Remove(item.Id);
        try
        {
            item.Operation?.Cancel();
            if (item.State == "Paused")
            {
                item.State = "Cancelled";
                item.RefreshLabels();
                if (!item.IsPrivate)
                {
                    _store.Upsert(item.ToRecord());
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "CancelDownload failed for {DownloadId}", item.Id);
        }
    }

    public void CancelInProgressDownloads(bool privateOnly = false)
    {
        foreach (var item in Downloads)
        {
            if (privateOnly && !item.IsPrivate) continue;
            if (item.IsInProgress || item.IsPaused)
            {
                CancelDownload(item);
            }
        }
    }

    public static bool IsPotentiallyExecutable(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var ext = Path.GetExtension(filePath);
        return !string.IsNullOrWhiteSpace(ext) && DangerousExtensions.Contains(ext);
    }

    private string ResolveSafeDownloadDirectory()
    {
        var candidate = _settings.CustomDownloadDirectory;
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            try
            {
                var full = Path.GetFullPath(candidate.Trim());
                Directory.CreateDirectory(full);
                return full;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invalid custom download directory configured; falling back to default");
            }
        }

        Directory.CreateDirectory(_paths.DownloadsFallbackDirectory);
        return _paths.DownloadsFallbackDirectory;
    }

    public static string SanitizeFileName(string? rawName)
    {
        var name = string.IsNullOrWhiteSpace(rawName) ? "download" : rawName.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(ch, '_');
        }

        name = name.TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(name))
        {
            return "download";
        }

        var stem = Path.GetFileNameWithoutExtension(name);
        string[] reserved =
        [
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        ];
        if (Array.Exists(reserved, r => string.Equals(r, stem, StringComparison.OrdinalIgnoreCase)))
        {
            name = "_" + name;
        }

        if (name.Length > 120)
        {
            var ext = Path.GetExtension(name);
            var maxStem = Math.Max(1, 120 - ext.Length);
            name = stem[..Math.Min(stem.Length, maxStem)] + ext;
        }

        return name;
    }

    public static void OpenDownloadedFile(DownloadItemViewModel item)
    {
        if (!File.Exists(item.FilePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    public static void ShowInFolder(DownloadItemViewModel item)
    {
        try
        {
            if (File.Exists(item.FilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FilePath}\"") { UseShellExecute = true });
            }
            else if (Path.GetDirectoryName(item.FilePath) is { } dir && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
        }
        catch
        {
        }
    }

    public void ClearHistory()
    {
        _store.ClearAll();
        for (int i = Downloads.Count - 1; i >= 0; i--)
        {
            if (!Downloads[i].IsInProgress && !Downloads[i].IsPaused)
            {
                Downloads.RemoveAt(i);
            }
        }
    }

    private static string GetUniquePath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 1; i < 1000; i++)
        {
            candidate = Path.Combine(directory, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
    }
}

internal static class NativeWin32WindowHelper
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern IntPtr GetActiveWindow();
}
