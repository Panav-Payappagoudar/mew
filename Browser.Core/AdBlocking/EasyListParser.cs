using System;
using System.Collections.Generic;

namespace Browser.Core.AdBlocking;

public sealed record ParsedFilterRules(
    HashSet<string> BlockedDomains,
    HashSet<string> ThirdPartyOnlyDomains,
    HashSet<string> ExceptionDomains,
    List<PatternRule> PatternRules,
    int TotalRuleCount);

public sealed record PatternRule(
    string Substring,
    bool ThirdPartyOnly,
    BlockResourceType? RequiredType);

public static class EasyListParser
{
    public static ParsedFilterRules Parse(IEnumerable<string> lines)
    {
        var blockedDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var thirdPartyDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exceptionDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var patterns = new List<PatternRule>();
        int count = 0;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) ||
                line.StartsWith('!') ||
                line.StartsWith('[') ||
                line.Contains("##", StringComparison.Ordinal) ||
                line.Contains("#@#", StringComparison.Ordinal) ||
                line.Contains("#?#", StringComparison.Ordinal))
            {
                // Skip comments, metadata headers, and cosmetic CSS/scriptlet rules (not executed in network layer)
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

            // Split options after '$'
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
                            if (trimmedOpt.StartsWith("domain=", StringComparison.Ordinal) ||
                                trimmedOpt.StartsWith("csp=", StringComparison.Ordinal) ||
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

            // Domain anchor rule: ||example.com^
            if (patternPart.StartsWith("||", StringComparison.Ordinal))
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

            // Fallback clean substring rule
            if (!isException)
            {
                var cleanPattern = patternPart.Trim('*', '|', '^');
                if (cleanPattern.Length >= 5 && !cleanPattern.Contains('*'))
                {
                    patterns.Add(new PatternRule(cleanPattern, thirdPartyOnly, requiredType));
                    count++;
                }
            }
        }

        return new ParsedFilterRules(blockedDomains, thirdPartyDomains, exceptionDomains, patterns, count);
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
