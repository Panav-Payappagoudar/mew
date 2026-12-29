using System;
using System.Collections.Generic;
using System.Linq;

namespace Browser.Core.Navigation;

[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Control = 1,
    Shift = 2,
    Alt = 4
}

public enum ShortcutFocusContext
{
    WebPage = 0,
    WebPageEditable = 1,
    ShellTextInput = 2,
    FindBarInput = 3,
    ModalDialogOpen = 4,
    PopupMenuOpen = 5
}

public enum BrowserShortcutCommand
{
    None = 0,
    NewTab,
    CloseTab,
    ReopenClosedTab,
    DuplicateTab,
    NextTab,
    PreviousTab,
    SwitchToTab1,
    SwitchToTab2,
    SwitchToTab3,
    SwitchToTab4,
    SwitchToTab5,
    SwitchToTab6,
    SwitchToTab7,
    SwitchToTab8,
    SwitchToLastTab,
    FocusAddressBar,
    FocusSearchBar,
    Reload,
    HardReload,
    FindOnPage,
    FindNext,
    FindPrevious,
    BookmarkPage,
    OpenBookmarks,
    ToggleBookmarksBar,
    OpenHistory,
    OpenDownloads,
    NewWindow,
    NewPrivateWindow,
    CloseWindow,
    GoHome,
    ToggleFullScreen,
    ZoomIn,
    ZoomOut,
    ResetZoom,
    Print,
    SavePage,
    OpenFile,
    ClearBrowsingData,
    GoBack,
    GoForward,
    ToggleSidebar,
    ToggleSplitView,
    ToggleReaderMode,
    OpenDevTools,
    ViewPageSource,
    OpenSettings,
    OpenCommandPalette
}

public readonly record struct KeyChord(int VirtualKey, ShortcutModifiers Modifiers)
{
    public string ToDisplayString()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ShortcutModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ShortcutModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
        parts.Add(ShortcutRegistry.FormatVirtualKey(VirtualKey));
        return string.Join('+', parts);
    }

    public static bool TryParse(string? raw, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var tokens = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        var mods = ShortcutModifiers.None;
        int? key = null;

        for (int i = 0; i < tokens.Length; i++)
        {
            var tok = tokens[i];
            if (tok.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                mods |= ShortcutModifiers.Control;
            }
            else if (tok.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                mods |= ShortcutModifiers.Shift;
            }
            else if (tok.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                     tok.Equals("Menu", StringComparison.OrdinalIgnoreCase))
            {
                mods |= ShortcutModifiers.Alt;
            }
            else if (i == tokens.Length - 1 && ShortcutRegistry.TryParseVirtualKey(tok, out int vk))
            {
                key = vk;
            }
            else
            {
                return false;
            }
        }

        if (key is null)
        {
            return false;
        }

        chord = new KeyChord(key.Value, mods);
        return true;
    }
}

internal enum ShortcutConflictPolicy
{
    AlwaysBrowser,
    DeferToWebEditable
}

public sealed record ShortcutBinding(
    BrowserShortcutCommand Command,
    KeyChord Chord,
    bool DeferToWebEditable = false);

public sealed record ShortcutCatalogEntry(
    BrowserShortcutCommand Command,
    string Category,
    string Label,
    string DefaultChordDisplay,
    string EffectiveChordDisplay,
    bool IsCustomizable,
    bool IsCustomized);

public static class ShortcutRegistry
{
    // Standard Win32 Virtual Key codes (identical to Windows.System.VirtualKey values)
    public const int VkTab = 0x09;
    public const int VkSpace = 0x20;
    public const int VkPageUp = 0x21;
    public const int VkPageDown = 0x22;
    public const int VkHome = 0x24;
    public const int VkLeft = 0x25;
    public const int VkRight = 0x27;
    public const int VkDelete = 0x2E;

    public const int Vk0 = 0x30;
    public const int Vk1 = 0x31;
    public const int Vk8 = 0x38;
    public const int Vk9 = 0x39;

    public const int VkA = 0x41;
    public const int VkB = 0x42;
    public const int VkD = 0x44;
    public const int VkE = 0x45;
    public const int VkF = 0x46;
    public const int VkH = 0x48;
    public const int VkI = 0x49;
    public const int VkJ = 0x4A;
    public const int VkK = 0x4B;
    public const int VkL = 0x4C;
    public const int VkN = 0x4E;
    public const int VkO = 0x4F;
    public const int VkP = 0x50;
    public const int VkR = 0x52;
    public const int VkS = 0x53;
    public const int VkT = 0x54;
    public const int VkU = 0x55;
    public const int VkW = 0x57;

    public const int VkNumPad0 = 0x60;
    public const int VkNumPad1 = 0x61;
    public const int VkNumPad9 = 0x69;
    public const int VkAdd = 0x6B;
    public const int VkSubtract = 0x6D;

    public const int VkF2 = 0x71;
    public const int VkF3 = 0x72;
    public const int VkF4 = 0x73;
    public const int VkF5 = 0x74;
    public const int VkF6 = 0x75;
    public const int VkF11 = 0x7A;
    public const int VkF12 = 0x7B;

    public const int VkBrowserBack = 0xA6;
    public const int VkBrowserForward = 0xA7;

    public const int VkOemPlus = 0xBB;
    public const int VkOemComma = 0xBC;
    public const int VkOemMinus = 0xBD;
    public const int VkOemBackslash = 0xDC;

    public const string DefaultCommandPaletteShortcut = "Ctrl+Shift+P";

    public static IReadOnlyList<string> RecommendedCommandPaletteShortcuts { get; } =
    [
        "Ctrl+Shift+P",
        "Ctrl+Shift+Space",
        "Ctrl+Alt+K",
        "F2"
    ];

    private static readonly IReadOnlyList<ShortcutBinding> FixedBindings = BuildFixedBindings();
    private static readonly Dictionary<KeyChord, ShortcutBinding> ChordMap = FixedBindings
        .GroupBy(b => b.Chord)
        .ToDictionary(g => g.Key, g => g.First());

    public static IReadOnlyList<ShortcutBinding> AllFixedBindings => FixedBindings;

    public static string NormalizeCommandPaletteShortcut(string? configured)
    {
        if (KeyChord.TryParse(configured, out var chord) && IsValidCommandPaletteChord(chord))
        {
            return chord.ToDisplayString();
        }
        return DefaultCommandPaletteShortcut;
    }

    public static bool IsValidCommandPaletteChord(KeyChord chord)
    {
        // Never allow Alt+Space (Windows System Menu) or reserved browser shortcuts or unmodified letter keys
        if (chord.Modifiers == ShortcutModifiers.Alt && chord.VirtualKey == VkSpace)
        {
            return false;
        }

        if (chord.Modifiers == ShortcutModifiers.None &&
            chord.VirtualKey is not (VkF2 or VkF6))
        {
            return false;
        }

        // Preserve Ctrl+C/V/X/Z/Y/A text-editing shortcuts
        if (chord.Modifiers == ShortcutModifiers.Control &&
            chord.VirtualKey is 0x41 or 0x43 or 0x56 or 0x58 or 0x59 or 0x5A)
        {
            return false;
        }

        return !ChordMap.ContainsKey(chord);
    }

    public static BrowserShortcutCommand Resolve(
        int virtualKey,
        ShortcutModifiers modifiers,
        ShortcutFocusContext context,
        string? configuredPaletteShortcut = null,
        IReadOnlyDictionary<string, string>? customShortcuts = null)
    {
        if (context is ShortcutFocusContext.ModalDialogOpen or ShortcutFocusContext.PopupMenuOpen)
        {
            return BrowserShortcutCommand.None;
        }

        var normalizedPalette = NormalizeCommandPaletteShortcut(configuredPaletteShortcut);
        if (KeyChord.TryParse(normalizedPalette, out var paletteChord) &&
            paletteChord.VirtualKey == virtualKey &&
            paletteChord.Modifiers == modifiers)
        {
            return BrowserShortcutCommand.OpenCommandPalette;
        }

        // Check user-customized shortcuts first (respecting text-input protections)
        if (customShortcuts is { Count: > 0 })
        {
            foreach (var kv in customShortcuts)
            {
                if (!Enum.TryParse<BrowserShortcutCommand>(kv.Key, ignoreCase: true, out var customCmd) ||
                    customCmd is BrowserShortcutCommand.None or BrowserShortcutCommand.OpenCommandPalette)
                {
                    continue;
                }

                if (KeyChord.TryParse(kv.Value, out var customChord) &&
                    customChord.VirtualKey == virtualKey &&
                    customChord.Modifiers == modifiers)
                {
                    var defMeta = FixedBindings.FirstOrDefault(b => b.Command == customCmd);
                    if (defMeta is { DeferToWebEditable: true } &&
                        context is ShortcutFocusContext.WebPageEditable or ShortcutFocusContext.ShellTextInput or ShortcutFocusContext.FindBarInput)
                    {
                        return BrowserShortcutCommand.None;
                    }
                    return customCmd;
                }
            }
        }

        if (!ChordMap.TryGetValue(new KeyChord(virtualKey, modifiers), out var binding))
        {
            return BrowserShortcutCommand.None;
        }

        // If the user rebound this command to a different chord, suppress the stale default unless re-bound elsewhere
        if (customShortcuts is not null &&
            customShortcuts.TryGetValue(binding.Command.ToString(), out var reboundRaw) &&
            KeyChord.TryParse(reboundRaw, out var reboundChord) &&
            reboundChord != binding.Chord)
        {
            return BrowserShortcutCommand.None;
        }

        if (binding.DeferToWebEditable &&
            context is ShortcutFocusContext.WebPageEditable or ShortcutFocusContext.ShellTextInput or ShortcutFocusContext.FindBarInput)
        {
            return BrowserShortcutCommand.None;
        }

        // Keep Alt+D / Ctrl+L / Ctrl+K working everywhere cleanly, while protecting text editing combos
        return binding.Command;
    }

    public static bool ShouldInterceptInWebView(
        int virtualKey,
        ShortcutModifiers modifiers,
        bool isEditableFocused,
        string? configuredPaletteShortcut = null,
        IReadOnlyDictionary<string, string>? customShortcuts = null)
    {
        var context = isEditableFocused ? ShortcutFocusContext.WebPageEditable : ShortcutFocusContext.WebPage;
        return Resolve(virtualKey, modifiers, context, configuredPaletteShortcut, customShortcuts) != BrowserShortcutCommand.None;
    }

    public static IReadOnlyList<ShortcutCatalogEntry> GetShortcutCatalog(
        IReadOnlyDictionary<string, string>? customShortcuts = null,
        string? configuredPaletteShortcut = null)
    {
        var items = new (BrowserShortcutCommand Cmd, string Category, string Label, string DefaultChord, bool Customizable)[]
        {
            (BrowserShortcutCommand.NewTab, "Tabs & Windows", "New Tab", "Ctrl+T", true),
            (BrowserShortcutCommand.CloseTab, "Tabs & Windows", "Close Tab (or Window on Last Tab)", "Ctrl+W", true),
            (BrowserShortcutCommand.ReopenClosedTab, "Tabs & Windows", "Reopen Closed Tab", "Ctrl+Shift+T", true),
            (BrowserShortcutCommand.DuplicateTab, "Tabs & Windows", "Duplicate Active Tab", "Ctrl+Shift+D", true),
            (BrowserShortcutCommand.NextTab, "Tabs & Windows", "Next Tab", "Ctrl+Tab", false),
            (BrowserShortcutCommand.PreviousTab, "Tabs & Windows", "Previous Tab", "Ctrl+Shift+Tab", false),
            (BrowserShortcutCommand.SwitchToTab1, "Tabs & Windows", "Switch to Tab 1..8 / 9 (Last)", "Ctrl+1..9", false),
            (BrowserShortcutCommand.NewWindow, "Tabs & Windows", "New Window", "Ctrl+N", true),
            (BrowserShortcutCommand.NewPrivateWindow, "Tabs & Windows", "New Private Window", "Ctrl+Shift+N", true),
            (BrowserShortcutCommand.CloseWindow, "Tabs & Windows", "Close Window", "Ctrl+Shift+W", true),

            (BrowserShortcutCommand.GoBack, "Navigation", "Back", "Alt+Left", true),
            (BrowserShortcutCommand.GoForward, "Navigation", "Forward", "Alt+Right", true),
            (BrowserShortcutCommand.Reload, "Navigation", "Reload Page", "Ctrl+R / F5", true),
            (BrowserShortcutCommand.HardReload, "Navigation", "Hard Reload (Bypass Cache)", "Ctrl+Shift+R", true),
            (BrowserShortcutCommand.GoHome, "Navigation", "Go Home", "Alt+Home", true),

            (BrowserShortcutCommand.FocusAddressBar, "Address Bar", "Focus Address Bar", "Ctrl+L / Alt+D", true),
            (BrowserShortcutCommand.FocusSearchBar, "Address Bar", "Search in Address Bar", "Ctrl+K / Ctrl+E", true),

            (BrowserShortcutCommand.FindOnPage, "Page Actions", "Find in Page", "Ctrl+F", true),
            (BrowserShortcutCommand.Print, "Page Actions", "Print Page", "Ctrl+P", true),
            (BrowserShortcutCommand.SavePage, "Page Actions", "Save Page As", "Ctrl+S", true),
            (BrowserShortcutCommand.OpenFile, "Page Actions", "Open Local File", "Ctrl+O", true),
            (BrowserShortcutCommand.BookmarkPage, "Page Actions", "Bookmark Current Page", "Ctrl+D", true),
            (BrowserShortcutCommand.OpenBookmarks, "Page Actions", "Open Bookmarks Manager", "Ctrl+Shift+O", true),
            (BrowserShortcutCommand.ToggleBookmarksBar, "Page Actions", "Toggle Bookmarks Bar", "Ctrl+Shift+B", true),
            (BrowserShortcutCommand.OpenHistory, "Page Actions", "Open History", "Ctrl+H", true),
            (BrowserShortcutCommand.OpenDownloads, "Page Actions", "Open Downloads", "Ctrl+J", true),
            (BrowserShortcutCommand.ClearBrowsingData, "Page Actions", "Clear Browsing Data", "Ctrl+Shift+Delete", true),

            (BrowserShortcutCommand.ZoomIn, "Zoom", "Zoom In", "Ctrl++", false),
            (BrowserShortcutCommand.ZoomOut, "Zoom", "Zoom Out", "Ctrl+-", false),
            (BrowserShortcutCommand.ResetZoom, "Zoom", "Reset Zoom", "Ctrl+0", false),

            (BrowserShortcutCommand.ToggleFullScreen, "Tools & Workspace", "Toggle Full Screen", "F11", true),
            (BrowserShortcutCommand.ToggleSidebar, "Tools & Workspace", "Toggle Sidebar", "Ctrl+B", true),
            (BrowserShortcutCommand.ToggleSplitView, "Tools & Workspace", "Toggle Split View", "Ctrl+\\", true),
            (BrowserShortcutCommand.ToggleReaderMode, "Tools & Workspace", "Reader Mode", "Ctrl+Alt+R", true),
            (BrowserShortcutCommand.OpenDevTools, "Tools & Workspace", "Developer Tools", "F12 / Ctrl+Shift+I", true),
            (BrowserShortcutCommand.ViewPageSource, "Tools & Workspace", "View Page Source", "Ctrl+U", true),
            (BrowserShortcutCommand.OpenSettings, "Tools & Workspace", "Open Settings", "Ctrl+,", true),
            (BrowserShortcutCommand.OpenCommandPalette, "Tools & Workspace", "Open Command Palette", DefaultCommandPaletteShortcut, true),
        };

        var result = new List<ShortcutCatalogEntry>(items.Length);
        foreach (var (cmd, cat, label, defChord, customOk) in items)
        {
            string eff = defChord;
            bool isCustom = false;
            if (cmd == BrowserShortcutCommand.OpenCommandPalette)
            {
                eff = NormalizeCommandPaletteShortcut(configuredPaletteShortcut);
                isCustom = !string.Equals(eff, DefaultCommandPaletteShortcut, StringComparison.OrdinalIgnoreCase);
            }
            else if (customShortcuts is not null &&
                     customShortcuts.TryGetValue(cmd.ToString(), out var raw) &&
                     KeyChord.TryParse(raw, out var parsed))
            {
                eff = parsed.ToDisplayString();
                isCustom = true;
            }

            result.Add(new ShortcutCatalogEntry(cmd, cat, label, defChord, eff, customOk, isCustom));
        }

        return result;
    }

    public static bool TryValidateCustomShortcut(
        BrowserShortcutCommand command,
        string? rawChord,
        IReadOnlyDictionary<string, string>? existingCustomShortcuts,
        string? configuredPaletteShortcut,
        out string normalizedChord,
        out string? error)
    {
        normalizedChord = string.Empty;
        error = null;

        if (!KeyChord.TryParse(rawChord, out var chord) || !IsValidCustomBindingChord(chord))
        {
            error = "Use a combination with Ctrl, Alt, or a function key (F2/F3/F5/F11/F12). Standard text editing keys (Ctrl+C/V/X/Z/A) cannot be overridden.";
            return false;
        }

        normalizedChord = chord.ToDisplayString();

        var paletteDisplay = NormalizeCommandPaletteShortcut(configuredPaletteShortcut);
        if (command != BrowserShortcutCommand.OpenCommandPalette &&
            KeyChord.TryParse(paletteDisplay, out var palChord) &&
            palChord == chord)
        {
            error = $"'{normalizedChord}' is already assigned to Command Palette.";
            return false;
        }

        if (existingCustomShortcuts is not null)
        {
            foreach (var kv in existingCustomShortcuts)
            {
                if (Enum.TryParse<BrowserShortcutCommand>(kv.Key, true, out var otherCmd) &&
                    otherCmd != command &&
                    KeyChord.TryParse(kv.Value, out var otherChord) &&
                    otherChord == chord)
                {
                    error = $"'{normalizedChord}' is already assigned to {otherCmd}.";
                    return false;
                }
            }
        }

        var existingDefault = FixedBindings.FirstOrDefault(b => b.Chord == chord && b.Command != command);
        if (existingDefault is not null)
        {
            bool defaultWasRebound = existingCustomShortcuts is not null &&
                existingCustomShortcuts.TryGetValue(existingDefault.Command.ToString(), out var rebound) &&
                KeyChord.TryParse(rebound, out var rChord) &&
                rChord != chord;
            if (!defaultWasRebound)
            {
                error = $"'{normalizedChord}' conflicts with {existingDefault.Command}. Rebind or choose another key.";
                return false;
            }
        }

        return true;
    }

    private static bool IsValidCustomBindingChord(KeyChord chord)
    {
        if (chord.Modifiers == ShortcutModifiers.Alt && chord.VirtualKey == VkSpace)
        {
            return false;
        }

        if (chord.Modifiers == ShortcutModifiers.None &&
            chord.VirtualKey is not (VkF2 or VkF3 or VkF5 or VkF6 or VkF11 or VkF12))
        {
            return false;
        }

        if (chord.Modifiers == ShortcutModifiers.Control &&
            chord.VirtualKey is 0x41 or 0x43 or 0x56 or 0x58 or 0x59 or 0x5A)
        {
            return false;
        }

        return true;
    }

    public static IEnumerable<KeyChord> GetAllAcceleratorsToRegister(string? configuredPaletteShortcut = null)
    {
        foreach (var b in FixedBindings)
        {
            yield return b.Chord;
        }

        var normalized = NormalizeCommandPaletteShortcut(configuredPaletteShortcut);
        if (KeyChord.TryParse(normalized, out var paletteChord))
        {
            yield return paletteChord;
        }
    }

    internal static bool TryParseVirtualKey(string token, out int vk)
    {
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                vk = c;
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                vk = c;
                return true;
            }
        }

        vk = token.ToUpperInvariant() switch
        {
            "SPACE" => VkSpace,
            "TAB" => VkTab,
            "F2" => VkF2,
            "F3" => VkF3,
            "F4" => VkF4,
            "F5" => VkF5,
            "F6" => VkF6,
            "F11" => VkF11,
            "F12" => VkF12,
            "DELETE" or "DEL" => VkDelete,
            "HOME" => VkHome,
            "LEFT" => VkLeft,
            "RIGHT" => VkRight,
            "PAGEUP" => VkPageUp,
            "PAGEDOWN" => VkPageDown,
            "COMMA" or "," => VkOemComma,
            "\\" or "BACKSLASH" => VkOemBackslash,
            "+" or "PLUS" => VkOemPlus,
            "-" or "MINUS" => VkOemMinus,
            _ => 0
        };

        return vk != 0;
    }

    internal static string FormatVirtualKey(int vk) => vk switch
    {
        >= VkA and <= VkA + 25 => ((char)vk).ToString(),
        >= Vk0 and <= Vk9 => ((char)vk).ToString(),
        >= VkNumPad0 and <= VkNumPad9 => $"NumPad{vk - VkNumPad0}",
        VkSpace => "Space",
        VkTab => "Tab",
        VkF2 => "F2",
        VkF3 => "F3",
        VkF4 => "F4",
        VkF5 => "F5",
        VkF6 => "F6",
        VkF11 => "F11",
        VkF12 => "F12",
        VkDelete => "Delete",
        VkHome => "Home",
        VkLeft => "Left",
        VkRight => "Right",
        VkPageUp => "PageUp",
        VkPageDown => "PageDown",
        VkOemComma => ",",
        VkOemBackslash => "\\",
        VkOemPlus or VkAdd => "+",
        VkOemMinus or VkSubtract => "-",
        VkBrowserBack => "BrowserBack",
        VkBrowserForward => "BrowserForward",
        _ => $"VK_{vk:X2}"
    };

    private static IReadOnlyList<ShortcutBinding> BuildFixedBindings()
    {
        const ShortcutModifiers Ctrl = ShortcutModifiers.Control;
        const ShortcutModifiers Shift = ShortcutModifiers.Shift;
        const ShortcutModifiers Alt = ShortcutModifiers.Alt;
        const ShortcutModifiers CtrlShift = Ctrl | Shift;
        const ShortcutModifiers CtrlAlt = Ctrl | Alt;
        const ShortcutModifiers None = ShortcutModifiers.None;

        var list = new List<ShortcutBinding>
        {
            // Tab management
            new(BrowserShortcutCommand.NewTab, new KeyChord(VkT, Ctrl)),
            new(BrowserShortcutCommand.CloseTab, new KeyChord(VkW, Ctrl)),
            new(BrowserShortcutCommand.CloseTab, new KeyChord(VkF4, Ctrl)),
            new(BrowserShortcutCommand.ReopenClosedTab, new KeyChord(VkT, CtrlShift)),
            new(BrowserShortcutCommand.DuplicateTab, new KeyChord(VkD, CtrlShift)),
            new(BrowserShortcutCommand.NextTab, new KeyChord(VkTab, Ctrl)),
            new(BrowserShortcutCommand.NextTab, new KeyChord(VkPageDown, Ctrl)),
            new(BrowserShortcutCommand.PreviousTab, new KeyChord(VkTab, CtrlShift)),
            new(BrowserShortcutCommand.PreviousTab, new KeyChord(VkPageUp, Ctrl)),

            // Tab numeric switching (standard + numpad)
            new(BrowserShortcutCommand.SwitchToLastTab, new KeyChord(Vk9, Ctrl)),
            new(BrowserShortcutCommand.SwitchToLastTab, new KeyChord(VkNumPad9, Ctrl)),

            // Address & search focus (Ctrl+K matches Chrome/Edge omnibox search)
            new(BrowserShortcutCommand.FocusAddressBar, new KeyChord(VkL, Ctrl)),
            new(BrowserShortcutCommand.FocusAddressBar, new KeyChord(VkD, Alt)),
            new(BrowserShortcutCommand.FocusSearchBar, new KeyChord(VkK, Ctrl)),
            new(BrowserShortcutCommand.FocusSearchBar, new KeyChord(VkE, Ctrl)),

            // Navigation & page reload
            new(BrowserShortcutCommand.GoBack, new KeyChord(VkLeft, Alt)),
            new(BrowserShortcutCommand.GoBack, new KeyChord(VkBrowserBack, None)),
            new(BrowserShortcutCommand.GoForward, new KeyChord(VkRight, Alt)),
            new(BrowserShortcutCommand.GoForward, new KeyChord(VkBrowserForward, None)),
            new(BrowserShortcutCommand.Reload, new KeyChord(VkR, Ctrl)),
            new(BrowserShortcutCommand.Reload, new KeyChord(VkF5, None)),
            new(BrowserShortcutCommand.HardReload, new KeyChord(VkR, CtrlShift)),
            new(BrowserShortcutCommand.HardReload, new KeyChord(VkF5, Ctrl)),

            // Find, Bookmarks, History, Downloads
            new(BrowserShortcutCommand.FindOnPage, new KeyChord(VkF, Ctrl)),
            new(BrowserShortcutCommand.FindNext, new KeyChord(VkF3, None)),
            new(BrowserShortcutCommand.FindPrevious, new KeyChord(VkF3, Shift)),
            new(BrowserShortcutCommand.BookmarkPage, new KeyChord(VkD, Ctrl)),
            new(BrowserShortcutCommand.OpenBookmarks, new KeyChord(VkO, CtrlShift)),
            new(BrowserShortcutCommand.ToggleBookmarksBar, new KeyChord(VkB, CtrlShift)),
            new(BrowserShortcutCommand.OpenHistory, new KeyChord(VkH, Ctrl)),
            new(BrowserShortcutCommand.OpenDownloads, new KeyChord(VkJ, Ctrl)),

            // Windows & fullscreen
            new(BrowserShortcutCommand.NewWindow, new KeyChord(VkN, Ctrl)),
            new(BrowserShortcutCommand.NewPrivateWindow, new KeyChord(VkN, CtrlShift)),
            new(BrowserShortcutCommand.CloseWindow, new KeyChord(VkW, CtrlShift)),
            new(BrowserShortcutCommand.GoHome, new KeyChord(VkHome, Alt)),
            new(BrowserShortcutCommand.ToggleFullScreen, new KeyChord(VkF11, None)),

            // Zoom (handles standard, Shift+=, and Numpad keys)
            new(BrowserShortcutCommand.ZoomIn, new KeyChord(VkOemPlus, Ctrl)),
            new(BrowserShortcutCommand.ZoomIn, new KeyChord(VkOemPlus, CtrlShift)),
            new(BrowserShortcutCommand.ZoomIn, new KeyChord(VkAdd, Ctrl)),
            new(BrowserShortcutCommand.ZoomOut, new KeyChord(VkOemMinus, Ctrl)),
            new(BrowserShortcutCommand.ZoomOut, new KeyChord(VkSubtract, Ctrl)),
            new(BrowserShortcutCommand.ResetZoom, new KeyChord(Vk0, Ctrl)),
            new(BrowserShortcutCommand.ResetZoom, new KeyChord(VkNumPad0, Ctrl)),

            // Page actions & Privacy
            new(BrowserShortcutCommand.Print, new KeyChord(VkP, Ctrl)),
            new(BrowserShortcutCommand.SavePage, new KeyChord(VkS, Ctrl)),
            new(BrowserShortcutCommand.OpenFile, new KeyChord(VkO, Ctrl)),
            new(BrowserShortcutCommand.ClearBrowsingData, new KeyChord(VkDelete, CtrlShift)),

            // Mew native UX controls
            new(BrowserShortcutCommand.ToggleSidebar, new KeyChord(VkB, Ctrl), DeferToWebEditable: true),
            new(BrowserShortcutCommand.ToggleSplitView, new KeyChord(VkOemBackslash, Ctrl)),
            new(BrowserShortcutCommand.ToggleReaderMode, new KeyChord(VkR, CtrlAlt)),
            new(BrowserShortcutCommand.OpenDevTools, new KeyChord(VkF12, None)),
            new(BrowserShortcutCommand.OpenDevTools, new KeyChord(VkI, CtrlShift)),
            new(BrowserShortcutCommand.ViewPageSource, new KeyChord(VkU, Ctrl)),
            new(BrowserShortcutCommand.OpenSettings, new KeyChord(VkOemComma, Ctrl))
        };

        for (int i = 0; i < 8; i++)
        {
            var cmd = (BrowserShortcutCommand)((int)BrowserShortcutCommand.SwitchToTab1 + i);
            list.Add(new ShortcutBinding(cmd, new KeyChord(Vk1 + i, Ctrl)));
            list.Add(new ShortcutBinding(cmd, new KeyChord(VkNumPad1 + i, Ctrl)));
        }

        return list;
    }
}
