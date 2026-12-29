using System;
using System.IO;
using Browser.Core.Storage;

namespace Browser.Core.Core;

public readonly record struct StartupRecoveryAssessment(
    bool WasUncleanShutdown,
    int ConsecutiveStartupCount,
    bool ShouldPromptSafeMode);

public static class StartupRecoveryPolicy
{
    public const int SafeModeThreshold = 3;

    public static StartupRecoveryAssessment AssessAndRecordStartup(AppPaths paths, bool databaseWasRecovered)
    {
        int prevStreak = 0;
        try
        {
            if (File.Exists(paths.StartupStreakFilePath))
            {
                int.TryParse(File.ReadAllText(paths.StartupStreakFilePath).Trim(), out prevStreak);
            }
        }
        catch
        {
        }

        bool hadCrashLock = File.Exists(paths.CrashLockFilePath) || databaseWasRecovered;
        int currentStreak = hadCrashLock ? Math.Max(1, prevStreak + 1) : 1;
        bool offerSafeMode = currentStreak >= SafeModeThreshold;

        try
        {
            Directory.CreateDirectory(paths.BaseDataDirectory);
            File.WriteAllText(paths.CrashLockFilePath, DateTimeOffset.UtcNow.ToString("O"));
            File.WriteAllText(paths.StartupStreakFilePath, currentStreak.ToString());
        }
        catch
        {
        }

        return new StartupRecoveryAssessment(hadCrashLock, currentStreak, offerSafeMode);
    }

    public static void MarkHealthyStartup(AppPaths paths)
    {
        try
        {
            if (Directory.Exists(paths.BaseDataDirectory))
            {
                File.WriteAllText(paths.StartupStreakFilePath, "0");
            }
        }
        catch
        {
        }
    }

    public static void ClearOnCleanShutdown(AppPaths paths)
    {
        try { if (File.Exists(paths.CrashLockFilePath)) File.Delete(paths.CrashLockFilePath); } catch { }
        try { if (File.Exists(paths.StartupStreakFilePath)) File.Delete(paths.StartupStreakFilePath); } catch { }
    }

    public static void BackupAndResetSessionTabsOnly(
        SqliteDatabase db,
        AppPaths paths,
        SessionStore sessionStore)
    {
        var backupPath = $"{paths.DatabasePath}.bak.recovery.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
        db.BackupToFile(backupPath);
        sessionStore.Save([], []);
    }
}
