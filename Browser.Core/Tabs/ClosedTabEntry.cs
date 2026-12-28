using System;

namespace Browser.Core.Tabs;

public sealed record ClosedTabEntry(
    string Url,
    string Title,
    string? FaviconUrl,
    Guid SpaceId,
    Guid? GroupId,
    bool WasPinned,
    DateTimeOffset ClosedUtc);
