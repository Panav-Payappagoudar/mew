using Browser.Core.Core;
using Browser.Core.Navigation;
using Xunit;

namespace Browser.Tests;

public class TouchpadGestureAndThemeTests
{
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
    public void BrowserSettings_ThemeModes_DefaultAndReset()
    {
        var settings = new BrowserSettings
        {
            Theme = AppThemeMode.Nord
        };
        Assert.Equal(AppThemeMode.Nord, settings.Theme);

        settings.ResetCategory("appearance");
        Assert.Equal(AppThemeMode.Dark, settings.Theme);
    }
}
