using System;
using Browser.Core.Workspaces;
using Browser.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class SpaceItemViewModel : ObservableObject
{
    public SpaceModel Model { get; }
    public Guid Id => Model.Id;

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string IconGlyph { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial Brush AccentBrush { get; set; }

    public SpaceItemViewModel(SpaceModel model, bool isActive)
    {
        Model = model;
        Name = model.Name;
        IconGlyph = model.IconGlyph;
        IsActive = isActive;
        AccentBrush = HexToBrushConverter.TryParseHexColor(model.AccentHex, out var color)
            ? new SolidColorBrush(color)
            : new SolidColorBrush(Colors.CornflowerBlue);
    }
}
