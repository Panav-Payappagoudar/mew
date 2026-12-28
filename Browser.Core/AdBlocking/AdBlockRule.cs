using System;

namespace Browser.Core.AdBlocking;

public enum BlockResourceType
{
    Any = 0,
    Script = 1,
    Image = 2,
    XhrOrFetch = 3,
    Ping = 4,
    Media = 5,
    Other = 6
}

public sealed record BlockCheckContext(
    string RequestUrl,
    string RequestHost,
    string? DocumentHost,
    BlockResourceType ResourceType);

public sealed record BlockDecision(
    bool ShouldBlock,
    string? MatchedRule = null);
