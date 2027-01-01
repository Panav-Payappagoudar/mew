using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Browser.UI;

/// <summary>
/// Centralized, GPU-friendly transition helper that respects Windows reduced-motion settings
/// and prevents overlapping storyboards on rapid user interaction.
/// </summary>
public static class MotionSystem
{
    public const int HoverDurationMs = 100;
    public const int OverlayDurationMs = 140;
    public const int PanelDurationMs = 160;

    private static readonly UISettings UiSettings = new();
    private static readonly ConditionalWeakTable<UIElement, Storyboard> ActiveStoryboards = new();
    private static readonly ConditionalWeakTable<FrameworkElement, Storyboard> ActiveWidthStoryboards = new();

    public static bool ForceReducedMotion { get; set; }

    public static bool AnimationsEnabled
    {
        get
        {
            if (ForceReducedMotion) return false;
            try
            {
                return UiSettings.AnimationsEnabled;
            }
            catch
            {
                return true;
            }
        }
    }

    public static void AnimateFadeSlideIn(UIElement element, double fromOffsetY = -8.0, int durationMs = OverlayDurationMs)
    {
        StopActive(element);
        element.Visibility = Visibility.Visible;

        if (!AnimationsEnabled || durationMs <= 0)
        {
            element.Opacity = 1.0;
            if (element.RenderTransform is TranslateTransform ttReset)
            {
                ttReset.Y = 0;
            }
            return;
        }

        var transform = element.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            element.RenderTransform = transform;
        }

        element.Opacity = 0.0;
        transform.Y = fromOffsetY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard();

        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = ease
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));
        sb.Children.Add(fade);

        var slide = new DoubleAnimation
        {
            From = fromOffsetY,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = ease
        };
        Storyboard.SetTarget(slide, transform);
        Storyboard.SetTargetProperty(slide, nameof(TranslateTransform.Y));
        sb.Children.Add(slide);

        ActiveStoryboards.AddOrUpdate(element, sb);
        sb.Completed += (_, _) =>
        {
            if (ActiveStoryboards.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb))
            {
                ActiveStoryboards.Remove(element);
            }
            element.Opacity = 1.0;
            transform.Y = 0.0;
        };
        sb.Begin();
    }

    public static void AnimateFadeOutAndCollapse(UIElement element, int durationMs = HoverDurationMs)
    {
        StopActive(element);
        if (element.Visibility == Visibility.Collapsed)
        {
            return;
        }

        if (!AnimationsEnabled || durationMs <= 0)
        {
            element.Opacity = 0.0;
            element.Visibility = Visibility.Collapsed;
            return;
        }

        var sb = new Storyboard();
        var fade = new DoubleAnimation
        {
            From = element.Opacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));
        sb.Children.Add(fade);

        ActiveStoryboards.AddOrUpdate(element, sb);
        sb.Completed += (_, _) =>
        {
            if (ActiveStoryboards.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb))
            {
                ActiveStoryboards.Remove(element);
                element.Visibility = Visibility.Collapsed;
                element.Opacity = 1.0;
            }
        };
        sb.Begin();
    }

    public static void AnimateOpacity(UIElement element, double toOpacity, int durationMs = HoverDurationMs)
    {
        StopActive(element);
        if (!AnimationsEnabled || durationMs <= 0)
        {
            element.Opacity = toOpacity;
            return;
        }

        var sb = new Storyboard();
        var fade = new DoubleAnimation
        {
            To = toOpacity,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));
        sb.Children.Add(fade);

        ActiveStoryboards.AddOrUpdate(element, sb);
        sb.Completed += (_, _) =>
        {
            if (ActiveStoryboards.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb))
            {
                ActiveStoryboards.Remove(element);
            }
            element.Opacity = toOpacity;
        };
        sb.Begin();
    }

    public static void StopActive(UIElement element)
    {
        if (ActiveStoryboards.TryGetValue(element, out var existing))
        {
            ActiveStoryboards.Remove(element);
            existing.Stop();
        }
    }

    public static void AnimateWidth(FrameworkElement element, double targetWidth, int durationMs = PanelDurationMs)
    {
        if (ActiveWidthStoryboards.TryGetValue(element, out var existing))
        {
            ActiveWidthStoryboards.Remove(element);
            existing.Stop();
        }

        if (!AnimationsEnabled || durationMs <= 0 || double.IsNaN(element.Width) || Math.Abs(element.Width - targetWidth) < 0.5)
        {
            element.Width = targetWidth;
            return;
        }

        var sb = new Storyboard();
        var anim = new DoubleAnimation
        {
            From = element.Width,
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(anim, element);
        Storyboard.SetTargetProperty(anim, nameof(FrameworkElement.Width));
        sb.Children.Add(anim);

        ActiveWidthStoryboards.AddOrUpdate(element, sb);
        sb.Completed += (_, _) =>
        {
            if (ActiveWidthStoryboards.TryGetValue(element, out var cur) && ReferenceEquals(cur, sb))
            {
                ActiveWidthStoryboards.Remove(element);
            }
            element.Width = targetWidth;
        };
        sb.Begin();
    }
}
