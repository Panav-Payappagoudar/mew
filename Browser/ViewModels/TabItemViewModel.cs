using System;
using Browser.Core.Tabs;
using Browser.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class TabItemViewModel : ObservableObject
{
    public BrowserTabModel Model { get; }
    public Guid Id => Model.Id;

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string Url { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsPinned { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsAudioPlaying { get; set; }

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    [ObservableProperty]
    public partial ImageSource? FaviconImage { get; set; }

    [ObservableProperty]
    public partial bool HasFavicon { get; set; }

    [ObservableProperty]
    public partial bool ShowFallbackIcon { get; set; } = true;

    [ObservableProperty]
    public partial Guid? GroupId { get; set; }

    [ObservableProperty]
    public partial string GroupTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Brush GroupAccentBrush { get; set; } = new SolidColorBrush(Colors.Transparent);

    [ObservableProperty]
    public partial bool HasGroup { get; set; }

    [ObservableProperty]
    public partial TabLifecycleState LifecycleState { get; set; }

    [ObservableProperty]
    public partial double TitleOpacity { get; set; } = 1.0;

    [ObservableProperty]
    public partial string TooltipText { get; set; } = "New Tab";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowHeight))]
    public partial bool IsCompact { get; set; }

    public double RowHeight => IsCompact ? 30 : 34;

    public bool IsSuspendedOrDiscarded =>
        LifecycleState is TabLifecycleState.Suspended or TabLifecycleState.Discarded;

    public string PinMenuText => IsPinned ? "Unpin Tab" : "Pin Tab";
    public string MuteMenuText => IsMuted ? "Unmute Tab" : "Mute Tab";
    public bool ShowAudioIndicator => IsAudioPlaying || IsMuted;
    public string AudioIndicatorGlyph => IsMuted ? "\uE74F" : "\uE767";

    public TabItemViewModel(BrowserTabModel model)
    {
        Model = model;
        Title = model.Title;
        Url = model.Url;
        IsPinned = model.IsPinned;
        IsLoading = model.IsLoading;
        IsAudioPlaying = model.IsAudioPlaying;
        IsMuted = model.IsMuted;
        GroupId = model.GroupId;
        LifecycleState = model.LifecycleState;
        UpdateDerivedState();
    }

    public void SyncFromModel(TabGroupModel? group, bool isActive)
    {
        Title = string.IsNullOrWhiteSpace(Model.Title) ? "New Tab" : Model.Title;
        Url = Model.Url;
        IsPinned = Model.IsPinned;
        IsLoading = Model.IsLoading;
        IsAudioPlaying = Model.IsAudioPlaying;
        IsMuted = Model.IsMuted;
        GroupId = Model.GroupId;
        LifecycleState = Model.LifecycleState;
        IsActive = isActive;

        if (group is not null)
        {
            HasGroup = true;
            GroupTitle = group.Title;
            GroupAccentBrush = HexToBrushConverter.TryParseHexColor(group.ColorHex, out var color)
                ? new SolidColorBrush(color)
                : new SolidColorBrush(Colors.Transparent);
        }
        else
        {
            HasGroup = false;
            GroupTitle = string.Empty;
            GroupAccentBrush = new SolidColorBrush(Colors.Transparent);
        }

        UpdateDerivedState();
    }

    public void SetFavicon(ImageSource? image)
    {
        FaviconImage = image;
        HasFavicon = image is not null;
        ShowFallbackIcon = !IsLoading && !HasFavicon;
    }

    partial void OnIsLoadingChanged(bool value) => ShowFallbackIcon = !value && !HasFavicon;

    private void UpdateDerivedState()
    {
        ShowFallbackIcon = !IsLoading && !HasFavicon;
        TitleOpacity = LifecycleState is TabLifecycleState.Suspended or TabLifecycleState.Discarded ? 0.58 : 1.0;
        TooltipText = string.IsNullOrWhiteSpace(Url) ? Title : $"{Title}\n{Url}";
        OnPropertyChanged(nameof(PinMenuText));
        OnPropertyChanged(nameof(MuteMenuText));
        OnPropertyChanged(nameof(ShowAudioIndicator));
        OnPropertyChanged(nameof(AudioIndicatorGlyph));
        OnPropertyChanged(nameof(IsSuspendedOrDiscarded));
    }
}
