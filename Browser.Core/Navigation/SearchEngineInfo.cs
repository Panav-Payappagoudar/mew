using System;
using System.Collections.Generic;
using System.Linq;

namespace Browser.Core.Navigation;

public sealed record SearchEngineInfo(
    string Id,
    string Name,
    string SearchUrlTemplate,
    string SuggestUrlTemplate)
{
    public string BuildSearchUrl(string query)
    {
        var encoded = Uri.EscapeDataString(query.Trim());
        return SearchUrlTemplate.Replace("{query}", encoded, StringComparison.Ordinal);
    }
}

public static class SearchEngineRegistry
{
    public static IReadOnlyList<SearchEngineInfo> BuiltInEngines { get; } =
    [
        new SearchEngineInfo(
            "google",
            "Google",
            "https://www.google.com/search?q={query}",
            "https://suggestqueries.google.com/complete/search?client=firefox&q={query}"),
        new SearchEngineInfo(
            "duckduckgo",
            "DuckDuckGo",
            "https://duckduckgo.com/?q={query}",
            "https://duckduckgo.com/ac/?q={query}&type=list"),
        new SearchEngineInfo(
            "bing",
            "Bing",
            "https://www.bing.com/search?q={query}",
            "https://api.bing.com/osjson.aspx?query={query}"),
        new SearchEngineInfo(
            "brave",
            "Brave Search",
            "https://search.brave.com/search?q={query}",
            ""),
        new SearchEngineInfo(
            "startpage",
            "Startpage",
            "https://www.startpage.com/do/search?query={query}",
            ""),
        new SearchEngineInfo(
            "kagi",
            "Kagi",
            "https://kagi.com/search?q={query}",
            "")
    ];

    public static SearchEngineInfo GetById(string? id, string? customTemplate = null)
    {
        if (string.Equals(id, "custom", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(customTemplate) &&
            customTemplate.Contains("{query}", StringComparison.Ordinal) &&
            (customTemplate.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             customTemplate.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
        {
            return new SearchEngineInfo("custom", "Custom", customTemplate.Trim(), "");
        }

        return BuiltInEngines.FirstOrDefault(e =>
                   string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
               ?? BuiltInEngines[0];
    }
}
