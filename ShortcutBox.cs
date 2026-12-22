using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BBPet;

// Records the key combination pressed while it has keyboard focus. Windows keeps combinations that are registered
// as global hotkeys, and most Win combinations, from reaching the window. Only a low-level hook can see them,
// so one is installed for as long as this box has focus.
internal sealed class ShortcutBox : TextBox
{
    private const int LowLevelKeyboardHook = 13;
    private const int KeyDownMessage = 0x0100;
    private const int SystemKeyDownMessage = 0x0104;
    private const string EmptyText = "未设置";
    private const string WaitingText = "请按下组合键";
    private const string InvalidText = "请搭配 Ctrl、Alt 或 Win";

    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(nameof(Shortcut),
        typeof(HotkeyBinding), typeof(ShortcutBox), new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (box, _) => ((ShortcutBox)box).ShowShortcut()));

    // The native hook does not keep the delegate alive.
    private readonly HookProcedure procedure;
    private readonly HashSet<Key> swallowed = [];
    private IntPtr hook;

    public ShortcutBox()
    {
        procedure = HandleKey;
        IsReadOnly = true;
        IsUndoEnabled = false;
        ContextMenu = null;
        InputMethod.SetIsInputMethodEnabled(this, false);
        Unloaded += (_, _) => StopRecording();
        ShowShortcut();
    }

    public HotkeyBinding? Shortcut
    {
        get => (HotkeyBinding?)GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    private void ShowShortcut() => Text = Shortcut?.Display ?? (hook != IntPtr.Zero ? WaitingText : EmptyText);

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookEx(LowLevelKeyboardHook, procedure, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
            ConfigurationStore.Log("无法录入快捷键", new Win32Exception(Marshal.GetLastWin32Error()));
        ShowShortcut();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        StopRecording();
    }

    // Releasing Alt alone would otherwise open the window's system menu.
    protected override void OnPreviewKeyDown(KeyEventArgs e) => IgnoreAlt(e);
    protected override void OnPreviewKeyUp(KeyEventArgs e) => IgnoreAlt(e);
    private static void IgnoreAlt(KeyEventArgs e) => e.Handled |= e.SystemKey is Key.LeftAlt or Key.RightAlt;

    private void StopRecording()
    {
        if (hook == IntPtr.Zero)
            return;
        if (!UnhookWindowsHookEx(hook))
            ConfigurationStore.Log("无法结束快捷键录入", new Win32Exception(Marshal.GetLastWin32Error()));
        hook = IntPtr.Zero;
        swallowed.Clear();
        ShowShortcut();
    }

    private IntPtr HandleKey(int code, IntPtr message, ref KeyboardInput input)
    {
        bool down = message is KeyDownMessage or SystemKeyDownMessage;
        return code >= 0 && Consume(KeyInterop.KeyFromVirtualKey((int)input.VirtualKey), down)
            ? 1 : CallNextHookEx(hook, code, message, ref input);
    }

    // Returns true to keep the key from the rest of the system.
    private bool Consume(Key key, bool down)
    {
        if (!down)
        {
            bool consumed = swallowed.Remove(key);
            // Keep the hint readable after Shift is released.
            if (HotkeyBinding.ModifierOf(key) is { } released && Text != InvalidText)
                ShowModifiers(HeldModifiers() & ~released);
            return consumed;
        }
        if (HotkeyBinding.ModifierOf(key) is { } pressed)
        {
            // Swallowing Win keeps the Start menu closed. Other modifiers pass so that Alt+Tab still works.
            if (pressed == ShortcutModifiers.Windows)
                swallowed.Add(key);
            ShowModifiers(HeldModifiers() | pressed);
            return pressed == ShortcutModifiers.Windows;
        }

        var binding = new HotkeyBinding(HeldModifiers(), key);
        if (IsNavigation(binding))
            return false;
        if (!swallowed.Add(key))
            return true;
        if (binding is { Modifiers: ShortcutModifiers.None, Key: Key.Back or Key.Delete })
            Record(null);
        else if (binding.IsValid())
            Record(binding);
        else
            Text = InvalidText;
        return true;
    }

    private void Record(HotkeyBinding? binding)
    {
        SetCurrentValue(ShortcutProperty, binding);
        ShowShortcut();
    }

    private void ShowModifiers(ShortcutModifiers held)
    {
        if (held == ShortcutModifiers.None)
            ShowShortcut();
        else
            Text = HotkeyBinding.ModifierLabel(held) + " + …";
    }

    private static bool IsNavigation(HotkeyBinding binding) => binding.Key switch
    {
        Key.Tab => (binding.Modifiers & (ShortcutModifiers.Control | ShortcutModifiers.Windows)) == 0,
        Key.Enter or Key.Escape => binding.Modifiers == ShortcutModifiers.None,
        Key.F4 => binding.Modifiers == ShortcutModifiers.Alt,
        _ => !HotkeyBinding.IsRecordable(binding.Key)
    };

    // The hook runs before WPF sees the key, so Keyboard.Modifiers would be out of date.
    private ShortcutModifiers HeldModifiers()
    {
        var held = ShortcutModifiers.None;
        foreach (var (modifier, keys) in HotkeyBinding.ModifierKeys)
            if (keys.Any(key => swallowed.Contains(key) || GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(key)) < 0))
                held |= modifier;
        return held;
    }

    private delegate IntPtr HookProcedure(int code, IntPtr message, ref KeyboardInput input);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int type, HookProcedure procedure, IntPtr module, uint thread);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, ref KeyboardInput input);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandle(string? name);
}
