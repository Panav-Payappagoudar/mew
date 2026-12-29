using System;

namespace Browser.Core.Tabs;

public sealed class BrowserTabModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SpaceId { get; set; }
    public Guid? GroupId { get; set; }

    public string Title { get; set; } = "New Tab";
    public string Url { get; set; } = string.Empty;
    public string? FaviconUrl { get; set; }
    public string? LastErrorText { get; set; }

    public bool IsPinned { get; set; }
    public bool IsPrivate { get; set; }
    public bool IsLoading { get; set; }
    public bool CanGoBack { get; set; }
    public bool CanGoForward { get; set; }
    public bool IsAudioPlaying { get; set; }
    public bool IsMuted { get; set; }
    public bool HasUnsavedInputHint { get; set; }
    public bool IsReaderModeActive { get; set; }
    public bool HasCustomZoom { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public double SavedScrollY { get; set; }
    public int OrderIndex { get; set; }

    public TabLifecycleState LifecycleState { get; set; } = TabLifecycleState.Unloaded;
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActivatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsBlankStartPage => string.IsNullOrWhiteSpace(Url) ||
                                    Url.Equals("mew://newtab", StringComparison.OrdinalIgnoreCase);
}
