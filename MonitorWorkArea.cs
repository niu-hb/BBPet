using System.Runtime.InteropServices;
using System.Windows;

namespace BBPet;

internal static class MonitorWorkArea
{
    private const uint NearestMonitor = 2;

    public static Rect? At(Point pixels) => Find(pixels) is { } info ? ToRect(info.Work) : null;

    public static Rect? BoundsAt(Point pixels) => Find(pixels) is { } info ? ToRect(info.Monitor) : null;

    private static MonitorInfo? Find(Point pixels)
    {
        IntPtr monitor = MonitorFromPoint(new NativePoint((int)Math.Round(pixels.X), (int)Math.Round(pixels.Y)),
            NearestMonitor);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return null;
        return info;
    }

    public static Rect? BoundsForWindow(IntPtr window)
    {
        IntPtr monitor = MonitorFromWindow(window, 0);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return null;
        return ToRect(info.Monitor);
    }

    private static Rect ToRect(NativeRect bounds) =>
        new(new Point(bounds.Left, bounds.Top), new Point(bounds.Right, bounds.Bottom));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
