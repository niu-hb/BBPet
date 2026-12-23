using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BBPet;

// A borderless window that closes when it loses focus. Shows the tray menu and the battery details.
internal sealed class FlyoutWindow : Window
{
    private const uint KeepSizeOrderAndActivation = 0x0001 | 0x0004 | 0x0010;
    private readonly Action prepare;
    private Rect anchor;

    public FlyoutWindow(FrameworkElement content, Action prepare, string title)
    {
        this.prepare = prepare;
        Title = title;
        Content = content;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Deactivated += (_, _) => Hide();
        Closing += (_, e) =>
        {
            // A closed WPF window cannot be shown again. Application shutdown ignores this cancellation.
            e.Cancel = true;
            Dispatcher.BeginInvoke(Hide);
        };
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (IsVisible)
                PositionBeside(anchor);
        });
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

    public void OpenAt(int x, int y) => OpenBeside(new Rect(x, y, 0, 0));

    // The target is given in screen pixels.
    public void OpenBeside(Rect target)
    {
        if (IsVisible)
            return;
        anchor = target;
        prepare();
        // A real foreground window stays open after Explorer releases its mouse capture.
        // Position the transparent window before revealing it to avoid a flash at its old position.
        Opacity = 0;
        Show();
        UpdateLayout();
        PositionBeside(target);
        Opacity = 1;
        Activate();
        ((FrameworkElement)Content).Focus();
    }

    // Shows the new content of an open window without hiding it in between.
    public void MoveBeside(Rect target)
    {
        anchor = target;
        prepare();
        UpdateLayout();
        PositionBeside(target);
        Activate();
    }

    private void PositionBeside(Rect target)
    {
        int x = (int)target.Right;
        int y = (int)target.Top;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (GetWindowRect(hwnd, out var bounds) && MonitorWorkArea.At(target.TopLeft) is { } work)
        {
            int width = bounds.Right - bounds.Left;
            int height = bounds.Bottom - bounds.Top;
            if (x + width > work.Right)
                x = (int)target.Left - width;
            if (y + height > work.Bottom)
                y = (int)target.Bottom - height;
            x = Math.Max((int)work.Left, x);
            y = Math.Max((int)work.Top, y);
        }
        if (!SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, KeepSizeOrderAndActivation))
            ConfigurationStore.Log("无法定位弹出窗口");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect bounds);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
