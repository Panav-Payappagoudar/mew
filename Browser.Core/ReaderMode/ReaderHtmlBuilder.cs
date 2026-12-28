using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Browser.Core.ReaderMode;

public sealed class ExtractedArticle
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("byline")]
    public string Byline { get; set; } = string.Empty;

    [JsonPropertyName("siteName")]
    public string SiteName { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("blocks")]
    public List<ArticleBlock> Blocks { get; set; } = [];
}

public sealed class ArticleBlock
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    public string? Text { get; set; }

    [JsonPropertyName("src")]
    public string? Src { get; set; }

    [JsonPropertyName("alt")]
    public string? Alt { get; set; }

    [JsonPropertyName("items")]
    public List<string>? Items { get; set; }
}

public static class ReaderHtmlBuilder
{
    public static ExtractedArticle? ParseExtractedJson(string? rawScriptResult)
    {
        if (string.IsNullOrWhiteSpace(rawScriptResult) || rawScriptResult == "null")
        {
            return null;
        }

        try
        {
            // ExecuteScriptAsync returns a JSON-encoded string when the script returns a string
            var unescaped = rawScriptResult.StartsWith('"')
                ? JsonSerializer.Deserialize<string>(rawScriptResult)
                : rawScriptResult;

            if (string.IsNullOrWhiteSpace(unescaped))
            {
                return null;
            }

            return JsonSerializer.Deserialize<ExtractedArticle>(unescaped);
        }
        catch
        {
            return null;
        }
    }

    public static string BuildReaderHtml(
        ExtractedArticle article,
        double fontSizePx = 18.0,
        bool darkTheme = true)
    {
        var bg = darkTheme ? "#121418" : "#FAF9F6";
        var fg = darkTheme ? "#E5E9F0" : "#1D2026";
        var muted = darkTheme ? "#8B93A1" : "#5D6470";
        var border = darkTheme ? "#272B34" : "#E2E4E9";
        var codeBg = darkTheme ? "#1A1D24" : "#F0F2F5";
        var clampedFont = Math.Clamp(fontSizePx, 13.0, 28.0);

        var sb = new StringBuilder();
        sb.Append(
            $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <title>{{Enc(article.Title)}}</title>
            <style>
              :root { color-scheme: {{(darkTheme ? "dark" : "light")}}; }
              body {
                margin: 0;
                padding: 48px 24px 88px;
                background: {{bg}};
                color: {{fg}};
                font-family: "Georgia", "Charter", "Segoe UI", serif;
                font-size: {{clampedFont.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}}px;
                line-height: 1.72;
                -webkit-font-smoothing: antialiased;
              }
              main {
                max-width: 680px;
                margin: 0 auto;
              }
              .meta {
                font-family: "Segoe UI", system-ui, sans-serif;
                font-size: 13px;
                color: {{muted}};
                margin-bottom: 10px;
                letter-spacing: 0.02em;
              }
              h1.article-title {
                font-family: "Segoe UI", system-ui, sans-serif;
                font-size: 1.85em;
                line-height: 1.24;
                font-weight: 650;
                margin: 0 0 12px;
                letter-spacing: -0.015em;
              }
              .byline {
                font-family: "Segoe UI", system-ui, sans-serif;
                font-size: 13px;
                color: {{muted}};
                padding-bottom: 22px;
                margin-bottom: 28px;
                border-bottom: 1px solid {{border}};
              }
              h1, h2, h3, h4 {
                font-family: "Segoe UI", system-ui, sans-serif;
                line-height: 1.32;
                margin: 1.5em 0 0.55em;
              }
              p { margin: 0 0 1.15em; }
              blockquote {
                margin: 1.3em 0;
                padding: 4px 0 4px 18px;
                border-left: 3px solid {{border}};
                color: {{muted}};
              }
              pre {
                background: {{codeBg}};
                border: 1px solid {{border}};
                border-radius: 6px;
                padding: 14px 16px;
                overflow-x: auto;
                font-family: "Cascadia Code", "Consolas", monospace;
                font-size: 0.82em;
                line-height: 1.5;
              }
              ul, ol { margin: 0 0 1.2em; padding-left: 1.4em; }
              li { margin-bottom: 0.4em; }
              img {
                display: block;
                max-width: 100%;
                height: auto;
                margin: 1.4em auto;
                border-radius: 6px;
              }
              figcaption {
                font-family: "Segoe UI", system-ui, sans-serif;
                font-size: 12px;
                color: {{muted}};
                text-align: center;
                margin-top: -0.8em;
                margin-bottom: 1.4em;
              }
            </style>
            </head>
            <body>
            <main>
            """);

        if (!string.IsNullOrWhiteSpace(article.SiteName))
        {
            sb.Append($"<div class=\"meta\">{Enc(article.SiteName)}</div>");
        }

        sb.Append($"<h1 class=\"article-title\">{Enc(article.Title)}</h1>");

        if (!string.IsNullOrWhiteSpace(article.Byline))
        {
            sb.Append($"<div class=\"byline\">By {Enc(article.Byline)}</div>");
        }
        else
        {
            sb.Append("<div class=\"byline\">Reader Mode</div>");
        }

        foreach (var block in article.Blocks)
        {
            switch (block.Type)
            {
                case "h1":
                case "h2":
                case "h3":
                case "h4":
                    if (!string.IsNullOrWhiteSpace(block.Text) &&
                        !string.Equals(block.Text, article.Title, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append($"<{block.Type}>{Enc(block.Text)}</{block.Type}>");
                    }
                    break;
                case "p":
                    if (!string.IsNullOrWhiteSpace(block.Text))
                        sb.Append($"<p>{Enc(block.Text)}</p>");
                    break;
                case "blockquote":
                    if (!string.IsNullOrWhiteSpace(block.Text))
                        sb.Append($"<blockquote>{Enc(block.Text)}</blockquote>");
                    break;
                case "pre":
                    if (!string.IsNullOrWhiteSpace(block.Text))
                        sb.Append($"<pre><code>{Enc(block.Text)}</code></pre>");
                    break;
                case "ul":
                case "ol":
                    if (block.Items is { Count: > 0 })
                    {
                        sb.Append($"<{block.Type}>");
                        foreach (var item in block.Items)
                        {
                            sb.Append($"<li>{Enc(item)}</li>");
                        }
                        sb.Append($"</{block.Type}>");
                    }
                    break;
                case "img":
                    if (IsSafeImageUrl(block.Src))
                    {
                        sb.Append($"<img src=\"{Enc(block.Src!)}\" alt=\"{Enc(block.Alt ?? string.Empty)}\" loading=\"lazy\" />");
                        if (!string.IsNullOrWhiteSpace(block.Alt))
                        {
                            sb.Append($"<figcaption>{Enc(block.Alt)}</figcaption>");
                        }
                    }
                    break;
            }
        }

        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    private static bool IsSafeImageUrl(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return false;
        return Uri.TryCreate(src, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
