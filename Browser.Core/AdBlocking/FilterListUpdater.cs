using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Storage;

namespace Browser.Core.AdBlocking;

public sealed class FilterListUpdater
{
    private readonly AdBlockStore _store;
    private readonly FilterEngine _engine;
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public FilterListUpdater(AdBlockStore store, FilterEngine engine)
    {
        _store = store;
        _engine = engine;
    }

    public void InitializeFromCacheOrBuiltIn()
    {
        var allowlist = _store.GetAllowlist();
        var lists = _store.GetFilterLists();

        var combinedLines = new List<string>(DefaultTrackerRules.BuiltInLines);
        bool hasDefaultSub = false;

        foreach (var sub in lists)
        {
            if (sub.Id == DefaultTrackerRules.DefaultSubscriptionId)
            {
                hasDefaultSub = true;
            }

            if (sub.IsEnabled && !string.IsNullOrWhiteSpace(sub.CachedRules))
            {
                combinedLines.AddRange(sub.CachedRules.Split('\n'));
            }
        }

        if (!hasDefaultSub)
        {
            _store.UpsertFilterList(new FilterListSubscription(
                DefaultTrackerRules.DefaultSubscriptionId,
                "Mew Built-In Trackers",
                DefaultTrackerRules.PeterLoweListUrl,
                true,
                DefaultTrackerRules.BuiltInLines.Length,
                DateTimeOffset.UtcNow,
                null));
        }

        _engine.LoadRules(combinedLines, allowlist);
    }

    public async Task<int> UpdateFilterListAsync(string sourceUrl, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Filter list URLs must use HTTPS.", nameof(sourceUrl));
        }

        using var resp = await SharedHttpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength > 10 * 1024 * 1024)
        {
            throw new InvalidOperationException("Filter list exceeds maximum 10 MB size limit.");
        }

        var content = await resp.Content.ReadAsStringAsync(cancellationToken);
        if (content.Length > 10 * 1024 * 1024)
        {
            throw new InvalidOperationException("Filter list exceeds maximum 10 MB size limit.");
        }

        var lines = content.Split('\n');
        var parsed = EasyListParser.Parse(lines);

        _store.UpsertFilterList(new FilterListSubscription(
            "community-trackers",
            "Community Ad & Tracker List",
            sourceUrl,
            true,
            parsed.TotalRuleCount,
            DateTimeOffset.UtcNow,
            content));

        InitializeFromCacheOrBuiltIn();
        return _engine.RuleCount;
    }
}
