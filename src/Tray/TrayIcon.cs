using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification.Interop;
using Icon = System.Drawing.Icon;

namespace BBPet;

// The icon in the notification area, its hover tip and its Windows notifications.
internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8000 + 1;
    private const int ContextMenuMessage = 0x007B;
    private const int LeftButtonUp = 0x0202;
    private const int LeftDoubleClick = 0x0203;
    private const int RightButtonUp = 0x0205;
    private const int NotificationClicked = 0x0405;
    private const int WordBits = 16;
    private const int WordMask = 0xFFFF;
    private const int MaxBalloonTitle = 63;
    private const int MaxBalloonText = 255;
    private const IconDataMembers GuidFlag = (IconDataMembers)0x20;
    private readonly FlyoutWindow menu;
    private readonly Action toggle;
    private readonly HwndSource source;
    private readonly uint taskbarCreated;
    private Icon icon;
    private NotifyIconData data;
    private bool modernCallbacks;
    private bool ignoreNextRelease;
    private Action? notificationClick;

    public TrayIcon(Icon icon, FlyoutWindow menu, Action toggle)
    {
        this.menu = menu;
        this.toggle = toggle;
        this.icon = (Icon)icon.Clone();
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
            IconHandle = this.icon.Handle,
            ToolTipText = TrayBatteryTip.Title,
            TaskbarIconGuid = IconIdForPath(Environment.ProcessPath ?? AppContext.BaseDirectory)
        };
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
        // Windows also broadcasts TaskbarCreated when the display DPI changes. The icon still exists then, so Add fails.
        IsRegistered = ShellNotifyIcon(NotifyCommand.Add, ref data) || ShellNotifyIcon(NotifyCommand.Modify, ref data);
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

    public void UpdateIcon(Icon replacement)
    {
        var next = (Icon)replacement.Clone();
        var update = data;
        // Explorer drops the hover tip if an icon update does not ask for it again.
        update.ValidMembers = GuidFlag | IconDataMembers.Icon | IconDataMembers.UseLegacyToolTips;
        update.IconHandle = next.Handle;
        if (IsRegistered && !ShellNotifyIcon(NotifyCommand.Modify, ref update))
            ConfigurationStore.Log("更新 Windows 托盘图标失败");

        // Explorer may be restarting. Its next registration should still use the selected pet.
        data.IconHandle = next.Handle;
        icon.Dispose();
        icon = next;
    }

    public void UpdateTip(string text)
    {
        if (data.ToolTipText == text)
            return;
        // Keep the text for the next registration if Explorer is restarting.
        data.ToolTipText = text;
        var update = data;
        update.ValidMembers = GuidFlag | IconDataMembers.Tip | IconDataMembers.UseLegacyToolTips;
        if (IsRegistered && !ShellNotifyIcon(NotifyCommand.Modify, ref update))
            ConfigurationStore.Log("更新 Windows 托盘提示失败");
    }

    public void ShowNotification(string title, string text, BalloonFlags flags, Action? clicked = null)
    {
        if (!IsRegistered)
            return;
        var alert = data;
        alert.ValidMembers = GuidFlag | IconDataMembers.Info;
        alert.BalloonTitle = title[..Math.Min(title.Length, MaxBalloonTitle)];
        alert.BalloonText = text[..Math.Min(text.Length, MaxBalloonText)];
        alert.BalloonFlags = flags;
        if (!ShellNotifyIcon(NotifyCommand.Modify, ref alert))
            ConfigurationStore.Log("发送 Windows 托盘通知失败");
        // Windows does not say which notification was clicked, so a click belongs to the latest one.
        notificationClick = clicked;
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (taskbarCreated != 0 && message == taskbarCreated)
            Register();
        if (message != CallbackMessage)
            return IntPtr.Zero;

        int notification = (int)(lParam.ToInt64() & WordMask);
        if (notification == LeftDoubleClick)
            // The first click has already acted. The release that follows must not undo it.
            ignoreNextRelease = true;
        else if (notification == LeftButtonUp)
        {
            if (!ignoreNextRelease)
                toggle();
            ignoreNextRelease = false;
        }
        else if (notification == NotificationClicked)
        {
            if (notificationClick is { } clicked)
                source.Dispatcher.BeginInvoke(DispatcherPriority.Background, clicked);
        }
        else if (notification == (modernCallbacks ? ContextMenuMessage : RightButtonUp))
        {
            // Let Explorer finish the triggering mouse message before activating the tray menu.
            source.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => OpenMenu(wParam));
        }
        handled = true;
        return IntPtr.Zero;
    }

    private void OpenMenu(IntPtr position)
    {
        if (source.IsDisposed)
            return;
        if (modernCallbacks)
        {
            long packed = position.ToInt64();
            menu.OpenAt(unchecked((short)packed), unchecked((short)(packed >> WordBits)));
        }
        else if (GetCursorPos(out var cursor))
            menu.OpenAt(cursor.X, cursor.Y);
        else
            ConfigurationStore.Log("无法读取托盘菜单的光标位置");
    }

    public static System.Windows.Point Cursor()
    {
        if (!GetCursorPos(out var cursor))
            ConfigurationStore.Log("无法读取光标位置");
        return new(cursor.X, cursor.Y);
    }

    public void Dispose()
    {
        if (source.IsDisposed)
            return;
        data.ValidMembers = GuidFlag;
        if (IsRegistered && !ShellNotifyIcon(NotifyCommand.Delete, ref data))
            ConfigurationStore.Log("注销 Windows 托盘图标失败");
        source.Dispose();
        icon.Dispose();
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(NotifyCommand command, ref NotifyIconData icon);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out System.Drawing.Point point);
}
