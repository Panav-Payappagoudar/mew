using System;
using System.Collections.Generic;
using Browser.Core.Performance;
using Browser.Core.Tabs;
using Xunit;

namespace Browser.Tests;

public class TabLifecycleEvaluatorTests
{
    [Fact]
    public void Evaluate_ActiveOrAudioOrLoadingTabs_AreProtected()
    {
        var now = DateTimeOffset.UtcNow;
        var active = new BrowserTabModel { Url = "https://a.com", LifecycleState = TabLifecycleState.Active, LastActivatedUtc = now.AddMinutes(-10) };
        var audio = new BrowserTabModel { Url = "https://youtube.com", LifecycleState = TabLifecycleState.Active, IsAudioPlaying = true, LastActivatedUtc = now.AddMinutes(-10) };
        var loading = new BrowserTabModel { Url = "https://b.com", LifecycleState = TabLifecycleState.Active, IsLoading = true, LastActivatedUtc = now.AddMinutes(-10) };

        var actions = TabLifecycleEvaluator.Evaluate(
            [active, audio, loading],
            new HashSet<Guid> { active.Id },
            new HashSet<Guid> { active.Id, audio.Id, loading.Id },
            now,
            new TabLifecyclePolicyOptions());

        Assert.Empty(actions);
    }

    [Fact]
    public void Evaluate_UnsavedFormInput_NeverAutoSuspendsOrDiscards()
    {
        var now = DateTimeOffset.UtcNow;
        var active = new BrowserTabModel { Url = "https://a.com", LifecycleState = TabLifecycleState.Active, LastActivatedUtc = now };
        var dirty = new BrowserTabModel
        {
            Url = "https://form.example",
            LifecycleState = TabLifecycleState.Active,
            HasUnsavedInputHint = true,
            LastActivatedUtc = now.AddHours(-2)
        };

        var actions = TabLifecycleEvaluator.Evaluate(
            [active, dirty],
            new HashSet<Guid> { active.Id },
            new HashSet<Guid> { active.Id, dirty.Id },
            now,
            new TabLifecyclePolicyOptions(MaxActiveLiveWebViews: 1));

        // May request low memory target level (scripts stay alive), but MUST NOT suspend or discard
        Assert.DoesNotContain(actions, a => a.TabId == dirty.Id &&
            a.Action is LifecycleActionKind.Suspend or LifecycleActionKind.DiscardAndRelease);
    }

    [Fact]
    public void Evaluate_ExceedingMaxLiveWebViews_DiscardsOldestEligibleTab()
    {
        var now = DateTimeOffset.UtcNow;
        var t1 = new BrowserTabModel { Url = "https://oldest.com", LifecycleState = TabLifecycleState.Suspended, LastActivatedUtc = now.AddMinutes(-30) };
        var t2 = new BrowserTabModel { Url = "https://newer.com", LifecycleState = TabLifecycleState.Active, LastActivatedUtc = now.AddMinutes(-2) };
        var t3 = new BrowserTabModel { Url = "https://active.com", LifecycleState = TabLifecycleState.Active, LastActivatedUtc = now };

        var actions = TabLifecycleEvaluator.Evaluate(
            [t1, t2, t3],
            new HashSet<Guid> { t3.Id },
            new HashSet<Guid> { t1.Id, t2.Id, t3.Id },
            now,
            new TabLifecyclePolicyOptions(MaxActiveLiveWebViews: 2));

        Assert.Contains(actions, a => a.TabId == t1.Id && a.Action == LifecycleActionKind.DiscardAndRelease);
        Assert.DoesNotContain(actions, a => a.TabId == t2.Id && a.Action == LifecycleActionKind.DiscardAndRelease);
    }

    [Fact]
    public void MemoryMetricsSnapshot_AggregatesHostAndWebViewRolesAccurately()
    {
        var entries = new List<ProcessMemoryEntry>
        {
            new(1, "MewBrowser", BrowserProcessRole.HostApplication, 120_000_000, 65_000_000),
            new(2, "msedgewebview2", BrowserProcessRole.WebViewBrowser, 45_000_000, 28_000_000),
            new(3, "msedgewebview2", BrowserProcessRole.WebViewRenderer, 80_000_000, 52_000_000),
            new(4, "msedgewebview2", BrowserProcessRole.WebViewGpu, 50_000_000, 31_000_000),
        };

        var snap = MemoryMetricsSnapshot.Build(entries, totalTabCount: 5, liveWebViewCount: 1, suspendedTabCount: 1, unloadedOrDiscardedCount: 3);

        Assert.Equal(65_000_000, snap.HostPrivateBytes);
        Assert.Equal(28_000_000 + 52_000_000 + 31_000_000, snap.TotalWebViewPrivateBytes);
        Assert.Equal(65_000_000 + 111_000_000, snap.AggregatePrivateBytes);
        Assert.Equal(1, snap.RendererProcessCount);
        Assert.Equal(3, snap.TotalWebViewProcessCount);
    }

    [Fact]
    public void Defaults_UseLowMemoryThresholdsOutOfTheBox()
    {
        var policy = new TabLifecyclePolicyOptions();
        Assert.Equal(20, policy.LowMemoryAfterSeconds);
        Assert.Equal(60, policy.SuspendAfterSeconds);
        Assert.Equal(4, policy.MaxActiveLiveWebViews);

        var settings = new Browser.Core.Core.BrowserSettings();
        Assert.Equal(60, settings.SuspensionTimeoutSeconds);
        Assert.Equal(4, settings.MaxActiveLiveWebViews);
    }
}
