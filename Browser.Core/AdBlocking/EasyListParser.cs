using System;
using System.Collections.Generic;

namespace Browser.Core.AdBlocking;

public sealed record ParsedFilterRules(
    HashSet<string> BlockedDomains,
    HashSet<string> ThirdPartyOnlyDomains,
    HashSet<string> ExceptionDomains,
    List<PatternRule> PatternRules,
    List<CosmeticRule> CosmeticRules,
    int TotalRuleCount);

public sealed record PatternRule(
    string Substring,
    bool ThirdPartyOnly,
    BlockResourceType? RequiredType,
    string[]? IncludeDomains = null,
    string[]? ExcludeDomains = null);

public sealed record CosmeticRule(
    string? DomainScope,
    string Selector);

public static class EasyListParser
{
    public static ParsedFilterRules Parse(IEnumerable<string> lines)
    {
        var blockedDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var thirdPartyDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exceptionDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var patterns = new List<PatternRule>();
        var cosmetics = new List<CosmeticRule>();
        int count = 0;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) ||
                line.StartsWith('!') ||
                line.StartsWith('[') ||
                line.Contains("#@#", StringComparison.Ordinal) ||
                line.Contains("#?#", StringComparison.Ordinal) ||
                line.Contains("+js(", StringComparison.Ordinal))
            {
                continue;
            }

            // Cosmetic CSS rule: "##.ad-banner" or "example.com##.ad-banner"
            int cosmeticIdx = line.IndexOf("##", StringComparison.Ordinal);
            if (cosmeticIdx >= 0)
            {
                var domainsPart = line[..cosmeticIdx].Trim();
                var selector = line[(cosmeticIdx + 2)..].Trim();
                if (IsSafeCssSelector(selector))
                {
                    if (string.IsNullOrEmpty(domainsPart))
                    {
                        cosmetics.Add(new CosmeticRule(null, selector));
                        count++;
                    }
                    else
                    {
                        foreach (var dom in domainsPart.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var cleanDom = NormalizeDomain(dom);
                            if (!string.IsNullOrEmpty(cleanDom) && !dom.TrimStart().StartsWith('~'))
                            {
                                cosmetics.Add(new CosmeticRule(cleanDom, selector));
                                count++;
                            }
                        }
                    }
                }
                continue;
            }

            // Hosts format: "0.0.0.0 example.com" or "127.0.0.1 example.com"
            if (line.StartsWith("0.0.0.0 ", StringComparison.Ordinal) ||
                line.StartsWith("127.0.0.1 ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    var host = NormalizeDomain(parts[1]);
                    if (!string.IsNullOrEmpty(host) && host != "localhost")
                    {
                        blockedDomains.Add(host);
                        count++;
                    }
                }
                continue;
            }

            bool isException = line.StartsWith("@@", StringComparison.Ordinal);
            if (isException)
            {
                line = line[2..];
            }

            string patternPart = line;
            string? optionsPart = null;
            int dollarIdx = line.IndexOf('$');
            if (dollarIdx >= 0)
            {
                patternPart = line[..dollarIdx];
                optionsPart = line[(dollarIdx + 1)..];
            }

            bool thirdPartyOnly = false;
            BlockResourceType? requiredType = null;
            bool unsupportedOption = false;
            List<string>? includeDomains = null;
            List<string>? excludeDomains = null;

            if (!string.IsNullOrEmpty(optionsPart))
            {
                foreach (var opt in optionsPart.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmedOpt = opt.Trim().ToLowerInvariant();
                    switch (trimmedOpt)
                    {
                        case "third-party":
                        case "3p":
                            thirdPartyOnly = true;
                            break;
                        case "script":
                            requiredType = BlockResourceType.Script;
                            break;
                        case "image":
                            requiredType = BlockResourceType.Image;
                            break;
                        case "xmlhttprequest":
                        case "xhr":
                            requiredType = BlockResourceType.XhrOrFetch;
                            break;
                        case "ping":
                        case "beacon":
                            requiredType = BlockResourceType.Ping;
                            break;
                        case "media":
                            requiredType = BlockResourceType.Media;
                            break;
                        case "important":
                        case "all":
                            break;
                        default:
                            if (trimmedOpt.StartsWith("domain=", StringComparison.Ordinal))
                            {
                                var domainList = trimmedOpt["domain=".Length..];
                                foreach (var d in domainList.Split('|', StringSplitOptions.RemoveEmptyEntries))
                                {
                                    var item = d.Trim();
                                    if (item.StartsWith('~'))
                                    {
                                        var ex = NormalizeDomain(item[1..]);
                                        if (!string.IsNullOrEmpty(ex))
                                        {
                                            excludeDomains ??= [];
                                            excludeDomains.Add(ex);
                                        }
                                    }
                                    else
                                    {
                                        var inc = NormalizeDomain(item);
                                        if (!string.IsNullOrEmpty(inc))
                                        {
                                            includeDomains ??= [];
                                            includeDomains.Add(inc);
                                        }
                                    }
                                }
                            }
                            else if (trimmedOpt.StartsWith("csp=", StringComparison.Ordinal) ||
                                     trimmedOpt.StartsWith("redirect", StringComparison.Ordinal))
                            {
                                unsupportedOption = true;
                            }
                            break;
                    }
                }
            }

            if (unsupportedOption)
            {
                continue;
            }

            // Domain anchor rule without domain= scoping can go directly into fast O(labels) hash set
            if (patternPart.StartsWith("||", StringComparison.Ordinal) &&
                includeDomains is null &&
                excludeDomains is null)
            {
                var body = patternPart[2..];
                var caretIdx = body.IndexOf('^');
                var slashIdx = body.IndexOf('/');
                int endIdx = caretIdx >= 0 && slashIdx >= 0
                    ? Math.Min(caretIdx, slashIdx)
                    : Math.Max(caretIdx, slashIdx);

                if (endIdx < 0) endIdx = body.Length;

                var candidateDomain = NormalizeDomain(body[..endIdx]);
                bool hasPathAfter = endIdx < body.Length && body[endIdx] == '/' && body.Length > endIdx + 1;

                if (!string.IsNullOrEmpty(candidateDomain) && !candidateDomain.Contains('*') && !hasPathAfter)
                {
                    if (isException)
                    {
                        exceptionDomains.Add(candidateDomain);
                    }
                    else if (thirdPartyOnly)
                    {
                        thirdPartyDomains.Add(candidateDomain);
                    }
                    else
                    {
                        blockedDomains.Add(candidateDomain);
                    }
                    count++;
                    continue;
                }
            }

            if (!isException)
            {
                var cleanPattern = patternPart.Trim('*', '|', '^');
                if (cleanPattern.Length >= 5 && !cleanPattern.Contains('*'))
                {
                    patterns.Add(new PatternRule(
                        cleanPattern,
                        thirdPartyOnly,
                        requiredType,
                        includeDomains?.ToArray(),
                        excludeDomains?.ToArray()));
                    count++;
                }
            }
        }

        return new ParsedFilterRules(
            blockedDomains,
            thirdPartyDomains,
            exceptionDomains,
            patterns,
            cosmetics,
            count);
    }

    public static bool IsSafeCssSelector(string selector)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 120)
        {
            return false;
        }

        if (selector.Contains('{') || selector.Contains('}') ||
            selector.Contains('<') || selector.Contains('>') ||
            selector.Contains(';') || selector.Contains("url(", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains(":has(", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains(":-abp-", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static string NormalizeDomain(string raw)
    {
        var d = raw.Trim().TrimEnd('^', '/').ToLowerInvariant();
        if (d.StartsWith("www.", StringComparison.Ordinal))
        {
            d = d[4..];
        }
        return d.Contains('.') ? d : string.Empty;
    }
}
