using System.Runtime.InteropServices;
using System.Text;

namespace BBPet;

// Recognizes another application that covers a whole monitor.
internal static class FullscreenWindow
{
    private const int ExtendedFrameBounds = 9;
    private const int WindowStyle = -16;
    private const int CaptionStyle = 0x00C00000;
    private const int EdgeTolerance = 2;
    private const int ClassNameCapacity = 256;

    // Keep the last decision during the brief gap while Windows switches foreground windows.
    public static bool? IsActive()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero)
            return null;

        GetWindowThreadProcessId(window, out uint process);
        if (process == (uint)Environment.ProcessId)
            return false;

        var className = new StringBuilder(ClassNameCapacity);
        GetClassName(window, className, className.Capacity);
        if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ||
            (IsZoomed(window) && (GetWindowLong(window, WindowStyle) & CaptionStyle) == CaptionStyle) ||
            MonitorWorkArea.BoundsForWindow(window) is not { } screen ||
            DwmGetWindowAttribute(window, ExtendedFrameBounds, out var frame, Marshal.SizeOf<NativeRect>()) < 0)
            return false;

        return frame.Left <= screen.Left + EdgeTolerance && frame.Top <= screen.Top + EdgeTolerance &&
            frame.Right >= screen.Right - EdgeTolerance && frame.Bottom >= screen.Bottom - EdgeTolerance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int capacity);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr window);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect frame, int size);
}
