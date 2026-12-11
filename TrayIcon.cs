using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Hardcodet.Wpf.TaskbarNotification.Interop;
using Icon = System.Drawing.Icon;
using Point = System.Windows.Point;

namespace BBPet;

internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8000 + 1;
    private const int ContextMenuMessage = 0x007B;
    private const int LeftDoubleClick = 0x0203;
    private const int RightButtonUp = 0x0205;
    private const int NullMessage = 0;
    private const int WordBits = 16;
    private const int WordMask = 0xFFFF;
    private const int MaxBalloonTitle = 63;
    private const int MaxBalloonText = 255;
    private const IconDataMembers GuidFlag = (IconDataMembers)0x20;
    private readonly ContextMenu menu;
    private readonly Action activate;
    private readonly HwndSource source;
    private readonly uint taskbarCreated;
    private NotifyIconData data;
    private bool modernCallbacks;

    public TrayIcon(Icon icon, ContextMenu menu, Action activate)
    {
        this.menu = menu;
        this.activate = activate;
        source = new HwndSource(new HwndSourceParameters("BBPet notification area")
        {
            WindowStyle = 0, Width = 0, Height = 0
        });
        source.AddHook(HandleMessage);
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        if (taskbarCreated == 0)
            ConfigurationStore.Log("无法订阅 Windows 托盘重建消息");
        data = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            WindowHandle = source.Handle,
            ValidMembers = GuidFlag | IconDataMembers.Icon | IconDataMembers.Tip | IconDataMembers.Message |
                IconDataMembers.UseLegacyToolTips,
            CallbackMessageId = CallbackMessage,
            IconHandle = icon.Handle,
            ToolTipText = "蓝电兽 BBPet",
            TaskbarIconGuid = IconIdForPath(Environment.ProcessPath ?? AppContext.BaseDirectory)
        };
        menu.Closed += OnMenuClosed;
        Register();
    }

    public bool IsRegistered { get; private set; }
    public Guid Id => data.TaskbarIconGuid;

    internal static Guid IconIdForPath(string executablePath)
    {
        // Explorer associates an unsigned icon GUID with its executable path.
        string identity = "BBPet.TrayIcon/v1\n" + Path.GetFullPath(executablePath).ToUpperInvariant();
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, Marshal.SizeOf<Guid>()));
    }

    private void Register()
    {
        IsRegistered = ShellNotifyIcon(NotifyCommand.Add, ref data);
        if (!IsRegistered)
        {
            ConfigurationStore.Log("注册 Windows 托盘图标失败");
            return;
        }
        var version = data;
        version.ValidMembers = GuidFlag;
        version.VersionOrTimeout = (uint)NotifyIconVersion.Vista;
        modernCallbacks = ShellNotifyIcon(NotifyCommand.SetVersion, ref version);
    }

    public void ShowWarning(string title, string text)
    {
        if (!IsRegistered)
            return;
        var alert = data;
        alert.ValidMembers = GuidFlag | IconDataMembers.Info;
        alert.BalloonTitle = title[..Math.Min(title.Length, MaxBalloonTitle)];
        alert.BalloonText = text[..Math.Min(text.Length, MaxBalloonText)];
        alert.BalloonFlags = BalloonFlags.Warning;
        if (!ShellNotifyIcon(NotifyCommand.Modify, ref alert))
            ConfigurationStore.Log("发送 Windows 托盘通知失败");
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (taskbarCreated != 0 && message == taskbarCreated)
            Register();
        if (message != CallbackMessage)
            return IntPtr.Zero;

        int notification = (int)(lParam.ToInt64() & WordMask);
        if (notification == LeftDoubleClick)
            activate();
        else if (notification == (modernCallbacks ? ContextMenuMessage : RightButtonUp))
            OpenMenu(hwnd, wParam);
        handled = true;
        return IntPtr.Zero;
    }

    private void OpenMenu(IntPtr hwnd, IntPtr position)
    {
        if (menu.IsOpen)
            return;
        SetForegroundWindow(hwnd);
        menu.Placement = modernCallbacks ? PlacementMode.AbsolutePoint : PlacementMode.MousePoint;
        if (modernCallbacks)
        {
            long packed = position.ToInt64();
            var point = new Point(unchecked((short)packed), unchecked((short)(packed >> WordBits)));
            point = source.CompositionTarget.TransformFromDevice.Transform(point);
            menu.HorizontalOffset = point.X;
            menu.VerticalOffset = point.Y;
        }
        menu.IsOpen = true;
        if (PresentationSource.FromVisual(menu) is HwndSource popup)
            SetForegroundWindow(popup.Handle);
        menu.Focus();
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        // Posting WM_NULL lets the shell track dismissal of the foreground popup.
        if (!PostMessage(source.Handle, NullMessage, IntPtr.Zero, IntPtr.Zero))
            ConfigurationStore.Log("通知 Windows 托盘菜单已关闭失败");
    }

    public void Dispose()
    {
        if (source.IsDisposed)
            return;
        menu.Closed -= OnMenuClosed;
        menu.IsOpen = false;
        data.ValidMembers = GuidFlag;
        if (IsRegistered && !ShellNotifyIcon(NotifyCommand.Delete, ref data))
            ConfigurationStore.Log("注销 Windows 托盘图标失败");
        source.Dispose();
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(NotifyCommand command, ref NotifyIconData icon);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
