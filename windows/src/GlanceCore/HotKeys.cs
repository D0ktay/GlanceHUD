namespace GlanceCore;

/// <summary>Modifier flags with the values RegisterHotKey expects (MOD_ALT, MOD_CONTROL, MOD_SHIFT, MOD_WIN).</summary>
[Flags]
public enum HotKeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
}

/// <summary>
/// One global hotkey. <see cref="VirtualKey"/> is a Windows virtual-key code; RegisterHotKey matches it
/// against the key the active keyboard layout produces, so 'I' and ',' follow the printed letter on any
/// layout. The alternate trigger instead names a physical key (<see cref="ScanCode"/>), whose virtual key
/// is looked up at startup — see <see cref="HotKeyPlan.Alternate"/>.
/// </summary>
public sealed record HotKeySpec(string Name, HotKeyModifiers Modifiers, uint VirtualKey, uint ScanCode, string Label)
{
    public const uint VkLeft = 0x25;
    public const uint VkUp = 0x26;
    public const uint VkRight = 0x27;
    public const uint VkDown = 0x28;
    public const uint VkI = 0x49;
    public const uint VkK = 0x4B;
    public const uint VkOemComma = 0xBC;

    /// <summary>Scancode of the key right of "Ş" on a Turkish-Q keyboard ("İ/i"; the ' key on US keyboards).</summary>
    public const uint TurkishDottedIScanCode = 0x28;

    /// <summary>Ctrl+I: capture the screen and ask. The key printed "I" on the active layout.</summary>
    public static readonly HotKeySpec Trigger = new("trigger", HotKeyModifiers.Control, VkI, 0, "Ctrl+I");

    /// <summary>
    /// Ctrl+İ: the same action on the Turkish-Q "İ/i" key. Its virtual key depends on the layout, so it is
    /// resolved from the scancode at startup (VirtualKey 0 here means "not resolved yet").
    /// </summary>
    public static readonly HotKeySpec TriggerAlternate =
        new("triggerAlternate", HotKeyModifiers.Control, 0, TurkishDottedIScanCode, "Ctrl+İ");

    /// <summary>Ctrl+,: show or hide the HUD without a new request. VK_OEM_COMMA is the key that types ",".</summary>
    public static readonly HotKeySpec Toggle = new("toggle", HotKeyModifiers.Control, VkOemComma, 0, "Ctrl+,");

    /// <summary>Ctrl+Alt+↑ / ↓: answer text half a point larger / smaller; Ctrl+Alt+←: back to <see cref="AppConfig.BaseFontSize"/>.</summary>
    public static readonly HotKeySpec FontLarger =
        new("fontLarger", HotKeyModifiers.Control | HotKeyModifiers.Alt, VkUp, 0, "Ctrl+Alt+↑");

    public static readonly HotKeySpec FontSmaller =
        new("fontSmaller", HotKeyModifiers.Control | HotKeyModifiers.Alt, VkDown, 0, "Ctrl+Alt+↓");

    public static readonly HotKeySpec FontReset =
        new("fontReset", HotKeyModifiers.Control | HotKeyModifiers.Alt, VkLeft, 0, "Ctrl+Alt+←");

    /// <summary>Ctrl+Alt+→: move the answer text between the bottom-right and bottom-left corners.</summary>
    public static readonly HotKeySpec CornerToggle =
        new("cornerToggle", HotKeyModifiers.Control | HotKeyModifiers.Alt, VkRight, 0, "Ctrl+Alt+→");

    /// <summary>Ctrl+Alt+K: quit the app.</summary>
    public static readonly HotKeySpec Quit =
        new("quit", HotKeyModifiers.Control | HotKeyModifiers.Alt, VkK, 0, "Ctrl+Alt+K");

    public static IReadOnlyList<HotKeySpec> All { get; } =
    [
        Trigger, TriggerAlternate, Toggle, FontLarger, FontSmaller, FontReset, CornerToggle, Quit,
    ];
}

public static class HotKeyPlan
{
    /// <summary>
    /// The alternate trigger with its virtual key filled in, or null when it should not be registered:
    /// the scancode maps to no key on this layout (0), or to a key another hotkey already uses with the same
    /// modifiers (e.g. a layout where that physical key already produces VK 'I').
    /// </summary>
    public static HotKeySpec? Alternate(uint resolvedVirtualKey)
    {
        if (resolvedVirtualKey == 0) return null;
        var alternate = HotKeySpec.TriggerAlternate with { VirtualKey = resolvedVirtualKey };
        foreach (var spec in HotKeySpec.All)
        {
            if (ReferenceEquals(spec, HotKeySpec.TriggerAlternate)) continue;
            if (spec.VirtualKey == alternate.VirtualKey && spec.Modifiers == alternate.Modifiers) return null;
        }
        return alternate;
    }
}
