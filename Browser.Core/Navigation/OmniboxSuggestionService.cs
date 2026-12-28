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
    Guid? TabId = null);

public sealed class OmniboxSuggestionService
{
    private readonly ITabManager _tabManager;
    private readonly BookmarkStore _bookmarks;
    private readonly HistoryStore _history;

    public OmniboxSuggestionService(
        ITabManager tabManager,
        BookmarkStore bookmarks,
        HistoryStore history)
    {
        _tabManager = tabManager;
        _bookmarks = bookmarks;
        _history = history;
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

        // Open tabs match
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
            if (results.Count >= maxResults) break;
        }

        // Bookmarks match
        if (results.Count < maxResults)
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
                if (results.Count >= maxResults) break;
            }
        }

        // History match
        if (results.Count < maxResults)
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
                if (results.Count >= maxResults) break;
            }
        }

        return results;
    }
}
