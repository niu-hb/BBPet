using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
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
    private TrayIcon? tray;
    private System.Drawing.Icon? trayIcon;
    private SettingsWindow? settings;
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? activationWait;
    private InstancePathServer? instancePathServer;
    private string executablePath = "";
    private string instancePipe = "";
    private bool exiting;
    private static int recovering;
    private ResourceDictionary? menuStyles;

    [STAThread]
    public static void Main(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        string instance = $@"Local\BBPet-{identity.User?.Value}";
        string pipe = $"BBPet-Path-{process.SessionId}-{identity.User?.Value}";
        string path = Path.GetFullPath(LaunchParts()[^1]);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, instance + "-activate");
        using var mutex = new Mutex(false, instance);
        bool recovered = args.Contains(RestartArgument);
        bool owns;
        try { owns = mutex.WaitOne(recovered ? TimeSpan.FromSeconds(10) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns)
        {
            signal.Set();
            string? runningPath = InstancePathServer.TryReadAsync(pipe).GetAwaiter().GetResult();
            if (runningPath is not null && !LaunchHistory.IsSamePath(runningPath, path))
                LaunchNotice.ShowRunningCopy(runningPath);
            return;
        }

        try
        {
            var app = new App
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown, activate = signal,
                executablePath = path, instancePipe = pipe
            };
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
        if (LaunchHistory.FindOtherCopy(executablePath) is string previous && !LaunchNotice.ConfirmOtherCopy(previous))
        {
            Quit();
            return;
        }
        try { store.Initialize(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ConfigurationStore.Log("初始化或迁移用户数据失败", error);
            MessageBox.Show("无法初始化或迁移 %AppData%\\BBPet 中的数据，请检查文件夹写入权限后重试。",
                "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Error);
            Quit(1);
            return;
        }
        config = store.Load();
        if (config.AutoStart)
            SettingsWindow.TrySetAutoStart(true, preserveExisting: true);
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
                tray?.ShowWarning("蓝电兽", $"{device.Name} 快没电啦（{device.Battery}%）");
        };

        using var iconStream = typeof(App).Assembly.GetManifestResourceStream("BBPet.icon")!;
        using var originalIcon = new System.Drawing.Icon(iconStream);
        trayIcon = (System.Drawing.Icon)originalIcon.Clone();
        tray = new TrayIcon(trayIcon, BuildMenu(true), ShowPet);
        activationWait = ThreadPool.RegisterWaitForSingleObject(activate!, (_, _) =>
            Dispatcher.BeginInvoke(ShowPet), null, Timeout.Infinite, executeOnlyOnce: false);

        if (!config.Window.Hidden || !tray.IsRegistered)
            pet.Show();
        monitor.Start(() => pet.IsVisible && pet.IsExpanded);
        SystemEvents.PowerModeChanged += OnPowerChanged;
        instancePathServer = new InstancePathServer(instancePipe, executablePath);
        if (tray.IsRegistered)
            LaunchHistory.Save(executablePath, tray.Id);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        instancePathServer?.Dispose();
        activationWait?.Unregister(null);
        monitor?.Dispose();
        tray?.Dispose();
        trayIcon?.Dispose();
        base.OnExit(e);
    }

    private System.Windows.Controls.ContextMenu BuildMenu(bool trayMenu)
    {
        var styles = menuStyles ??= new ResourceDictionary
        {
            Source = new Uri("/BBPet;component/MenuStyles.xaml", UriKind.Relative)
        };
        var menu = new System.Windows.Controls.ContextMenu { Style = (Style)styles["PetMenu"] };
        var visibility = Add("隐藏", "\uE890", TogglePet);
        if (trayMenu)
            menu.Opened += (_, _) => visibility.Header = pet.IsVisible ? "隐藏" : "显示";
        Add("立即刷新", "\uE72C", monitor.RequestRefresh);
        Add("设置", "\uE713", ShowSettings);
        if (trayMenu)
        {
            var autoStart = Add("开机自启", "\uE7E8", ToggleAutoStart);
            autoStart.IsCheckable = true;
            menu.Opened += (_, _) => autoStart.IsChecked = config.AutoStart;
            Add("帮助", "\uE897", () => OpenSettings(showHelp: true));
        }
        menu.Items.Add(new System.Windows.Controls.Separator { Style = (Style)styles["PetMenuDivider"] });
        Add("退出", "\uE8AC", () => Quit());
        return menu;

        System.Windows.Controls.MenuItem Add(string label, string glyph, Action action)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = label, Tag = glyph, Style = (Style)styles["PetMenuItem"]
            };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
    }

    private void ToggleAutoStart()
    {
        bool enabled = !config.AutoStart;
        if (!SettingsWindow.TrySetAutoStart(enabled))
        {
            MessageBox.Show("无法更新开机自启设置。", "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        config.AutoStart = enabled;
        settings?.UpdateAutoStartSelection();
        Save();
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

    private void ShowSettings() => OpenSettings(showHelp: false);

    private void OpenSettings(bool showHelp)
    {
        if (settings is null)
        {
            catalog.Refresh(config);
            settings = new(config, catalog, monitor.Devices, () =>
            {
                Save();
                pet.ApplySettings(catalog.GetCurrent(config));
                monitor.RefreshView();
                monitor.RequestRefresh();
            });
            settings.Closed += (_, _) => settings = null;
        }
        if (showHelp)
            settings.OpenHelp();
        if (settings.WindowState == WindowState.Minimized)
            settings.WindowState = WindowState.Normal;
        if (!settings.IsVisible)
            settings.Show();
        else
            settings.Activate();
    }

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
