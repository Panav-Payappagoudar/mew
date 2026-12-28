using System;
using System.IO;
using Browser.Core.Navigation;
using Browser.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Browser.Tests;

public class Stage4SecurityPrivacyTests : IDisposable
{
    private readonly string _tempDir;

    public Stage4SecurityPrivacyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MewStage4_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SecurityNavigationPolicy_BlocksDangerousSchemesAndRendererHttpToFile()
    {
        Assert.True(SecurityNavigationPolicy.IsBlockedExternalScheme("ms-msdt"));
        Assert.True(SecurityNavigationPolicy.IsBlockedExternalScheme("shell"));
        Assert.True(SecurityNavigationPolicy.IsBlockedExternalScheme("smb"));
        Assert.True(SecurityNavigationPolicy.IsBlockedExternalScheme("javascript"));
        Assert.False(SecurityNavigationPolicy.IsBlockedExternalScheme("mailto"));
        Assert.False(SecurityNavigationPolicy.IsBlockedExternalScheme("tel"));

        // Remote website attempting direct navigation or redirect to local file:// is blocked
        Assert.True(SecurityNavigationPolicy.ShouldBlockRendererFileNavigation(
            "https://untrusted.example/page",
            "file:///C:/Windows/System32/drivers/etc/hosts",
            lastExplicitHostRequestedUrl: null,
            isRedirected: false));

        Assert.True(SecurityNavigationPolicy.ShouldBlockRendererFileNavigation(
            "https://untrusted.example/page",
            "file:///C:/secret.txt",
            lastExplicitHostRequestedUrl: "https://untrusted.example/page",
            isRedirected: true));

        // Explicit user open-file from Address Bar or Ctrl+O is permitted when not redirected
        Assert.False(SecurityNavigationPolicy.ShouldBlockRendererFileNavigation(
            "https://example.com",
            "file:///C:/Docs/sample.pdf",
            lastExplicitHostRequestedUrl: "file:///C:/Docs/sample.pdf",
            isRedirected: false));
    }

    [Fact]
    public void SitePermissionStore_GrantsDeniesAndRevokesGranularPermissions()
    {
        var db = new SqliteDatabase(Path.Combine(_tempDir, "perm.db"), AppDatabaseMigrations.All);
        db.EnsureSchema();
        var store = new SitePermissionStore(db);

        const string origin = "https://meet.example.com";
        store.SetDecision(origin, "Camera", "Allow");
        store.SetDecision(origin, "Notifications", "Deny");

        Assert.Equal("Allow", store.GetDecision(origin, "Camera"));
        Assert.Equal("Deny", store.GetDecision(origin, "Notifications"));

        store.SetDecision(origin, "Camera", "Deny");
        Assert.Equal("Deny", store.GetDecision(origin, "Camera"));

        store.Remove(origin, "Camera");
        Assert.Null(store.GetDecision(origin, "Camera"));
        Assert.Equal("Deny", store.GetDecision(origin, "Notifications"));

        store.ClearAll();
        Assert.Empty(store.GetAll());
    }

    [Fact]
    public void SecurityNavigationPolicy_NormalizeOrigin_RejectsOpaqueOrFileUris()
    {
        Assert.Equal("https://accounts.google.com:8443",
            SecurityNavigationPolicy.NormalizeOrigin("https://accounts.google.com:8443/o/oauth2?a=1"));
        Assert.Null(SecurityNavigationPolicy.NormalizeOrigin("about:blank"));
        Assert.Null(SecurityNavigationPolicy.NormalizeOrigin("file:///C:/test.html"));
        Assert.Null(SecurityNavigationPolicy.NormalizeOrigin("javascript:void(0)"));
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
