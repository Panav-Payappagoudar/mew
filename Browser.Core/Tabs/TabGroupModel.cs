using System;

namespace Browser.Core.Tabs;

public sealed class TabGroupModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SpaceId { get; set; }
    public string Title { get; set; } = "Group";
    public string ColorHex { get; set; } = "#5B8AF0";
    public bool IsCollapsed { get; set; }
    public int OrderIndex { get; set; }

    public static readonly string[] Palette =
    [
        "#5B8AF0", // Slate Blue
        "#57A773", // Muted Sage
        "#D19A66", // Warm Amber
        "#E06C75", // Soft Rose
        "#9D7CD8", // Quiet Violet
        "#56B6C2"  // Cool Teal
    ];
}
