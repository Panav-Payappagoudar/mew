using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace Browser.Core.AdBlocking;

public sealed class FilterEngine
{
    private volatile CompiledSnapshot _snapshot = CompiledSnapshot.Empty;
    private volatile FrozenSet<string> _siteAllowlist = FrozenSet<string>.Empty;

    public int RuleCount => _snapshot.RuleCount;
    public IReadOnlyCollection<string> AllowlistedDomains => _siteAllowlist;

    public void LoadRules(IEnumerable<string> lines, IEnumerable<string>? allowlistedSites = null)
    {
        var parsed = EasyListParser.Parse(lines);
        _snapshot = new CompiledSnapshot(
            parsed.BlockedDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.ThirdPartyOnlyDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.ExceptionDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.PatternRules.ToArray(),
            parsed.TotalRuleCount);

        if (allowlistedSites is not null)
        {
            SetAllowlist(allowlistedSites);
        }
    }

    public void SetAllowlist(IEnumerable<string> domains)
    {
        _siteAllowlist = domains
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim().ToLowerInvariant())
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool IsSiteAllowlisted(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return MatchesAnyDomainSuffix(host, _siteAllowlist);
    }

    public BlockDecision Evaluate(BlockCheckContext ctx)
    {
        var snap = _snapshot;
        if (string.IsNullOrWhiteSpace(ctx.RequestHost))
        {
            return new BlockDecision(false);
        }

        // 1. Respect user per-site allowlist on the top-level document host
        if (!string.IsNullOrWhiteSpace(ctx.DocumentHost) &&
            MatchesAnyDomainSuffix(ctx.DocumentHost, _siteAllowlist))
        {
            return new BlockDecision(false);
        }

        // 2. Respect filter exception rules
        if (MatchesAnyDomainSuffix(ctx.RequestHost, snap.ExceptionDomains))
        {
            return new BlockDecision(false);
        }

        bool isThirdParty = IsThirdParty(ctx.RequestHost, ctx.DocumentHost);

        // 3. Domain-anchored rules (all requests)
        if (TryMatchDomainSuffix(ctx.RequestHost, snap.BlockedDomains, out var matched))
        {
            return new BlockDecision(true, $"||{matched}^");
        }

        // 4. Third-party domain-anchored rules
        if (isThirdParty &&
            TryMatchDomainSuffix(ctx.RequestHost, snap.ThirdPartyDomains, out var matched3p))
        {
            return new BlockDecision(true, $"||{matched3p}^$third-party");
        }

        // 5. Substring/pattern rules
        foreach (var pat in snap.PatternRules)
        {
            if (pat.ThirdPartyOnly && !isThirdParty) continue;
            if (pat.RequiredType is { } req && req != ctx.ResourceType) continue;
            if (ctx.RequestUrl.Contains(pat.Substring, StringComparison.OrdinalIgnoreCase))
            {
                return new BlockDecision(true, pat.Substring);
            }
        }

        return new BlockDecision(false);
    }

    public static bool IsThirdParty(string requestHost, string? documentHost)
    {
        if (string.IsNullOrWhiteSpace(documentHost))
        {
            return false;
        }

        var reqRoot = GetRegistrableDomainApprox(requestHost);
        var docRoot = GetRegistrableDomainApprox(documentHost);
        return !string.Equals(reqRoot, docRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetRegistrableDomainApprox(string host)
    {
        var clean = host.Trim('.').ToLowerInvariant();
        var parts = clean.Split('.');
        if (parts.Length <= 2) return clean;

        // Handle common 2-part ccTLD suffixes like .co.uk, .com.au
        if (parts[^1].Length == 2 && parts[^2] is "co" or "com" or "org" or "net" or "gov" or "edu" && parts.Length >= 3)
        {
            return $"{parts[^3]}.{parts[^2]}.{parts[^1]}";
        }

        return $"{parts[^2]}.{parts[^1]}";
    }

    private static bool MatchesAnyDomainSuffix(string host, FrozenSet<string> set)
        => TryMatchDomainSuffix(host, set, out _);

    private static bool TryMatchDomainSuffix(string host, FrozenSet<string> set, out string matched)
    {
        if (set.Count == 0)
        {
            matched = string.Empty;
            return false;
        }

        var span = host.AsSpan().Trim('.');
        while (!span.IsEmpty)
        {
            var candidate = span.ToString();
            if (set.Contains(candidate))
            {
                matched = candidate;
                return true;
            }

            int dot = span.IndexOf('.');
            if (dot < 0) break;
            span = span[(dot + 1)..];
        }

        matched = string.Empty;
        return false;
    }

    private sealed record CompiledSnapshot(
        FrozenSet<string> BlockedDomains,
        FrozenSet<string> ThirdPartyDomains,
        FrozenSet<string> ExceptionDomains,
        PatternRule[] PatternRules,
        int RuleCount)
    {
        public static readonly CompiledSnapshot Empty = new(
            FrozenSet<string>.Empty,
            FrozenSet<string>.Empty,
            FrozenSet<string>.Empty,
            [],
            0);
    }
}
