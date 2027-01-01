using System;

namespace Browser.Core.Navigation;

public enum OverscrollGestureDirection
{
    None = 0,
    PullDownReload = 1,
    SwipeBack = 2,
    SwipeForward = 3
}

public readonly record struct OverscrollGestureStepResult(
    OverscrollGestureDirection Direction,
    double Progress,
    BrowserShortcutCommand TriggeredCommand);

/// <summary>
/// Deterministic precision-touchpad and wheel overscroll accumulator for
/// Back, Forward, and Pull-Down-to-Refresh navigation gestures.
/// </summary>
public sealed class OverscrollGestureTracker
{
    private const long IdleResetMs = 240;
    private const long CooldownMs = 600;
    private const double VerticalTriggerThreshold = 200.0;
    private const double HorizontalTriggerThreshold = 180.0;

    private double _accX;
    private double _accY;
    private long _lastEventMs;
    private long _cooldownUntilMs;

    public void Reset()
    {
        _accX = 0;
        _accY = 0;
    }

    public OverscrollGestureStepResult EvaluateWheelStep(
        double deltaX,
        double deltaY,
        bool atTop,
        bool atLeft,
        bool atRight,
        long timestampMs,
        bool canGoBack = true,
        bool canGoForward = true)
    {
        if (timestampMs < _cooldownUntilMs)
        {
            return default;
        }

        if (_lastEventMs != 0 && timestampMs - _lastEventMs > IdleResetMs)
        {
            Reset();
        }
        _lastEventMs = timestampMs;

        // Accumulate vertical overscroll (upward wheel / downward 2-finger pull has deltaY < 0 in DOM or +wheel in WinUI)
        if (atTop && deltaY < 0 && Math.Abs(deltaY) >= Math.Abs(deltaX))
        {
            _accY += -deltaY;
            _accX = 0;
            double progress = Math.Clamp(_accY / VerticalTriggerThreshold, 0.0, 1.0);
            if (_accY >= VerticalTriggerThreshold)
            {
                Reset();
                _cooldownUntilMs = timestampMs + CooldownMs;
                return new(OverscrollGestureDirection.PullDownReload, 1.0, BrowserShortcutCommand.Reload);
            }
            return new(OverscrollGestureDirection.PullDownReload, progress, BrowserShortcutCommand.None);
        }

        if (atLeft && deltaX < 0 && canGoBack && Math.Abs(deltaX) > Math.Abs(deltaY) * 1.4)
        {
            _accX += -deltaX;
            _accY = 0;
            double progress = Math.Clamp(_accX / HorizontalTriggerThreshold, 0.0, 1.0);
            if (_accX >= HorizontalTriggerThreshold)
            {
                Reset();
                _cooldownUntilMs = timestampMs + CooldownMs;
                return new(OverscrollGestureDirection.SwipeBack, 1.0, BrowserShortcutCommand.GoBack);
            }
            return new(OverscrollGestureDirection.SwipeBack, progress, BrowserShortcutCommand.None);
        }

        if (atRight && deltaX > 0 && canGoForward && Math.Abs(deltaX) > Math.Abs(deltaY) * 1.4)
        {
            _accX += deltaX;
            _accY = 0;
            double progress = Math.Clamp(_accX / HorizontalTriggerThreshold, 0.0, 1.0);
            if (_accX >= HorizontalTriggerThreshold)
            {
                Reset();
                _cooldownUntilMs = timestampMs + CooldownMs;
                return new(OverscrollGestureDirection.SwipeForward, 1.0, BrowserShortcutCommand.GoForward);
            }
            return new(OverscrollGestureDirection.SwipeForward, progress, BrowserShortcutCommand.None);
        }

        Reset();
        return default;
    }
}
