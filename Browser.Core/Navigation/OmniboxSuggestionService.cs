using System;
using System.Collections.Generic;
using System.Linq;
using Browser.Core.Storage;
using Browser.Core.Tabs;

namespace Browser.Core.Navigation;

public enum SuggestionKind
{
    OpenTab,
    Bookmark,
    History,
    SearchOrUrl
}

public sealed record OmniboxSuggestion(
    SuggestionKind Kind,
    string Title,
    string Url,
    string Subtitle,
    Guid? TabId = null,
    Guid? WindowId = null);

public sealed class OmniboxSuggestionService
{
    private readonly ITabManager _tabManager;
    private readonly BookmarkStore _bookmarks;
    private readonly HistoryStore _history;
    private readonly Func<string, IReadOnlyList<OmniboxSuggestion>>? _externalTabsProvider;

    public OmniboxSuggestionService(
        ITabManager tabManager,
        BookmarkStore bookmarks,
        HistoryStore history,
        Func<string, IReadOnlyList<OmniboxSuggestion>>? externalTabsProvider = null)
    {
        _tabManager = tabManager;
        _bookmarks = bookmarks;
        _history = history;
        _externalTabsProvider = externalTabsProvider;
    }

    public IReadOnlyList<OmniboxSuggestion> GetSuggestions(
        string? input,
        SearchEngineInfo searchEngine,
        bool preferHttps,
        int maxResults = 7)
    {
        var results = new List<OmniboxSuggestion>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var query = input?.Trim() ?? string.Empty;

        if (TryExtractScopeFilter(query, out var scope, out var scopedQuery))
        {
            if (scope == "tabs")
            {
                AddOpenTabSuggestions(results, seenUrls, scopedQuery, maxResults);
            }
            else if (scope == "bookmarks")
            {
                AddBookmarkSuggestions(results, seenUrls, scopedQuery, maxResults);
            }
            else if (scope == "history")
            {
                AddHistorySuggestions(results, seenUrls, scopedQuery, maxResults);
            }
            return results;
        }

        var matchQuery = query.StartsWith("?", StringComparison.Ordinal)
            ? query[1..].TrimStart()
            : query;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var parsed = AddressInputParser.Parse(query, searchEngine, preferHttps);
            if (parsed.Kind != ParsedInputKind.Empty)
            {
                var label = parsed.Kind == ParsedInputKind.DirectUrl
                    ? $"Navigate to {parsed.TargetUri}"
                    : $"Search {searchEngine.Name} for \"{matchQuery}\"";

                results.Add(new OmniboxSuggestion(
                    SuggestionKind.SearchOrUrl,
                    matchQuery,
                    parsed.TargetUri,
                    label));
            }
        }

        AddOpenTabSuggestions(results, seenUrls, matchQuery, maxResults);
        if (results.Count < maxResults)
        {
            AddBookmarkSuggestions(results, seenUrls, matchQuery, maxResults);
        }
        if (results.Count < maxResults)
        {
            AddHistorySuggestions(results, seenUrls, matchQuery, maxResults);
        }

        return results;
    }

    private void AddOpenTabSuggestions(
        List<OmniboxSuggestion> results,
        HashSet<string> seenUrls,
        string matchQuery,
        int maxResults)
    {
        foreach (var tab in _tabManager.Tabs)
        {
            if (tab.IsBlankStartPage) continue;
            if (string.IsNullOrEmpty(matchQuery) ||
                tab.Title.Contains(matchQuery, StringComparison.OrdinalIgnoreCase) ||
                tab.Url.Contains(matchQuery, StringComparison.OrdinalIgnoreCase))
            {
                if (seenUrls.Add(tab.Url))
                {
                    results.Add(new OmniboxSuggestion(
                        SuggestionKind.OpenTab,
                        tab.Title,
                        tab.Url,
                        "Switch to open tab",
                        tab.Id));
                }
            }
            if (results.Count >= maxResults) return;
        }

        if (_externalTabsProvider is not null)
        {
            foreach (var ext in _externalTabsProvider(matchQuery))
            {
                if (seenUrls.Add($"win:{ext.WindowId}:{ext.TabId}"))
                {
                    results.Add(ext);
                }
                if (results.Count >= maxResults) return;
            }
        }
    }

    private void AddBookmarkSuggestions(
        List<OmniboxSuggestion> results,
        HashSet<string> seenUrls,
        string matchQuery,
        int maxResults)
    {
        foreach (var b in _bookmarks.GetAll(matchQuery))
        {
            if (seenUrls.Add(b.Url))
            {
                results.Add(new OmniboxSuggestion(
                    SuggestionKind.Bookmark,
                    b.Title,
                    b.Url,
                    $"Bookmark · {b.Folder}"));
            }
            if (results.Count >= maxResults) return;
        }
    }

    private void AddHistorySuggestions(
        List<OmniboxSuggestion> results,
        HashSet<string> seenUrls,
        string matchQuery,
        int maxResults)
    {
        foreach (var h in _history.Search(matchQuery, 15))
        {
            if (seenUrls.Add(h.Url))
            {
                results.Add(new OmniboxSuggestion(
                    SuggestionKind.History,
                    h.Title,
                    h.Url,
                    $"History · {h.VisitCount} visit{(h.VisitCount == 1 ? "" : "s")}"));
            }
            if (results.Count >= maxResults) return;
        }
    }

    private static bool TryExtractScopeFilter(string trimmed, out string scope, out string term)
    {
        scope = string.Empty;
        term = string.Empty;

        if (!trimmed.StartsWith("@", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = trimmed.Split(' ', 2, StringSplitOptions.TrimEntries);
        var token = parts[0].ToLowerInvariant();
        term = parts.Length > 1 ? parts[1] : string.Empty;

        scope = token switch
        {
            "@tabs" or "@t" => "tabs",
            "@bookmarks" or "@b" => "bookmarks",
            "@history" or "@h" => "history",
            _ => string.Empty
        };

        return scope.Length > 0;
    }
}
