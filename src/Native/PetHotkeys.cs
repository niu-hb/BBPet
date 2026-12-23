using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace BBPet;

// Global hotkeys that control the pet.
internal sealed class PetHotkeys : IDisposable
{
    private const int HotkeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private const int MaxApplicationId = 0xBFFF;
    private const int AlreadyRegistered = 1409;
    private static readonly IntPtr MessageOnlyWindow = new(-3);
    private readonly HwndSource source;
    private readonly Action[] commands;
    private readonly Dictionary<HotkeyBinding, int> registrations = [];
    private readonly Dictionary<int, Action> actions = [];

    public PetHotkeys(HotkeySettings settings, params Action[] commands)
    {
        this.commands = commands;
        source = new HwndSource(new HwndSourceParameters("BBPet shortcuts") { ParentWindow = MessageOnlyWindow });
        source.AddHook(HandleMessage);
        RegisterPending(settings, registrations);
        BindActions(settings);
    }

    public bool IsRegistered(HotkeyBinding binding) => registrations.ContainsKey(binding);

    // Windows cannot tell whether a hotkey is taken without trying to register it.
    public bool IsAvailable(HotkeyBinding binding)
    {
        if (IsRegistered(binding))
            return true;
        int id = Enumerable.Range(1, MaxApplicationId).First(x => !registrations.ContainsValue(x));
        if (!TryRegister(id, binding))
            return false;
        Unregister(id);
        return true;
    }

    public string RetryMissing(HotkeySettings settings)
    {
        var failures = RegisterPending(settings, registrations);
        BindActions(settings);
        return string.Join(Environment.NewLine, failures);
    }

    public bool TryApply(HotkeySettings settings, Func<bool> commit, out string? error)
    {
        var added = new Dictionary<HotkeyBinding, int>();
        string[] failures = RegisterPending(settings, added);
        if (failures.Length > 0 || !commit())
        {
            foreach (int id in added.Values)
                Unregister(id);
            error = failures.Length > 0 ? string.Join(Environment.NewLine, failures) : null;
            return false;
        }

        // Keep existing registrations while probing new ones, including when actions swap keys.
        var requested = settings.Bindings().ToHashSet();
        foreach (var (binding, id) in registrations.Where(x => !requested.Contains(x.Key)).ToArray())
        {
            Unregister(id);
            registrations.Remove(binding);
        }
        foreach (var (binding, id) in added)
            registrations.Add(binding, id);
        BindActions(settings);
        error = null;
        return true;
    }

    private string[] RegisterPending(HotkeySettings settings, Dictionary<HotkeyBinding, int> added)
    {
        var errors = new List<string>();
        foreach (var binding in settings.Bindings().Where(x => !registrations.ContainsKey(x)))
        {
            int id = Enumerable.Range(1, MaxApplicationId).First(x => !registrations.ContainsValue(x) && !added.ContainsValue(x));
            if (TryRegister(id, binding))
            {
                added.Add(binding, id);
                continue;
            }
            int code = Marshal.GetLastWin32Error();
            var failure = new Win32Exception(code);
            ConfigurationStore.Log($"无法注册快捷键 {binding.Display}", failure);
            errors.Add(code == AlreadyRegistered ? $"{binding.Display} 已被占用，请改用其他组合。"
                : $"无法注册 {binding.Display}（Windows 错误 {code}）。");
        }
        return errors.ToArray();
    }

    private bool TryRegister(int id, HotkeyBinding binding) => RegisterHotKey(source.Handle, id,
        (uint)binding.Modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(binding.Key));

    private void BindActions(HotkeySettings settings)
    {
        actions.Clear();
        foreach (var (binding, command) in settings.Values().Zip(commands))
            if (binding is not null && registrations.TryGetValue(binding, out int id))
                actions.Add(id, command);
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == HotkeyMessage && actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        source.RemoveHook(HandleMessage);
        foreach (int id in registrations.Values)
            Unregister(id);
        source.Dispose();
    }

    private void Unregister(int id)
    {
        if (!UnregisterHotKey(source.Handle, id))
            ConfigurationStore.Log("无法注销宠物快捷键", new Win32Exception(Marshal.GetLastWin32Error()));
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
