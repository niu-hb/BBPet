using System.Windows.Input;

namespace BBPet;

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
