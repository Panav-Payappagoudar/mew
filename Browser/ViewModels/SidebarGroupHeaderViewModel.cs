using System;
using Browser.Core.Tabs;
using Browser.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class SidebarGroupHeaderViewModel : ObservableObject
{
    public TabGroupModel Model { get; }
    public Guid Id => Model.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderLabel))]
    public partial string Title { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderLabel))]
    public partial int TabCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChevronGlyph))]
    public partial bool IsCollapsed { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial Brush AccentBrush { get; set; } = new SolidColorBrush(Colors.CornflowerBlue);

    public string ChevronGlyph => IsCollapsed ? "\uE76C" : "\uE70D";
    public string HeaderLabel => $"{Title} ({TabCount})";

    public SidebarGroupHeaderViewModel(TabGroupModel model, int tabCount, bool sidebarExpanded)
    {
        Model = model;
        Title = model.Title;
        TabCount = tabCount;
        IsCollapsed = model.IsCollapsed;
        IsExpanded = sidebarExpanded;
        AccentBrush = HexToBrushConverter.TryParseHexColor(model.ColorHex, out var color)
            ? new SolidColorBrush(color)
            : new SolidColorBrush(Colors.CornflowerBlue);
    }

    public void Sync(TabGroupModel model, int tabCount, bool sidebarExpanded)
    {
        Title = model.Title;
        TabCount = tabCount;
        IsCollapsed = model.IsCollapsed;
        IsExpanded = sidebarExpanded;
        AccentBrush = HexToBrushConverter.TryParseHexColor(model.ColorHex, out var color)
            ? new SolidColorBrush(color)
            : new SolidColorBrush(Colors.CornflowerBlue);
    }
}
