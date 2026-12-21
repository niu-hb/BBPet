using System.Windows.Input;

namespace BBPet;

[Flags]
internal enum ShortcutModifiers { Alt = 1, Control = 2, Shift = 4, Windows = 8 }

internal sealed record HotkeyBinding(ShortcutModifiers Modifiers, Key Key)
{
    public static readonly ShortcutModifiers[] ModifierChoices =
    [
        ShortcutModifiers.Control | ShortcutModifiers.Alt,
        ShortcutModifiers.Control | ShortcutModifiers.Shift,
        ShortcutModifiers.Alt | ShortcutModifiers.Shift,
        ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift,
        ShortcutModifiers.Windows | ShortcutModifiers.Shift,
        ShortcutModifiers.Windows | ShortcutModifiers.Control
    ];
    public static readonly Key[] KeyChoices = Enum.GetValues<Key>()
        .Where(key => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F11)
        .Distinct().ToArray();

    public bool IsValid() => ModifierChoices.Contains(Modifiers) && KeyChoices.Contains(Key);
    public string Display => $"{ModifierLabel(Modifiers)} + {KeyLabel(Key)}";

    public static string ModifierLabel(ShortcutModifiers modifiers)
    {
        var names = new List<string>();
        if (modifiers.HasFlag(ShortcutModifiers.Windows))
            names.Add("Win");
        if (modifiers.HasFlag(ShortcutModifiers.Control))
            names.Add("Ctrl");
        if (modifiers.HasFlag(ShortcutModifiers.Alt))
            names.Add("Alt");
        if (modifiers.HasFlag(ShortcutModifiers.Shift))
            names.Add("Shift");
        return string.Join(" + ", names);
    }

    public static string KeyLabel(Key key) => key is >= Key.D0 and <= Key.D9
        ? (key - Key.D0).ToString() : key.ToString();
}

internal sealed record HotkeySettings(HotkeyBinding? Start, HotkeyBinding? Stop, HotkeyBinding? Home, HotkeyBinding? SwitchPet = null)
{
    private const ShortcutModifiers DefaultModifiers = ShortcutModifiers.Control | ShortcutModifiers.Alt;
    public static readonly HotkeySettings Default = new(new(DefaultModifiers, Key.W),
        new(DefaultModifiers, Key.S), new(DefaultModifiers, Key.H), new(DefaultModifiers, Key.P));

    // Values, Labels and the commands passed to PetHotkeys share this order.
    public static readonly string[] Labels = ["开始散步", "原地卧趴", "回到右下角", "切换形象"];
    public HotkeyBinding?[] Values() => [Start, Stop, Home, SwitchPet];

    public bool IsValid() => Bindings().All(x => x.IsValid()) && Bindings().Distinct().Count() == Bindings().Count();

    public IEnumerable<HotkeyBinding> Bindings() => Values().OfType<HotkeyBinding>();
}
