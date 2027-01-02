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
        var cosmeticByDomain = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var globalCosmetics = new List<string>();

        foreach (var c in parsed.CosmeticRules)
        {
            if (string.IsNullOrEmpty(c.DomainScope))
            {
                globalCosmetics.Add(c.Selector);
            }
            else
            {
                if (!cosmeticByDomain.TryGetValue(c.DomainScope, out var list))
                {
                    list = [];
                    cosmeticByDomain[c.DomainScope] = list;
                }
                list.Add(c.Selector);
            }
        }

        _snapshot = new CompiledSnapshot(
            parsed.BlockedDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.ThirdPartyOnlyDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.ExceptionDomains.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            parsed.PatternRules.ToArray(),
            globalCosmetics.Distinct(StringComparer.Ordinal).Take(120).ToArray(),
            cosmeticByDomain.ToDictionary(kv => kv.Key, kv => kv.Value.Distinct(StringComparer.Ordinal).ToArray(), StringComparer.OrdinalIgnoreCase),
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

    public string BuildCosmeticHideCssForHost(string? documentHost)
    {
        if (string.IsNullOrWhiteSpace(documentHost) || IsSiteAllowlisted(documentHost))
        {
            return string.Empty;
        }

        var snap = _snapshot;
        var selectors = new List<string>(snap.GlobalCosmeticSelectors);

        var span = documentHost.AsSpan().Trim('.');
        while (!span.IsEmpty)
        {
            if (snap.DomainCosmeticSelectors.TryGetValue(span.ToString(), out var scoped))
            {
                selectors.AddRange(scoped);
            }
            int dot = span.IndexOf('.');
            if (dot < 0) break;
            span = span[(dot + 1)..];
        }

        if (selectors.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(", ", selectors.Distinct(StringComparer.Ordinal)) + " { display: none !important; }";
    }

    public BlockDecision Evaluate(BlockCheckContext ctx)
    {
        var snap = _snapshot;
        if (string.IsNullOrWhiteSpace(ctx.RequestHost))
        {
            return new BlockDecision(false);
        }

        if (!string.IsNullOrWhiteSpace(ctx.DocumentHost) &&
            MatchesAnyDomainSuffix(ctx.DocumentHost, _siteAllowlist))
        {
            return new BlockDecision(false);
        }

        if (MatchesAnyDomainSuffix(ctx.RequestHost, snap.ExceptionDomains))
        {
            return new BlockDecision(false);
        }

        bool isThirdParty = IsThirdParty(ctx.RequestHost, ctx.DocumentHost);

        if (TryMatchDomainSuffix(ctx.RequestHost, snap.BlockedDomains, out var matched))
        {
            return new BlockDecision(true, $"||{matched}^");
        }

        if (isThirdParty &&
            TryMatchDomainSuffix(ctx.RequestHost, snap.ThirdPartyDomains, out var matched3p))
        {
            return new BlockDecision(true, $"||{matched3p}^$third-party");
        }

        foreach (var pat in snap.PatternRules)
        {
            if (pat.ThirdPartyOnly && !isThirdParty) continue;
            if (pat.RequiredType is { } req && req != ctx.ResourceType) continue;
            if (!MatchesDomainScope(ctx.DocumentHost, pat.IncludeDomains, pat.ExcludeDomains)) continue;
            if (ctx.RequestUrl.Contains(pat.Substring, StringComparison.OrdinalIgnoreCase))
            {
                return new BlockDecision(true, pat.Substring);
            }
        }

        return new BlockDecision(false);
    }

    private static bool MatchesDomainScope(string? documentHost, string[]? includeDomains, string[]? excludeDomains)
    {
        if (excludeDomains is { Length: > 0 } && !string.IsNullOrWhiteSpace(documentHost))
        {
            foreach (var ex in excludeDomains)
            {
                if (HostMatchesSuffix(documentHost, ex)) return false;
            }
        }

        if (includeDomains is { Length: > 0 })
        {
            if (string.IsNullOrWhiteSpace(documentHost)) return false;
            foreach (var inc in includeDomains)
            {
                if (HostMatchesSuffix(documentHost, inc)) return true;
            }
            return false;
        }

        return true;
    }

    private static bool HostMatchesSuffix(string host, string suffix)
        => string.Equals(host, suffix, StringComparison.OrdinalIgnoreCase) ||
           (host.Length > suffix.Length &&
            host[host.Length - suffix.Length - 1] == '.' &&
            host.AsSpan(host.Length - suffix.Length).Equals(suffix, StringComparison.OrdinalIgnoreCase));

    public static bool IsThirdParty(string requestHost, string? documentHost)
    {
        if (string.IsNullOrWhiteSpace(documentHost))
        {
            return false;
        }

        var reqRoot = GetRegistrableDomainSpan(requestHost.AsSpan());
        var docRoot = GetRegistrableDomainSpan(documentHost.AsSpan());
        return !reqRoot.Equals(docRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> GetRegistrableDomainSpan(ReadOnlySpan<char> host)
    {
        var clean = host.Trim('.');
        int lastDot = clean.LastIndexOf('.');
        if (lastDot < 0) return clean;

        int prevDot = clean[..lastDot].LastIndexOf('.');
        if (prevDot < 0) return clean;

        var tld = clean[(lastDot + 1)..];
        var second = clean[(prevDot + 1)..lastDot];
        if (tld.Length == 2 &&
            (second.Equals("co", StringComparison.OrdinalIgnoreCase) ||
             second.Equals("com", StringComparison.OrdinalIgnoreCase) ||
             second.Equals("org", StringComparison.OrdinalIgnoreCase) ||
             second.Equals("net", StringComparison.OrdinalIgnoreCase) ||
             second.Equals("gov", StringComparison.OrdinalIgnoreCase) ||
             second.Equals("edu", StringComparison.OrdinalIgnoreCase)))
        {
            int thirdDot = clean[..prevDot].LastIndexOf('.');
            return thirdDot < 0 ? clean : clean[(thirdDot + 1)..];
        }

        return clean[(prevDot + 1)..];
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
        if (set.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup))
        {
            while (!span.IsEmpty)
            {
                if (lookup.TryGetValue(span, out var actualMatch))
                {
                    matched = actualMatch;
                    return true;
                }

                int dot = span.IndexOf('.');
                if (dot < 0) break;
                span = span[(dot + 1)..];
            }

            matched = string.Empty;
            return false;
        }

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
        string[] GlobalCosmeticSelectors,
        Dictionary<string, string[]> DomainCosmeticSelectors,
        int RuleCount)
    {
        public static readonly CompiledSnapshot Empty = new(
            FrozenSet<string>.Empty,
            FrozenSet<string>.Empty,
            FrozenSet<string>.Empty,
            [],
            [],
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase),
            0);
    }
}
