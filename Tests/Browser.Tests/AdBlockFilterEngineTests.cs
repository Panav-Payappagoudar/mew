using Browser.Core.AdBlocking;
using Xunit;

namespace Browser.Tests;

public class AdBlockFilterEngineTests
{
    [Fact]
    public void EasyListParser_ParsesDomainAnchorsExceptionsAndHosts()
    {
        var rules = new[]
        {
            "! Comment line",
            "##.ad-banner",
            "||doubleclick.net^",
            "||google-analytics.com^$third-party",
            "@@||allowed.doubleclick.net^",
            "0.0.0.0 tracker.bad.org",
            "*ad_pixel_beacon*$image,third-party"
        };

        var parsed = EasyListParser.Parse(rules);
        Assert.Contains("doubleclick.net", parsed.BlockedDomains);
        Assert.Contains("tracker.bad.org", parsed.BlockedDomains);
        Assert.Contains("google-analytics.com", parsed.ThirdPartyOnlyDomains);
        Assert.Contains("allowed.doubleclick.net", parsed.ExceptionDomains);
        Assert.Single(parsed.PatternRules);
    }

    [Fact]
    public void FilterEngine_BlocksThirdPartyTracker_AllowsFirstPartyAndAllowlist()
    {
        var engine = new FilterEngine();
        engine.LoadRules(DefaultTrackerRules.BuiltInLines, ["trustedsite.org"]);

        var blocked = engine.Evaluate(new BlockCheckContext(
            "https://www.google-analytics.com/analytics.js",
            "www.google-analytics.com",
            "news.ycombinator.com",
            BlockResourceType.Script));
        Assert.True(blocked.ShouldBlock);

        // Allowlisted site bypasses blocking
        var allowlisted = engine.Evaluate(new BlockCheckContext(
            "https://www.google-analytics.com/analytics.js",
            "www.google-analytics.com",
            "trustedsite.org",
            BlockResourceType.Script));
        Assert.False(allowlisted.ShouldBlock);

        // First-party request to same domain does not trigger $third-party rule
        var firstParty = engine.Evaluate(new BlockCheckContext(
            "https://analytics.google-analytics.com/home",
            "analytics.google-analytics.com",
            "google-analytics.com",
            BlockResourceType.Script));
        Assert.False(firstParty.ShouldBlock);
    }

    [Fact]
    public void FilterEngine_DoesNotBreakCoreSites()
    {
        var engine = new FilterEngine();
        engine.LoadRules(DefaultTrackerRules.BuiltInLines);

        string[] essentialHosts =
        [
            "www.google.com",
            "mail.google.com",
            "docs.google.com",
            "www.youtube.com",
            "i.ytimg.com",
            "github.com",
            "github.githubassets.com",
            "www.reddit.com",
            "en.wikipedia.org"
        ];

        foreach (var host in essentialHosts)
        {
            var decision = engine.Evaluate(new BlockCheckContext(
                $"https://{host}/app.js",
                host,
                host,
                BlockResourceType.Script));
            Assert.False(decision.ShouldBlock);
        }
    }

    [Fact]
    public void FilterEngine_SupportsDomainScopedAndCosmeticRules()
    {
        var rules = new[]
        {
            "||tracker-cdn.net/pixel.js$script,domain=news.example.com|~safe.news.example.com",
            "##.adsbygoogle",
            "news.example.com##.sponsored-box",
            "##div{color:red}" // unsafe CSS characters rejected
        };

        var engine = new FilterEngine();
        engine.LoadRules(rules);

        var blockedOnNews = engine.Evaluate(new BlockCheckContext(
            "https://tracker-cdn.net/pixel.js",
            "tracker-cdn.net",
            "news.example.com",
            BlockResourceType.Script));
        Assert.True(blockedOnNews.ShouldBlock);

        var excludedSubdomain = engine.Evaluate(new BlockCheckContext(
            "https://tracker-cdn.net/pixel.js",
            "tracker-cdn.net",
            "safe.news.example.com",
            BlockResourceType.Script));
        Assert.False(excludedSubdomain.ShouldBlock);

        var css = engine.BuildCosmeticHideCssForHost("news.example.com");
        Assert.Contains(".adsbygoogle", css);
        Assert.Contains(".sponsored-box", css);
        Assert.DoesNotContain("color:red", css);
    }

    [Fact]
    public void FilterEngine_IsThirdParty_HandlesSubdomainsAndTwoLabelSuffixes()
    {
        Assert.False(FilterEngine.IsThirdParty("cdn.example.com", null));
        Assert.False(FilterEngine.IsThirdParty("cdn.example.com", "   "));
        Assert.False(FilterEngine.IsThirdParty("cdn.example.com", "www.example.com"));
        Assert.False(FilterEngine.IsThirdParty("static.bbc.co.uk.", "news.bbc.co.uk"));
        Assert.True(FilterEngine.IsThirdParty("ads.tracker.co.uk", "news.bbc.co.uk"));
        Assert.True(FilterEngine.IsThirdParty("analytics.vendor.net", "shop.example.com"));
    }

    [Fact]
    public void AppUpdateChecker_ComparesAndValidatesUrlsCorrectly()
    {
        Assert.True(Browser.Core.Utilities.AppUpdateChecker.IsNewerVersion("1.0.0", "v1.1.0"));
        Assert.False(Browser.Core.Utilities.AppUpdateChecker.IsNewerVersion("1.1.0", "v1.0.0"));
        Assert.False(Browser.Core.Utilities.AppUpdateChecker.IsNewerVersion("1.1.0", "v1.1.0"));
        Assert.True(Browser.Core.Utilities.AppUpdateChecker.IsSafeReleaseUrl("https://github.com/Panav-Payappagoudar/mew/releases/tag/v1.1.1"));
        Assert.False(Browser.Core.Utilities.AppUpdateChecker.IsSafeReleaseUrl("https://evil.example.com/payload.exe"));
        Assert.False(Browser.Core.Utilities.AppUpdateChecker.IsSafeReleaseUrl("http://github.com/Panav-Payappagoudar/mew/releases"));
    }
}
