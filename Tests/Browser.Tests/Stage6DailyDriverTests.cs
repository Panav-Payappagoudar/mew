using Browser.Core.Core;
using Browser.Core.Navigation;
using Browser.Core.Tabs;
using Xunit;

namespace Browser.Tests;

public class Stage6DailyDriverTests
{
    [Fact]
    public void ShortcutRegistry_IncludesChromiumDevToolsViewSourceHomeAndCloseWindow()
    {
        Assert.Equal(BrowserShortcutCommand.OpenDevTools,
            ShortcutRegistry.Resolve(ShortcutRegistry.VkF12, ShortcutModifiers.None, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.OpenDevTools,
            ShortcutRegistry.Resolve(ShortcutRegistry.VkI, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.ViewPageSource,
            ShortcutRegistry.Resolve(ShortcutRegistry.VkU, ShortcutModifiers.Control, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.CloseWindow,
            ShortcutRegistry.Resolve(ShortcutRegistry.VkW, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutFocusContext.WebPage));
        Assert.Equal(BrowserShortcutCommand.GoHome,
            ShortcutRegistry.Resolve(ShortcutRegistry.VkHome, ShortcutModifiers.Alt, ShortcutFocusContext.WebPage));
    }

    [Fact]
    public void AddressInputParser_StripsMultilinePasteNewlinesCleanly()
    {
        var google = SearchEngineRegistry.GetById("google");
        var res = AddressInputParser.Parse("https://github.com/dotnet\r\n  ", google);
        Assert.Equal(ParsedInputKind.DirectUrl, res.Kind);
        Assert.Equal("https://github.com/dotnet", res.TargetUri);
    }

    [Fact]
    public void BrowserSettings_ResetToDefaults_RestoresBaselineValues()
    {
        var s = new BrowserSettings
        {
            Theme = AppThemeMode.Light,
            DefaultZoomFactor = 1.5,
            HomepageUrl = "https://example.org",
            ShowBookmarksBar = true,
            AdBlockingEnabled = false
        };

        s.ResetToDefaults();

        Assert.Equal(AppThemeMode.Dark, s.Theme);
        Assert.Equal(1.0, s.DefaultZoomFactor);
        Assert.Equal("mew://newtab", s.HomepageUrl);
        Assert.False(s.ShowBookmarksBar);
        Assert.True(s.AdBlockingEnabled);
    }

    [Fact]
    public void BrowserTabModel_TracksMuteStateExplicitly()
    {
        var model = new BrowserTabModel { Url = "https://video.example", Title = "Video" };
        Assert.False(model.IsAudioPlaying);
        Assert.False(model.IsMuted);

        model.IsMuted = true;
        Assert.True(model.IsMuted);
    }
}
