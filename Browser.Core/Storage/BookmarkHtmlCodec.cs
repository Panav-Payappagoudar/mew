using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Browser.Core.Storage;

public sealed record ParsedHtmlBookmark(
    string Title,
    string Url,
    string Folder,
    bool ShowOnBar);

public static partial class BookmarkHtmlCodec
{
    [GeneratedRegex(@"<\s*(/?DL|H3|A)\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"HREF\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HrefAttrRegex();

    [GeneratedRegex(@"PERSONAL_TOOLBAR_FOLDER\s*=\s*""true""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ToolbarFolderAttrRegex();

    public static string ExportHtml(IEnumerable<BookmarkEntry> bookmarks)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        sb.AppendLine("<TITLE>Bookmarks</TITLE>");
        sb.AppendLine("<H1>Bookmarks</H1>");
        sb.AppendLine("<DL><p>");

        var byFolder = new SortedDictionary<string, List<BookmarkEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var bm in bookmarks)
        {
            var folder = string.IsNullOrWhiteSpace(bm.Folder) ? "Bookmarks" : bm.Folder.Trim();
            if (!byFolder.TryGetValue(folder, out var list))
            {
                list = [];
                byFolder[folder] = list;
            }
            list.Add(bm);
        }

        foreach (var (folder, items) in byFolder)
        {
            bool isBar = folder.Equals("Bookmarks Bar", StringComparison.OrdinalIgnoreCase);
            var attr = isBar ? " PERSONAL_TOOLBAR_FOLDER=\"true\"" : string.Empty;
            sb.AppendLine($"    <DT><H3{attr}>{WebUtility.HtmlEncode(folder)}</H3>");
            sb.AppendLine("    <DL><p>");
            foreach (var item in items)
            {
                var unix = Math.Max(0, item.CreatedUtc.ToUnixTimeSeconds());
                var iconAttr = !string.IsNullOrWhiteSpace(item.FaviconUrl) &&
                               Uri.TryCreate(item.FaviconUrl, UriKind.Absolute, out _)
                    ? $" ICON=\"{WebUtility.HtmlEncode(item.FaviconUrl)}\""
                    : string.Empty;
                sb.AppendLine($"        <DT><A HREF=\"{WebUtility.HtmlEncode(item.Url)}\" ADD_DATE=\"{unix}\"{iconAttr}>{WebUtility.HtmlEncode(item.Title)}</A>");
            }
            sb.AppendLine("    </DL><p>");
        }

        sb.AppendLine("</DL><p>");
        return sb.ToString();
    }

    public static IReadOnlyList<ParsedHtmlBookmark> ImportHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var results = new List<ParsedHtmlBookmark>();
        var folderStack = new Stack<(string Name, bool IsBar)>();
        string? pendingFolder = null;
        bool pendingFolderIsBar = false;

        var matches = TagRegex().Matches(html);
        for (int i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var tag = m.Groups[1].Value.ToUpperInvariant();
            var attrs = m.Groups[2].Value;

            if (tag == "DL")
            {
                if (pendingFolder is not null)
                {
                    folderStack.Push((pendingFolder, pendingFolderIsBar));
                    pendingFolder = null;
                    pendingFolderIsBar = false;
                }
            }
            else if (tag == "/DL")
            {
                if (folderStack.Count > 0)
                {
                    folderStack.Pop();
                }
                pendingFolder = null;
            }
            else if (tag == "H3")
            {
                int contentStart = m.Index + m.Length;
                int closeIdx = html.IndexOf("</H3>", contentStart, StringComparison.OrdinalIgnoreCase);
                if (closeIdx > contentStart)
                {
                    var name = WebUtility.HtmlDecode(StripTags(html[contentStart..closeIdx])).Trim();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        pendingFolder = name;
                        pendingFolderIsBar = ToolbarFolderAttrRegex().IsMatch(attrs) ||
                                             name.Equals("Bookmarks Bar", StringComparison.OrdinalIgnoreCase) ||
                                             name.Equals("Bookmarks toolbar", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            else if (tag == "A")
            {
                var hrefMatch = HrefAttrRegex().Match(attrs);
                if (!hrefMatch.Success) continue;

                var rawUrl = WebUtility.HtmlDecode(hrefMatch.Groups[1].Value).Trim();
                if (!IsSafeBookmarkUrl(rawUrl)) continue;

                int contentStart = m.Index + m.Length;
                int closeIdx = html.IndexOf("</A>", contentStart, StringComparison.OrdinalIgnoreCase);
                var rawTitle = closeIdx > contentStart
                    ? WebUtility.HtmlDecode(StripTags(html[contentStart..closeIdx])).Trim()
                    : rawUrl;
                if (string.IsNullOrWhiteSpace(rawTitle))
                {
                    rawTitle = rawUrl;
                }

                string folderPath = BuildFolderPath(folderStack);
                bool onBar = false;
                foreach (var entry in folderStack)
                {
                    if (entry.IsBar)
                    {
                        onBar = true;
                        break;
                    }
                }

                results.Add(new ParsedHtmlBookmark(rawTitle, rawUrl, folderPath, onBar));
            }
        }

        return results;
    }

    private static string BuildFolderPath(Stack<(string Name, bool IsBar)> stack)
    {
        if (stack.Count == 0)
        {
            return "Bookmarks";
        }

        var parts = new List<string>(stack.Count);
        foreach (var entry in stack)
        {
            parts.Add(entry.Name);
        }
        parts.Reverse();
        return string.Join('/', parts);
    }

    private static bool IsSafeBookmarkUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        return uri.Scheme is "http" or "https" or "file";
    }

    private static string StripTags(string text)
        => Regex.Replace(text, "<.*?>", string.Empty);
}
