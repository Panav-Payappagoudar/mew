using System;

namespace Browser.Core.Workspaces;

public sealed class SpaceModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Personal";
    public string AccentHex { get; set; } = "#5B8AF0";
    public string IconGlyph { get; set; } = "\uE774";
    public int OrderIndex { get; set; }
    public Guid? ActiveTabId { get; set; }

    public static readonly (string Name, string AccentHex, string Glyph)[] Defaults =
    [
        ("Personal", "#5B8AF0", "\uE774"),
        ("Work", "#57A773", "\uE821"),
        ("Research", "#9D7CD8", "\uE7BE")
    ];
}
