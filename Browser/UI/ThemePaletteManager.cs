using System;
using System.Collections.Generic;
using Browser.Core.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Browser.UI;

public sealed record ThemeDefinition(
    AppThemeMode Mode,
    string Name,
    string Tagline,
    bool IsLight,
    string ShellHex,
    string SidebarHex,
    string SurfaceHex,
    string HoverHex,
    string PressedHex,
    string AddressBarHex,
    string BorderHex,
    string TextPrimaryHex,
    string TextSecondaryHex,
    string TextMutedHex,
    string AccentHex,
    string AccentSubtleHex,
    string DangerHex,
    string DialogBgHex,
    string DialogTopHex,
    string DialogBorderHex);

public static class ThemePaletteManager
{
    public static IReadOnlyList<ThemeDefinition> Catalog { get; } =
    [
        new(AppThemeMode.Dark, "Charcoal Dark", "Refined neutral dark", false,
            "#111316", "#15171B", "#1D2027", "#232730", "#2B303C", "#191C22", "#262B35",
            "#ECEFF4", "#939BA8", "#636A78", "#5B8AF0", "#1F2C44", "#E06C75", "#181B20", "#15171B", "#2A303C"),

        new(AppThemeMode.Obsidian, "Obsidian OLED", "Deep true-black ink", false,
            "#08090C", "#0D0F14", "#14171F", "#1B202B", "#232A38", "#10131A", "#1F2533",
            "#F3F6FC", "#8C96AA", "#5B6478", "#60A5FA", "#182742", "#F87171", "#101218", "#0D0F14", "#222938"),

        new(AppThemeMode.Nord, "Nord Arctic", "Polar slate & frost", false,
            "#242933", "#2E3440", "#3B4252", "#434C5E", "#4C566A", "#323846", "#465063",
            "#ECEFF4", "#B8C2D1", "#7B869B", "#88C0D0", "#2E4352", "#BF616A", "#2E3440", "#242933", "#465063"),

        new(AppThemeMode.RosePine, "Rosé Pine", "Velvet dusk & iris", false,
            "#191724", "#1F1D2E", "#26233A", "#2E2A45", "#393552", "#232033", "#36314D",
            "#E0DEF4", "#A49FB9", "#6E6A86", "#C4A7E7", "#2F264A", "#EB6F92", "#1F1D2E", "#191724", "#36314D"),

        new(AppThemeMode.Mocha, "Espresso Mocha", "Warm cocoa & amber", false,
            "#161311", "#1E1916", "#27211D", "#312924", "#3D332D", "#221C19", "#362E28",
            "#F2E9E1", "#AA9B8F", "#72655B", "#E5A96D", "#3B2D1E", "#E06C75", "#1E1916", "#161311", "#3A312B"),

        new(AppThemeMode.Forest, "Botanical Forest", "Muted pine & sage", false,
            "#101815", "#15201B", "#1C2B24", "#23352D", "#2B4036", "#18241F", "#283B32",
            "#EAF3EE", "#91AAA0", "#5F786E", "#5EC29A", "#1C3B2F", "#E06C75", "#15201B", "#101815", "#2B4036"),

        new(AppThemeMode.Light, "Daylight Crisp", "Clean neutral light", true,
            "#F6F7F9", "#EFF1F5", "#FFFFFF", "#E5E9F0", "#DADFE8", "#FFFFFF", "#DCE1EA",
            "#181A1F", "#59606E", "#888F9D", "#2F6FEB", "#E8F0FE", "#C93B48", "#FFFFFF", "#F6F7F9", "#DCE1EA"),

        new(AppThemeMode.Paper, "Warm Paper", "Low-glare cream ink", true,
            "#F6F1E7", "#EDE6D8", "#FCF9F2", "#E4DCCB", "#D8CEBA", "#FCF9F2", "#DDD4C2",
            "#24211C", "#665E52", "#948A7C", "#2F62C9", "#E5ECFA", "#C44242", "#FCF9F2", "#F2ECE0", "#DDD4C2"),

        new(AppThemeMode.System, "Follow Windows", "Match OS light or dark", false,
            "#111316", "#15171B", "#1D2027", "#232730", "#2B303C", "#191C22", "#262B35",
            "#ECEFF4", "#939BA8", "#636A78", "#5B8AF0", "#1F2C44", "#E06C75", "#181B20", "#15171B", "#2A303C")
    ];

    public static ThemeDefinition GetDefinition(AppThemeMode mode)
    {
        if (mode == AppThemeMode.System)
        {
            bool osLight = false;
            try
            {
                osLight = Application.Current?.RequestedTheme == ApplicationTheme.Light;
            }
            catch
            {
            }
            mode = osLight ? AppThemeMode.Light : AppThemeMode.Dark;
        }

        foreach (var def in Catalog)
        {
            if (def.Mode == mode) return def;
        }
        return Catalog[0];
    }

    public static (ElementTheme ElementTheme, bool IsLight, ThemeDefinition Palette) ResolveEffectiveTheme(AppThemeMode mode)
    {
        if (mode == AppThemeMode.System)
        {
            bool osLight = false;
            try
            {
                osLight = Application.Current?.RequestedTheme == ApplicationTheme.Light;
            }
            catch
            {
            }
            var pal = GetDefinition(osLight ? AppThemeMode.Light : AppThemeMode.Dark);
            return (ElementTheme.Default, osLight, pal);
        }

        var def = GetDefinition(mode);
        return (def.IsLight ? ElementTheme.Light : ElementTheme.Dark, def.IsLight, def);
    }

    public static (ElementTheme ElementTheme, bool IsLight, ThemeDefinition Palette) ApplyTheme(
        AppThemeMode mode,
        FrameworkElement? rootElement,
        AppWindow? appWindow)
    {
        var (elementTheme, isLight, pal) = ResolveEffectiveTheme(mode);

        ApplyToThemeDictionaries(pal, isLight);

        if (rootElement is not null)
        {
            rootElement.RequestedTheme = elementTheme;
        }

        if (appWindow is { TitleBar: { } titleBar })
        {
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = isLight
                ? ColorHelper.FromArgb(255, 35, 38, 46)
                : ParseHexColor(pal.TextPrimaryHex);
            titleBar.ButtonHoverBackgroundColor = ParseHexColor(pal.HoverHex);
            titleBar.ButtonHoverForegroundColor = isLight ? Colors.Black : Colors.White;
            titleBar.ButtonPressedBackgroundColor = ParseHexColor(pal.PressedHex);
        }

        return (elementTheme, isLight, pal);
    }

    private static void ApplyToThemeDictionaries(ThemeDefinition pal, bool isLight)
    {
        try
        {
            var dictRoot = Application.Current?.Resources;
            if (dictRoot is null) return;

            string targetKey = isLight ? "Light" : "Dark";
            foreach (var merged in dictRoot.MergedDictionaries)
            {
                if (merged.ThemeDictionaries.TryGetValue(targetKey, out var tdObj) &&
                    tdObj is ResourceDictionary td)
                {
                    UpdateDictionaryBrushes(td, pal);
                }
            }
        }
        catch
        {
        }
    }

    private static void UpdateDictionaryBrushes(ResourceDictionary td, ThemeDefinition pal)
    {
        SetBrushColor(td, "ShellBackgroundBrush", pal.ShellHex);
        SetBrushColor(td, "SidebarBackgroundBrush", pal.SidebarHex);
        SetBrushColor(td, "SurfaceElevatedBrush", pal.SurfaceHex);
        SetBrushColor(td, "SurfaceHoverBrush", pal.HoverHex);
        SetBrushColor(td, "SurfacePressedBrush", pal.PressedHex);
        SetBrushColor(td, "AddressBarBackgroundBrush", pal.AddressBarHex);
        SetBrushColor(td, "AddressBarHoverBrush", pal.HoverHex);
        SetBrushColor(td, "AddressBarFocusBrush", pal.SurfaceHex);
        SetBrushColor(td, "HairlineBorderBrush", pal.BorderHex);
        SetBrushColor(td, "FocusBorderBrush", pal.AccentHex);
        SetBrushColor(td, "TextPrimaryBrush", pal.TextPrimaryHex);
        SetBrushColor(td, "TextSecondaryBrush", pal.TextSecondaryHex);
        SetBrushColor(td, "TextMutedBrush", pal.TextMutedHex);
        SetBrushColor(td, "AccentBrush", pal.AccentHex);
        SetBrushColor(td, "AccentSubtleBrush", pal.AccentSubtleHex);
        SetBrushColor(td, "DangerBrush", pal.DangerHex);
        SetBrushColor(td, "ContentDialogBackground", pal.DialogBgHex);
        SetBrushColor(td, "ContentDialogTopOverlay", pal.DialogTopHex);
        SetBrushColor(td, "ContentDialogBorderBrush", pal.DialogBorderHex);
    }

    private static void SetBrushColor(ResourceDictionary td, string key, string hex)
    {
        if (td.TryGetValue(key, out var val) && val is SolidColorBrush brush)
        {
            brush.Color = ParseHexColor(hex);
        }
    }

    public static Color ParseHexColor(string hex)
    {
        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.StartsWith("#")) s = s[1..];
        if (s.Length == 6)
        {
            byte r = Convert.ToByte(s[..2].ToString(), 16);
            byte g = Convert.ToByte(s.Slice(2, 2).ToString(), 16);
            byte b = Convert.ToByte(s.Slice(4, 2).ToString(), 16);
            return Color.FromArgb(255, r, g, b);
        }
        if (s.Length == 8)
        {
            byte a = Convert.ToByte(s[..2].ToString(), 16);
            byte r = Convert.ToByte(s.Slice(2, 2).ToString(), 16);
            byte g = Convert.ToByte(s.Slice(4, 2).ToString(), 16);
            byte b = Convert.ToByte(s.Slice(6, 2).ToString(), 16);
            return Color.FromArgb(a, r, g, b);
        }
        return Colors.Transparent;
    }
}
