using System;
using System.IO;

namespace Browser.Core.Core;

public sealed class AppPaths
{
    public string BaseDataDirectory { get; }
    public string DatabasePath { get; }
    public string WebView2UserDataDirectory { get; }
    public string FilterListsDirectory { get; }
    public string FaviconsDirectory { get; }
    public string LogsDirectory { get; }
    public string UpdatesDirectory { get; }
    public string DownloadsFallbackDirectory { get; }
    public string CrashLockFilePath { get; }
    public string StartupStreakFilePath { get; }

    public AppPaths(string? customBaseDirectory = null)
    {
        BaseDataDirectory = string.IsNullOrWhiteSpace(customBaseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MewBrowser")
            : customBaseDirectory;

        DatabasePath = Path.Combine(BaseDataDirectory, "mew.db");
        WebView2UserDataDirectory = Path.Combine(BaseDataDirectory, "WebView2");
        FilterListsDirectory = Path.Combine(BaseDataDirectory, "FilterLists");
        FaviconsDirectory = Path.Combine(BaseDataDirectory, "Favicons");
        LogsDirectory = Path.Combine(BaseDataDirectory, "Logs");
        UpdatesDirectory = Path.Combine(BaseDataDirectory, "Updates");
        CrashLockFilePath = Path.Combine(BaseDataDirectory, "running.lock");
        StartupStreakFilePath = Path.Combine(BaseDataDirectory, "startup.streak");
        DownloadsFallbackDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(BaseDataDirectory);
        try
        {
            Directory.CreateDirectory(WebView2UserDataDirectory);
        }
        catch
        {
            // Defer WebView2 directory failures to WebView2EnvironmentService so shell renders error UI cleanly
        }
        Directory.CreateDirectory(FilterListsDirectory);
        Directory.CreateDirectory(FaviconsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
