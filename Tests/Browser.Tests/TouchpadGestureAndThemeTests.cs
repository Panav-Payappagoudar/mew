using Browser.Core.Core;
using Browser.Core.Navigation;
using Xunit;

namespace Browser.Tests;

public class TouchpadGestureAndThemeTests
{
    [Fact]
    public void OverscrollGestureTracker_PullDownAtTop_TriggersReloadAndRespectsCooldown()
    {
        var tracker = new OverscrollGestureTracker();

        var step1 = tracker.EvaluateWheelStep(0, -110, atTop: true, atLeft: true, atRight: false, timestampMs: 100);
        Assert.Equal(OverscrollGestureDirection.PullDownReload, step1.Direction);
        Assert.Equal(BrowserShortcutCommand.None, step1.TriggeredCommand);
        Assert.True(step1.Progress > 0.4);

        var step2 = tracker.EvaluateWheelStep(0, -110, atTop: true, atLeft: true, atRight: false, timestampMs: 140);
        Assert.Equal(OverscrollGestureDirection.PullDownReload, step2.Direction);
        Assert.Equal(BrowserShortcutCommand.Reload, step2.TriggeredCommand);

        // Cooldown suppresses duplicate reload triggers within 600ms
        var cooldownStep = tracker.EvaluateWheelStep(0, -250, atTop: true, atLeft: true, atRight: false, timestampMs: 300);
        Assert.Equal(BrowserShortcutCommand.None, cooldownStep.TriggeredCommand);
    }

    [Fact]
    public void OverscrollGestureTracker_HorizontalSwipe_TriggersBackAndForward()
    {
        var tracker = new OverscrollGestureTracker();

        tracker.EvaluateWheelStep(-100, 0, atTop: false, atLeft: true, atRight: false, timestampMs: 100, canGoBack: true, canGoForward: false);
        var back = tracker.EvaluateWheelStep(-100, 0, atTop: false, atLeft: true, atRight: false, timestampMs: 130, canGoBack: true, canGoForward: false);
        Assert.Equal(BrowserShortcutCommand.GoBack, back.TriggeredCommand);

        // Blocked when history cannot go forward
        var blockedForward = tracker.EvaluateWheelStep(240, 0, atTop: false, atLeft: false, atRight: true, timestampMs: 1000, canGoBack: true, canGoForward: false);
        Assert.Equal(BrowserShortcutCommand.None, blockedForward.TriggeredCommand);

        // Succeeds when history can go forward
        var allowedForward = tracker.EvaluateWheelStep(240, 0, atTop: false, atLeft: false, atRight: true, timestampMs: 1050, canGoBack: true, canGoForward: true);
        Assert.Equal(BrowserShortcutCommand.GoForward, allowedForward.TriggeredCommand);
    }

    [Fact]
    public void OverscrollGestureTracker_IdleGapAndDiagonalMotion_DoNotMisfire()
    {
        var tracker = new OverscrollGestureTracker();

        tracker.EvaluateWheelStep(0, -150, atTop: true, atLeft: true, atRight: false, timestampMs: 100);
        // > 240ms idle resets accumulator, so -100 does not reach 200
        var afterGap = tracker.EvaluateWheelStep(0, -100, atTop: true, atLeft: true, atRight: false, timestampMs: 420);
        Assert.Equal(BrowserShortcutCommand.None, afterGap.TriggeredCommand);

        // Diagonal scroll does not trigger horizontal swipe
        var diagonal = tracker.EvaluateWheelStep(-220, -200, atTop: false, atLeft: true, atRight: false, timestampMs: 460, canGoBack: true);
        Assert.Equal(BrowserShortcutCommand.None, diagonal.TriggeredCommand);
    }

    [Fact]
    public void SecurityPolicy_GestureWebMessages_AllowTopLevelOnly()
    {
        Assert.True(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://example.org/page", "https://example.org/page", "mew:gesture:back"));
        Assert.True(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://example.org/page", "https://example.org/page", "mew:gesture:forward"));
        Assert.True(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://example.org/page", "https://example.org/page", "mew:gesture:reload"));

        // Subframe spoofing blocked
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://example.org/page", "https://evil.example/frame", "mew:gesture:back"));
        Assert.False(SecurityNavigationPolicy.IsAllowedTopLevelWebMessage("https://example.org/page", "https://example.org/page", "mew:gesture:unknown"));
    }

    [Fact]
    public void SecurityPolicy_SignedKeyBridge_ValidatesNonceAndRejectsSpoofing()
    {
        const string nonce = "abc123def456";

        Assert.True(SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage($"mew:key:{nonce}:84:1:0", nonce, out int vk, out var mods, out bool editable));
        Assert.Equal(84, vk);
        Assert.Equal(ShortcutModifiers.Control, mods);
        Assert.False(editable);

        Assert.True(SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage($"mew:key:{nonce}:66:1:1", nonce, out vk, out mods, out editable));
        Assert.Equal(66, vk);
        Assert.Equal(ShortcutModifiers.Control, mods);
        Assert.True(editable);

        // Wrong / missing / forged nonce rejected
        Assert.False(SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage("mew:key:wrongnonce:84:1:0", nonce, out _, out _, out _));
        Assert.False(SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage($"mew:key:{nonce}:999:1:0", nonce, out _, out _, out _));
        Assert.False(SecurityNavigationPolicy.TryParseSignedKeyBridgeMessage($"mew:key:{nonce}:84:99:0", nonce, out _, out _, out _));
    }

    [Fact]
    public void BrowserSettings_TouchpadGesturesAndThemeModes_DefaultAndReset()
    {
        var settings = new BrowserSettings
        {
            Theme = AppThemeMode.Nord,
            TouchpadGesturesEnabled = false
        };
        Assert.Equal(AppThemeMode.Nord, settings.Theme);

        settings.ResetCategory("keyboard");
        Assert.True(settings.TouchpadGesturesEnabled);

        settings.ResetCategory("appearance");
        Assert.Equal(AppThemeMode.Dark, settings.Theme);
    }
}
