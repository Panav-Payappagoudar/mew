using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace Browser.ViewModels;

public sealed partial class QuickPinItemViewModel : ObservableObject
{
    public Guid Id { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string Subtitle { get; set; }

    [ObservableProperty]
    public partial string Url { get; set; }

    [ObservableProperty]
    public partial string? FaviconUrl { get; set; }

    [ObservableProperty]
    public partial ImageSource? FaviconImage { get; set; }

    public bool HasFavicon => FaviconImage is not null;
    public bool ShowFallbackIcon => FaviconImage is null;
    public string TooltipText => $"{Title}\n{Url}";

    public QuickPinItemViewModel(Guid id, string title, string subtitle, string url, string? faviconUrl)
    {
        Id = id;
        Title = title;
        Subtitle = subtitle;
        Url = url;
        FaviconUrl = faviconUrl;
    }

    partial void OnFaviconImageChanged(ImageSource? value)
    {
        OnPropertyChanged(nameof(HasFavicon));
        OnPropertyChanged(nameof(ShowFallbackIcon));
    }
}
