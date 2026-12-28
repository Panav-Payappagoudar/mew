using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Browser.Core.Core;
using Browser.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.Web.WebView2.Core;

namespace Browser.Downloads;

public sealed partial class DownloadItemViewModel : ObservableObject
{
    public Guid Id { get; }
    public string Url { get; }
    public string FileName { get; }
    public string FilePath { get; }
    public DateTimeOffset StartedUtc { get; }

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

    public CoreWebView2DownloadOperation? Operation { get; set; }

    public DownloadItemViewModel(
        Guid id,
        string url,
        string fileName,
        string filePath,
        long totalBytes,
        long receivedBytes,
        string state,
        DateTimeOffset startedUtc)
    {
        Id = id;
        Url = url;
        FileName = fileName;
        FilePath = filePath;
        TotalBytes = totalBytes;
        ReceivedBytes = receivedBytes;
        State = state;
        StartedUtc = startedUtc;
        RefreshLabels();
    }

    public void RefreshLabels()
    {
        IsInProgress = State == "InProgress";
        IsCompleted = State == "Completed";
        ProgressPercent = TotalBytes > 0 ? Math.Clamp(ReceivedBytes * 100.0 / TotalBytes, 0, 100) : 0;

        StatusText = State switch
        {
            "Completed" => $"{FormatBytes(TotalBytes > 0 ? TotalBytes : ReceivedBytes)} · Completed",
            "Interrupted" => "Interrupted",
            "Cancelled" => "Cancelled",
            _ when TotalBytes > 0 => $"{FormatBytes(ReceivedBytes)} / {FormatBytes(TotalBytes)} ({ProgressPercent:F0}%)",
            _ => $"{FormatBytes(ReceivedBytes)} downloaded"
        };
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
    private readonly AppPaths _paths;
    private readonly BrowserSettings _settings;
    private readonly DownloadStore _store;
    private readonly ILogger<DownloadManagerService> _logger;

    public ObservableCollection<DownloadItemViewModel> Downloads { get; } = [];
    public event Action<DownloadItemViewModel>? DownloadStarted;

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
            Downloads.Add(new DownloadItemViewModel(
                rec.Id, rec.Url, rec.FileName, rec.FilePath,
                rec.TotalBytes, rec.ReceivedBytes, rec.State, rec.StartedUtc));
        }
    }

    public void HandleDownloadStarting(
        CoreWebView2DownloadStartingEventArgs args,
        DispatcherQueue dispatcher,
        bool isPrivate)
    {
        var op = args.DownloadOperation;
        var targetDir = string.IsNullOrWhiteSpace(_settings.CustomDownloadDirectory)
            ? _paths.DownloadsFallbackDirectory
            : _settings.CustomDownloadDirectory;

        Directory.CreateDirectory(targetDir);
        var defaultFileName = Path.GetFileName(args.ResultFilePath);
        if (string.IsNullOrWhiteSpace(defaultFileName))
        {
            defaultFileName = "download";
        }

        var uniquePath = GetUniquePath(targetDir, defaultFileName);
        args.ResultFilePath = uniquePath;
        args.Handled = true;

        var vm = new DownloadItemViewModel(
            Guid.NewGuid(),
            op.Uri,
            Path.GetFileName(uniquePath),
            uniquePath,
            op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0,
            op.BytesReceived,
            "InProgress",
            DateTimeOffset.UtcNow)
        {
            Operation = op
        };

        dispatcher.TryEnqueue(() =>
        {
            Downloads.Insert(0, vm);
            DownloadStarted?.Invoke(vm);
        });

        if (!isPrivate)
        {
            _store.Upsert(vm.ToRecord());
        }

        op.BytesReceivedChanged += (_, _) =>
        {
            dispatcher.TryEnqueue(() =>
            {
                vm.TotalBytes = op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0;
                vm.ReceivedBytes = op.BytesReceived;
                vm.RefreshLabels();
            });
        };

        op.StateChanged += (_, _) =>
        {
            dispatcher.TryEnqueue(() =>
            {
                vm.TotalBytes = op.TotalBytesToReceive > 0 ? op.TotalBytesToReceive : 0;
                vm.ReceivedBytes = op.BytesReceived;
                vm.State = op.State switch
                {
                    CoreWebView2DownloadState.Completed => "Completed",
                    CoreWebView2DownloadState.Interrupted =>
                        op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? "Cancelled" : "Interrupted",
                    _ => "InProgress"
                };
                vm.RefreshLabels();
                if (!isPrivate)
                {
                    _store.Upsert(vm.ToRecord());
                }
            });
        };

        _logger.LogInformation("Download started: {File} -> {Path}", vm.FileName, vm.FilePath);
    }

    public void CancelDownload(DownloadItemViewModel item)
    {
        try
        {
            item.Operation?.Cancel();
        }
        catch
        {
        }
    }

    public static void OpenDownloadedFile(DownloadItemViewModel item)
    {
        if (!File.Exists(item.FilePath)) return;
        Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
    }

    public static void ShowInFolder(DownloadItemViewModel item)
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

    public void ClearHistory()
    {
        _store.ClearAll();
        for (int i = Downloads.Count - 1; i >= 0; i--)
        {
            if (!Downloads[i].IsInProgress)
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
