using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace BBPet;

internal sealed class TrayMenuWindow : Window
{
    private const uint NearestMonitor = 2;
    private const uint KeepSizeOrderAndActivation = 0x0001 | 0x0004 | 0x0010;
    private readonly Action prepare;

    public TrayMenuWindow(Menu menu, Action prepare)
    {
        this.prepare = prepare;
        Title = "蓝电兽 · 托盘菜单";
        Content = menu;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Deactivated += (_, _) => Hide();
        AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) =>
        {
            if (IsVisible)
                Hide();
        }));
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Hide();
                e.Handled = true;
            }
        };
    }

    public void OpenAt(int x, int y)
    {
        if (IsVisible)
            return;
        prepare();
        // A real foreground window stays open after Explorer releases its mouse capture.
        // Position the transparent window before revealing it to avoid a flash at its old position.
        Opacity = 0;
        Show();
        UpdateLayout();
        PositionAt(x, y);
        Opacity = 1;
        Activate();
        ((Menu)Content).Focus();
    }

    private void PositionAt(int x, int y)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        IntPtr monitor = MonitorFromPoint(new NativePoint(x, y), NearestMonitor);
        if (GetWindowRect(hwnd, out var bounds) && monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
        {
            int width = bounds.Right - bounds.Left;
            int height = bounds.Bottom - bounds.Top;
            if (x + width > info.Work.Right)
                x -= width;
            if (y + height > info.Work.Bottom)
                y -= height;
            x = Math.Max(info.Work.Left, x);
            y = Math.Max(info.Work.Top, y);
        }
        if (!SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, KeepSizeOrderAndActivation))
            ConfigurationStore.Log("无法定位 Windows 托盘菜单");
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect bounds);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
