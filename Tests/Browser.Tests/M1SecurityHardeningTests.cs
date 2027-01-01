using System;
using System.IO;
using System.Linq;
using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Browser.Core.Tabs;
using Browser.Core.Utilities;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class M1SecurityHardeningTests : IDisposable
{
    private readonly string _tempDir;

    public M1SecurityHardeningTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewM1_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void LogSanitizer_RedactsQueriesTokensUserInfoLocalPathsAndPrivateSessions()
    {
        // OAuth / credential tokens & userinfo stripped to origin only
        Assert.Equal(
            "https://oauth.example.com:8443",
            LogSanitizer.SanitizeUrlForLog("https://alice:s3cr3t@oauth.example.com:8443/callback?code=AUTH123&access_token=TOK_999#state=xyz"));

        Assert.Equal(
            "http://127.0.0.1:5050",
            LogSanitizer.SanitizeUrlForLog("http://127.0.0.1:5050/login?id_token=SECRET"));

        Assert.Equal(
            "view-source:https://docs.example.com",
            LogSanitizer.SanitizeUrlForLog("view-source:https://docs.example.com/private?key=999"));

        Assert.Equal(
            "file://[local-file]",
            LogSanitizer.SanitizeUrlForLog(@"file:///C:/Users/alice/Documents/secret-report.pdf"));

        Assert.Equal(
            "mew://newtab",
            LogSanitizer.SanitizeUrlForLog("mew://newtab?debug=1#frag"));

        Assert.Equal(
            "mailto:[redacted]",
            LogSanitizer.SanitizeUrlForLog("mailto:private@example.com?subject=Payroll"));

        Assert.Equal("[redacted-non-uri]", LogSanitizer.SanitizeUrlForLog("not-a-uri/secret?a=1"));
        Assert.Equal("[empty]", LogSanitizer.SanitizeUrlForLog("   "));

        // Private sessions must redact completely regardless of input
        Assert.Equal(
            "[redacted-private]",
            LogSanitizer.SanitizeUrlForLog("https://bank.example/account?id=42", isPrivate: true));
        Assert.Equal(
            "[redacted-private]",
            LogSanitizer.SanitizeFileExtensionForLog("payroll-2026.xlsx", isPrivate: true));

        // Normal download logs expose extension only, never filename or local directory
        Assert.Equal(
            "ext:.pdf",
            LogSanitizer.SanitizeFileExtensionForLog(@"C:\Users\alice\Downloads\tax-return.pdf", isPrivate: false));
        Assert.Equal(
            "[no-ext]",
            LogSanitizer.SanitizeFileExtensionForLog("README", isPrivate: false));

        // Exception message scrubbing strips embedded URL queries, Windows user/arbitrary drive paths (including spaces), UNC shares (including spaces), and ws/wss/ftp URLs
        var scrubbed = LogSanitizer.SanitizeTextForLog(
            @"Error fetching https://api.example.com/v1?token=ABC_SECRET, ws://u:pw@sock.example.com:8080/live?auth=WS_TOK#h, wss://stream.example.org/feed?k=9, ftp://bob:secret@files.example.net/dump.zip while accessing C:\Users\Alice Smith\Downloads\tax-2026.pdf, D:\Projects\Keys\prod.pfx, or \\server\Finance Department\Confidential Documents\report.pdf (ExitCode=42)");
        Assert.DoesNotContain("ABC_SECRET", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("WS_TOK", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("bob:secret", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Smith", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tax-2026.pdf", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prod.pfx", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Finance Department", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Confidential Documents", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("report.pdf", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://api.example.com", scrubbed, StringComparison.Ordinal);
        Assert.Contains("ws://sock.example.com:8080", scrubbed, StringComparison.Ordinal);
        Assert.Contains("wss://stream.example.org", scrubbed, StringComparison.Ordinal);
        Assert.Contains("ftp://files.example.net", scrubbed, StringComparison.Ordinal);
        Assert.Contains("[redacted-local-path]", scrubbed, StringComparison.Ordinal);
        Assert.Contains("[redacted-unc-path]", scrubbed, StringComparison.Ordinal);
        Assert.Contains("ExitCode=42", scrubbed, StringComparison.Ordinal);

        // Ordinary non-sensitive diagnostic text remains intact
        const string diag = "SqliteException (code 5): database table is locked while retrying transaction";
        Assert.Equal(diag, LogSanitizer.SanitizeTextForLog(diag));

        // Authority-only URLs followed by punctuation must remain clean origins rather than becoming [redacted-non-uri]
        var structured = LogSanitizer.SanitizeTextForLog(
            "Download started: Source=https://github.com, Origin=http://127.0.0.1:53295; Type=ext:.exe");
        Assert.Equal("Download started: Source=https://github.com, Origin=http://127.0.0.1:53295; Type=ext:.exe", structured);
    }

    [Fact]
    public void SecurityNavigationPolicy_RejectsCrossOriginAndOpaqueWebMessages()
    {
        // Same top-level origin + valid payload allowed
        Assert.True(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage(
            "https://docs.example.com/editor/123",
            "https://docs.example.com/same-origin-frame",
            "mew:edit:1"));
        Assert.True(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage(
            "http://127.0.0.1:8080/form",
            "http://127.0.0.1:8080/form",
            "mew:dirty:1"));

        // Cross-origin subframe attempting to spoof top-level state must be rejected
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage(
            "https://bank.example.com/transfer",
            "https://tracker.evil.example/ad.html",
            "mew:dirty:1"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage(
            "https://bank.example.com/transfer",
            "https://tracker.evil.example/ad.html",
            "mew:edit:1"));

        // Opaque / non-HTTP(S) sources rejected
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://bank.example.com", "about:srcdoc", "mew:dirty:1"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://bank.example.com", "about:blank", "mew:dirty:1"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://bank.example.com", "data:text/html,hi", "mew:dirty:1"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("file:///C:/a.html", "file:///C:/a.html", "mew:dirty:1"));

        // Unexpected message strings rejected
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://bank.example.com", "https://bank.example.com", "mew:sudo:1"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://bank.example.com", "https://bank.example.com", null));
    }

    [Fact]
    public void SecurityNavigationPolicy_PrivateWindowsDoNotReadPersistedPermissions()
    {
        Assert.True(SecurityNavigationPolicy.ShouldReadPersistedSitePermission(isPrivateWindow: false));
        Assert.False(SecurityNavigationPolicy.ShouldReadPersistedSitePermission(isPrivateWindow: true));
    }

    [Fact]
    public void StartupRecoveryPolicy_TracksCrashStreakAndPreservesUserProfileOnReset()
    {
        var paths = new AppPaths(Path.Combine(_tempDir, "profile"));
        paths.EnsureDirectoriesExist();
        var db = new SqliteDatabase(paths.DatabasePath, AppDatabaseMigrations.All);
        db.EnsureSchema();

        var bmStore = new BookmarkStore(db);
        var histStore = new HistoryStore(db);
        var permStore = new SitePermissionStore(db);
        var sessionStore = new SessionStore(db);
        var spaceId = Guid.NewGuid();

        bmStore.Upsert("Keep Bookmark", "https://example.org", "General");
        histStore.RecordVisit("https://example.org/read", "Example");
        permStore.SetDecision("https://example.org", "Camera", "Allow");
        sessionStore.Save(
            [new BrowserTabModel { Id = Guid.NewGuid(), SpaceId = spaceId, Url = "https://bad-crash-tab.example", Title = "CrashTab" }],
            []);

        // Clean startup #1 -> streak 1, no safe-mode prompt
        var r1 = StartupRecoveryPolicy.AssessAndRecordStartup(paths, databaseWasRecovered: false);
        Assert.False(r1.WasUncleanShutdown);
        Assert.Equal(1, r1.ConsecutiveStartupCount);
        Assert.False(r1.ShouldPromptSafeMode);

        // Simulate healthy uptime clearing streak; subsequent single crash should not immediately trigger safe-mode modal
        StartupRecoveryPolicy.MarkHealthyStartup(paths);
        var afterHealthyCrash = StartupRecoveryPolicy.AssessAndRecordStartup(paths, databaseWasRecovered: false);
        Assert.True(afterHealthyCrash.WasUncleanShutdown);
        Assert.Equal(1, afterHealthyCrash.ConsecutiveStartupCount);
        Assert.False(afterHealthyCrash.ShouldPromptSafeMode);

        // Two more immediate startup crashes reach SafeModeThreshold (3)
        var r2 = StartupRecoveryPolicy.AssessAndRecordStartup(paths, databaseWasRecovered: false);
        Assert.Equal(2, r2.ConsecutiveStartupCount);
        Assert.False(r2.ShouldPromptSafeMode);

        var r3 = StartupRecoveryPolicy.AssessAndRecordStartup(paths, databaseWasRecovered: false);
        Assert.Equal(3, r3.ConsecutiveStartupCount);
        Assert.True(r3.ShouldPromptSafeMode);

        // Session reset creates DB backup and clears ONLY session tabs while preserving bookmarks, history, permissions
        StartupRecoveryPolicy.BackupAndResetSessionTabsOnly(db, paths, sessionStore);
        Assert.Empty(sessionStore.Load().Tabs);
        Assert.Single(bmStore.GetAll());
        Assert.Single(histStore.Search("example.org"));
        Assert.Equal("Allow", permStore.GetDecision("https://example.org", "Camera"));
        Assert.Contains(Directory.GetFiles(paths.BaseDataDirectory), f => Path.GetFileName(f).StartsWith("mew.db.bak.recovery.", StringComparison.Ordinal));

        StartupRecoveryPolicy.ClearOnCleanShutdown(paths);
        Assert.False(File.Exists(paths.CrashLockFilePath));
        Assert.False(File.Exists(paths.StartupStreakFilePath));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
