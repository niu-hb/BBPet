using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;

namespace BBPet;

internal sealed class App : Application
{
    private const string RestartArgument = "--recovered";
    private readonly ConfigurationStore store = new();
    private Configuration config = null!;
    private PetCatalog catalog = null!;
    private BluetoothMonitor monitor = null!;
    private PetWindow pet = null!;
    private TaskbarIcon? tray;
    private System.Drawing.Icon? trayIcon;
    private SettingsWindow? settings;
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? activationWait;
    private bool exiting;
    private static int recovering;

    [STAThread]
    public static void Main(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string instance = $@"Local\BBPet-{identity.User?.Value}";
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, instance + "-activate");
        using var mutex = new Mutex(false, instance);
        bool recovered = args.Contains(RestartArgument);
        bool owns;
        try { owns = mutex.WaitOne(recovered ? TimeSpan.FromSeconds(10) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns)
        {
            signal.Set();
            return;
        }

        try
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown, activate = signal };
            app.DispatcherUnhandledException += (_, e) =>
            {
                e.Handled = true;
                Recover(e.Exception, recovered);
                app.Quit(1);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Recover(e.ExceptionObject as Exception, recovered);
            app.Run();
        }
        finally { mutex.ReleaseMutex(); }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try { store.Initialize(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("无法写入软件同级的 data 目录。请将 BBPet 解压到有写入权限的目录后再启动。",
                "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Error);
            Quit(1);
            return;
        }
        config = store.Load();
        if (config.AutoStart)
            SettingsWindow.TrySetAutoStart(true);
        catalog = new();
        catalog.Refresh(config);
        monitor = new(config, Save, Dispatcher);
        pet = new(config, catalog.GetCurrent(config), Save, monitor.RequestRefresh);
        pet.Closing += (_, e) =>
        {
            if (exiting)
                return;
            e.Cancel = true;
            if (pet.IsVisible)
                TogglePet();
        };
        pet.ContextMenu = BuildMenu(trayMenu: false);
        MainWindow = pet;
        monitor.Changed += pet.UpdateDevices;
        monitor.Alert += (device, threshold) =>
        {
            pet.Notify(device, threshold);
            if (!pet.IsVisible)
                tray?.ShowBalloonTip("蓝电兽", $"{device.Name} 快没电啦（{device.Battery}%）", BalloonIcon.Warning);
        };

        using var iconStream = typeof(App).Assembly.GetManifestResourceStream("BBPet.icon")!;
        using var originalIcon = new System.Drawing.Icon(iconStream);
        trayIcon = (System.Drawing.Icon)originalIcon.Clone();
        tray = new TaskbarIcon { ToolTipText = "蓝电兽 BBPet", Icon = trayIcon, ContextMenu = BuildMenu(true) };
        tray.TrayMouseDoubleClick += (_, _) => ShowPet();
        activationWait = ThreadPool.RegisterWaitForSingleObject(activate!, (_, _) =>
            Dispatcher.BeginInvoke(ShowPet), null, Timeout.Infinite, executeOnlyOnce: false);

        if (!config.Window.Hidden)
            pet.Show();
        monitor.Start(() => pet.IsVisible && pet.IsExpanded);
        SystemEvents.PowerModeChanged += OnPowerChanged;

        if (!config.FirstRunDone)
        {
            Dispatcher.BeginInvoke(() =>
            {
                ShowHelp();
                config.FirstRunDone = true;
                Save();
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        activationWait?.Unregister(null);
        monitor?.Dispose();
        tray?.Dispose();
        trayIcon?.Dispose();
        base.OnExit(e);
    }

    private System.Windows.Controls.ContextMenu BuildMenu(bool trayMenu)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var visibility = Add("隐藏", TogglePet);
        if (trayMenu)
        {
            menu.Opened += (_, _) => visibility.Header = pet.IsVisible ? "隐藏" : "显示";
        }
        Add("立即刷新", monitor.RequestRefresh);
        Add("设置", ShowSettings);
        if (trayMenu)
            Add("帮助", ShowHelp);
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("退出", () => Quit());
        return menu;

        System.Windows.Controls.MenuItem Add(string label, Action action)
        {
            var item = new System.Windows.Controls.MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
    }

    private void Quit(int code = 0)
    {
        exiting = true;
        Shutdown(code);
    }

    private void TogglePet()
    {
        if (!pet.IsVisible)
        {
            ShowPet();
            return;
        }
        pet.Collapse();
        pet.Hide();
        config.Window = config.Window with { Hidden = true };
        Save();
    }

    private void ShowPet()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        if (!pet.IsVisible)
            pet.Show();
        pet.Activate();
        config.Window = config.Window with { Hidden = false };
        Save();
    }

    private void ShowSettings()
    {
        if (settings is not null)
        {
            settings.Activate();
            return;
        }
        catalog.Refresh(config);
        settings = new(config, catalog, monitor.Devices, () =>
        {
            Save();
            pet.ApplySettings(catalog.GetCurrent(config));
            monitor.RefreshView();
            monitor.RequestRefresh();
        });
        settings.Closed += (_, _) => settings = null;
        settings.Show();
    }

    private static void ShowHelp() => MessageBox.Show(
        "第一次点击蓝电兽会展开蓝牙电量，第二次点击会逐个吃掉设备球。\n\n" +
        "拖动宠物可移动位置。右键宠物或托盘图标可刷新、调整设置和退出。\n\n" +
        "BBPet 优先读取 Windows 设备电量属性，必要时读取已连接 BLE 设备的标准电池服务。灰色问号表示电量未知。\n" +
        "将自定义形象放到软件同级的 data\\pets，即可在设置中选择。",
        "蓝电兽 · 使用帮助", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatcher.BeginInvoke(monitor.RequestRefresh);
    }

    private void Save() => store.Save(config);

    internal static string LaunchCommand() => string.Join(" ", LaunchParts().Select(x => $"\"{x}\""));

    private static string[] LaunchParts()
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径。");
        return Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [executable, typeof(App).Assembly.Location] : [executable];
    }

    private static void Recover(Exception? error, bool recovered)
    {
        if (Interlocked.Exchange(ref recovering, 1) != 0)
            return;
        ConfigurationStore.Log("应用发生未处理异常", error);
        if (recovered)
            return;
        try
        {
            var parts = LaunchParts();
            var launch = new ProcessStartInfo(parts[0]) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in parts.Skip(1).Append(RestartArgument))
                launch.ArgumentList.Add(argument);
            using var process = Process.Start(launch);
        }
        catch (Exception failure) { ConfigurationStore.Log("自动恢复启动失败", failure); }
    }
}
