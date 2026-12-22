using System.Runtime.InteropServices;
using System.Windows.Input;

namespace BBPet;

[Flags]
internal enum ShortcutModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

internal sealed record HotkeyBinding(ShortcutModifiers Modifiers, Key Key)
{
    private const ShortcutModifiers AllModifiers =
        ShortcutModifiers.Alt | ShortcutModifiers.Control | ShortcutModifiers.Shift | ShortcutModifiers.Windows;
    private const uint VirtualKeyToCharacter = 2;

    // In the order shown to the user.
    public static readonly (ShortcutModifiers Modifier, Key[] Keys)[] ModifierKeys =
    [
        (ShortcutModifiers.Windows, [Key.LWin, Key.RWin]), (ShortcutModifiers.Control, [Key.LeftCtrl, Key.RightCtrl]),
        (ShortcutModifiers.Alt, [Key.LeftAlt, Key.RightAlt]), (ShortcutModifiers.Shift, [Key.LeftShift, Key.RightShift])
    ];

    public static ShortcutModifiers? ModifierOf(Key key)
    {
        foreach (var (modifier, keys) in ModifierKeys)
            if (keys.Contains(key))
                return modifier;
        return null;
    }

    public static bool IsRecordable(Key key) => Enum.IsDefined(key) && KeyInterop.VirtualKeyFromKey(key) != 0 &&
        ModifierOf(key) is null && key is not (Key.CapsLock or Key.NumLock or Key.Scroll or Key.ImeProcessed);

    // A global hotkey takes the key away from every application, so keys used for typing need Ctrl, Alt or Win.
    private static bool WorksAlone(Key key) =>
        key is >= Key.F1 and <= Key.F24 or >= Key.BrowserBack and <= Key.LaunchApplication2 or Key.Pause or Key.PrintScreen;

    public bool IsValid() => (Modifiers & ~AllModifiers) == 0 && IsRecordable(Key) &&
        ((Modifiers & ~ShortcutModifiers.Shift) != 0 || WorksAlone(Key));

    public string Display => Modifiers == ShortcutModifiers.None
        ? KeyLabel(Key) : $"{ModifierLabel(Modifiers)} + {KeyLabel(Key)}";

    public static string ModifierLabel(ShortcutModifiers modifiers) => string.Join(" + ", ModifierKeys
        .Where(x => modifiers.HasFlag(x.Modifier))
        .Select(x => x.Modifier switch
        {
            ShortcutModifiers.Windows => "Win",
            ShortcutModifiers.Control => "Ctrl",
            _ => x.Modifier.ToString()
        }));

    private static string KeyLabel(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"小键盘 {key - Key.NumPad0}",
        Key.Multiply => "小键盘 *",
        Key.Add => "小键盘 +",
        Key.Subtract => "小键盘 -",
        Key.Decimal => "小键盘 .",
        Key.Divide => "小键盘 /",
        Key.Left => "←",
        Key.Up => "↑",
        Key.Right => "→",
        Key.Down => "↓",
        Key.Space => "空格",
        Key.Enter => "Enter",
        Key.Back => "Backspace",
        // These enum members have aliases, and ToString may return the less familiar one.
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.PrintScreen => "PrintScreen",
        // The character on a punctuation key depends on the keyboard layout.
        >= Key.Oem1 and <= Key.Oem102 when MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), VirtualKeyToCharacter)
            is > ' ' and < char.MaxValue and var character => ((char)character).ToString(),
        _ => key.ToString()
    };

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW", ExactSpelling = true)]
    private static extern uint MapVirtualKey(uint code, uint type);
}

internal sealed record HotkeySettings(HotkeyBinding? Start, HotkeyBinding? Stop, HotkeyBinding? Home, HotkeyBinding? SwitchPet = null)
{
    private const ShortcutModifiers DefaultModifiers = ShortcutModifiers.Control | ShortcutModifiers.Alt;
    // Ctrl+Alt+W belongs to WeChat.
    public static readonly HotkeySettings Default = new(new(DefaultModifiers, Key.G),
        new(DefaultModifiers, Key.S), new(DefaultModifiers, Key.H), new(DefaultModifiers, Key.P));

    // Values, Labels and the commands passed to PetHotkeys share this order.
    public static readonly string[] Labels = ["开始散步", "原地卧趴", "回到右下角", "切换形象"];
    public HotkeyBinding?[] Values() => [Start, Stop, Home, SwitchPet];

    public bool IsValid() => Bindings().All(x => x.IsValid()) && Bindings().Distinct().Count() == Bindings().Count();

    public IEnumerable<HotkeyBinding> Bindings() => Values().OfType<HotkeyBinding>();
}
