using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace BBPet;

internal sealed class PetHotkeys : IDisposable
{
    private const int HotkeyMessage = 0x0312;
    private const uint Alt = 0x0001;
    private const uint Control = 0x0002;
    private const uint NoRepeat = 0x4000;
    private static readonly IntPtr MessageOnlyWindow = new(-3);
    private readonly HwndSource source;
    private readonly Dictionary<int, Action> actions = [];

    public PetHotkeys(Action start, Action stop, Action home)
    {
        source = new HwndSource(new HwndSourceParameters("BBPet shortcuts") { ParentWindow = MessageOnlyWindow });
        source.AddHook(HandleMessage);
        Register(1, Key.W, start);
        Register(2, Key.S, stop);
        Register(3, Key.H, home);
    }

    private void Register(int id, Key key, Action action)
    {
        if (RegisterHotKey(source.Handle, id, Alt | Control | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key)))
            actions.Add(id, action);
        else
            ConfigurationStore.Log($"无法注册快捷键 Ctrl+Alt+{key}", new Win32Exception(Marshal.GetLastWin32Error()));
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
        foreach (int id in actions.Keys)
        {
            if (!UnregisterHotKey(source.Handle, id))
                ConfigurationStore.Log("无法注销宠物快捷键", new Win32Exception(Marshal.GetLastWin32Error()));
        }
        source.Dispose();
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
