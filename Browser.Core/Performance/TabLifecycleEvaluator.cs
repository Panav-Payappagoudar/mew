using System;
using System.Collections.Generic;
using System.Linq;
using Browser.Core.Tabs;

namespace Browser.Core.Performance;

public enum LifecycleActionKind
{
    None,
    DemoteToLowMemory,
    Suspend,
    DiscardAndRelease
}

public sealed record LifecycleRecommendation(
    Guid TabId,
    LifecycleActionKind Action,
    string Reason);

public sealed record TabLifecyclePolicyOptions(
    bool AutoSuspendEnabled = true,
    int LowMemoryAfterSeconds = 30,
    int SuspendAfterSeconds = 300,
    int MaxActiveLiveWebViews = 8,
    bool ProtectPinnedTabsFromDiscard = true,
    bool ProtectPinnedTabsFromSuspend = false);

public static class TabLifecycleEvaluator
{
    public static IReadOnlyList<LifecycleRecommendation> Evaluate(
        IReadOnlyList<BrowserTabModel> tabs,
        IReadOnlySet<Guid> visibleTabIds,
        IReadOnlySet<Guid> liveHostTabIds,
        DateTimeOffset nowUtc,
        TabLifecyclePolicyOptions options)
    {
        var actions = new List<LifecycleRecommendation>();
        if (!options.AutoSuspendEnabled)
        {
            return actions;
        }

        // First evaluate low-memory and suspension transitions for live background tabs
        var liveCandidatesForDiscard = new List<BrowserTabModel>();

        foreach (var tab in tabs)
        {
            if (!liveHostTabIds.Contains(tab.Id))
            {
                continue;
            }

            if (visibleTabIds.Contains(tab.Id))
            {
                continue;
            }

            if (tab.IsLoading || tab.IsAudioPlaying || tab.IsBlankStartPage)
            {
                continue;
            }

            var idleSeconds = (nowUtc - tab.LastActivatedUtc).TotalSeconds;

            if (tab.LifecycleState == TabLifecycleState.Active &&
                idleSeconds >= options.LowMemoryAfterSeconds)
            {
                actions.Add(new LifecycleRecommendation(
                    tab.Id,
                    LifecycleActionKind.DemoteToLowMemory,
                    $"Idle for {idleSeconds:F0}s"));
            }

            bool canSuspend = !tab.IsPinned || !options.ProtectPinnedTabsFromSuspend;
            if (canSuspend &&
                tab.LifecycleState is TabLifecycleState.Active or TabLifecycleState.LowMemory &&
                idleSeconds >= options.SuspendAfterSeconds &&
                !tab.HasUnsavedInputHint)
            {
                actions.Add(new LifecycleRecommendation(
                    tab.Id,
                    LifecycleActionKind.Suspend,
                    $"Background idle for {idleSeconds:F0}s"));
            }

            bool canDiscard = (!tab.IsPinned || !options.ProtectPinnedTabsFromDiscard) &&
                              !tab.HasUnsavedInputHint;
            if (canDiscard)
            {
                liveCandidatesForDiscard.Add(tab);
            }
        }

        // Enforce MaxActiveLiveWebViews cap by reclaiming least-recently-used eligible background tabs
        int excess = liveHostTabIds.Count - options.MaxActiveLiveWebViews;
        if (excess > 0)
        {
            var lruOrder = liveCandidatesForDiscard
                .OrderBy(t => t.LastActivatedUtc)
                .Take(excess);

            foreach (var tab in lruOrder)
            {
                // Replace any pending suspend with DiscardAndRelease
                actions.RemoveAll(a => a.TabId == tab.Id);
                actions.Add(new LifecycleRecommendation(
                    tab.Id,
                    LifecycleActionKind.DiscardAndRelease,
                    $"Exceeded live WebView cap ({options.MaxActiveLiveWebViews})"));
            }
        }

        return actions;
    }
}
