using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BBPet;

internal sealed partial class App : Application
{
    private const string RestartArgument = "--recovered";
    private static readonly TimeSpan CrashLoopWindow = TimeSpan.FromMinutes(1);
    private static readonly Stopwatch Uptime = Stopwatch.StartNew();
    private static readonly TimeSpan RecoveryHandoverTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FullscreenPollInterval = TimeSpan.FromMilliseconds(500);
#if DEBUG
    internal static bool IsDebugBuild => true;
#else
    internal static bool IsDebugBuild => false;
#endif
    internal static string ProfileName => IsDebugBuild ? "BBPet.Debug" : "BBPet";
    private readonly ConfigurationStore store = new();
    private Configuration config = null!;
    private PetCatalog catalog = null!;
    private BluetoothMonitor monitor = null!;
    private PetWindow pet = null!;
    private TrayIcon? tray;
    private readonly BatteryHistory history = new();
    private BatteryDetailPanel? batteryPanel;
    private TrayMenuWindow? batteryWindow;
    private string? batteryDevice;
    private PetHotkeys? hotkeys;
    private SettingsWindow? settings;
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? activationWait;
    private InstancePathServer? instancePathServer;
    private string executablePath = "";
    private string instancePipe = "";
    private bool exiting;
    private bool fullscreenSuppressed;
    private DispatcherTimer? fullscreenTimer;
    private DispatcherTimer? petRotationTimer;
    private static int recovering;
    private ResourceDictionary? menuStyles;

    [STAThread]
    public static void Main(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        string instance = $@"Local\{ProfileName}-{identity.User?.Value}";
        string pipe = $"{ProfileName}-Path-{process.SessionId}-{identity.User?.Value}";
        string path = Path.GetFullPath(LaunchParts()[^1]);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, instance + "-activate");
        using var mutex = new Mutex(false, instance);
        bool recovered = args.Contains(RestartArgument);
        bool owns;
        try { owns = mutex.WaitOne(recovered ? RecoveryHandoverTimeout : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns)
        {
            signal.Set();
            if (!IsDebugBuild)
            {
                string? runningPath = InstancePathServer.TryReadAsync(pipe).GetAwaiter().GetResult();
                if (runningPath is not null && !LaunchHistory.IsSamePath(runningPath, path))
                    LaunchNotice.ShowRunningCopy(runningPath);
            }
            return;
        }

        try
        {
            var app = new App
            {
                ShutdownMode = IsDebugBuild ? ShutdownMode.OnMainWindowClose : ShutdownMode.OnExplicitShutdown,
                activate = signal,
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
        if (!IsDebugBuild && LaunchHistory.FindOtherCopy(executablePath) is string previous &&
            !LaunchNotice.ConfirmOtherCopy(previous))
        {
            Quit();
            return;
        }
        try
        {
            store.Initialize();
            config = store.Load();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ConfigurationStore.Log("初始化、迁移或读取用户数据失败", error);
            MessageBox.Show($"无法初始化、迁移或读取 %AppData%\\{ProfileName} 中的数据，请检查文件夹读写权限或文件占用后重试。",
                "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Error);
            Quit(1);
            return;
        }
        Theme.Apply(config.Theme);
        catalog = new();
        catalog.Refresh();
        history.Load();
        monitor = new(config, history, () => store.Save(config), Dispatcher);
        PetDefinition definition = catalog.GetCurrent(config);
        pet = new(config, definition, Save, monitor.RequestRefresh, HidePet, () => tray?.IsRegistered == true,
            new(OpenBatteryDetails, () => batteryWindow?.IsVisible == true ? batteryDevice : null, () => batteryWindow?.Hide()));
        petRotationTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        petRotationTimer.Tick += (_, _) => AutoSwitchPet();
        pet.Closing += (_, e) =>
        {
            if (exiting || IsDebugBuild)
                return;
            e.Cancel = true;
            if (tray?.IsRegistered != true)
                Dispatcher.BeginInvoke(() => Quit());
            else if (!config.Window.Hidden)
                TogglePet();
        };
        pet.ContextMenu = BuildPetMenu();
        MainWindow = pet;
        monitor.Changed += (devices, state) =>
        {
            pet.UpdateDevices(devices, state);
            settings?.UpdateDeviceDetails(devices);
            tray?.UpdateTip(TrayBatteryTip.Build(devices, state, config.Visibility));
            if (batteryWindow?.IsVisible == true)
                UpdateBatteryDetails();
        };
        monitor.Alert += (device, threshold) =>
        {
            pet.Notify(device, threshold);
            if (config.LowBattery.NotificationMode == BatteryNotificationMode.Always ||
                (config.LowBattery.NotificationMode == BatteryNotificationMode.WhenPetHidden && !pet.IsPresent))
                tray?.ShowNotification("蓝电兽", $"{device.Name} 快没电啦（{device.Battery}%）{device.ForecastLabel}");
        };
        monitor.ConnectionChanged += device =>
        {
            if (config.Devices.ConnectionNotices && !config.Devices.MutedConnections.Contains(device.Id))
                pet.NotifyConnection(device);
        };

        if (!IsDebugBuild)
        {
            using var icon = PetTrayIcon.Create(definition.TrayImage);
            tray = new TrayIcon(icon, BuildTrayMenu(), TogglePet);
        }
        activationWait = ThreadPool.RegisterWaitForSingleObject(activate!, (_, _) =>
            Dispatcher.BeginInvoke(ShowPet), null, Timeout.Infinite, executeOnlyOnce: false);

        fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = FullscreenPollInterval
        };
        fullscreenTimer.Tick += (_, _) => RefreshFullscreen();
        ConfigureFullscreen();
        if (!fullscreenSuppressed && (!config.Window.Hidden || tray?.IsRegistered != true) && !pet.IsVisible)
            pet.Show();
        hotkeys = new(config.Hotkeys, StartWalk, pet.StopWalk, ReturnHome, SwitchPet);
        ConfigureAutoSwitch();
        ConfigureReminders();
        monitor.Start(() => (pet.IsVisible && pet.IsExpanded) || batteryWindow?.IsVisible == true);
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        if (!IsDebugBuild)
        {
            instancePathServer = new InstancePathServer(instancePipe, executablePath);
            LaunchHistory.Save(executablePath, tray!.Id);
            if (config.AutoStart)
                SettingsWindow.TrySetAutoStart(true);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        // WPF closes every window next. Without this flag the pet would treat it as a request to hide and save that state.
        if (!e.Cancel)
            exiting = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        instancePathServer?.Dispose();
        activationWait?.Unregister(null);
        monitor?.Dispose();
        history.Save();
        fullscreenTimer?.Stop();
        petRotationTimer?.Stop();
        reminderTimer?.Stop();
        hotkeys?.Dispose();
        tray?.Dispose();
        base.OnExit(e);
    }

    private ResourceDictionary MenuStyles => menuStyles ??= new ResourceDictionary
    {
        Source = new Uri("/BBPet;component/MenuStyles.xaml", UriKind.Relative)
    };

    private ContextMenu BuildPetMenu()
    {
        var menu = new ContextMenu { Style = (Style)MenuStyles["PetMenu"] };
        Action prepare = PopulateMenu(menu, trayMenu: false);
        menu.Opened += (_, _) => prepare();
        return menu;
    }

    private TrayMenuWindow BuildTrayMenu()
    {
        var menu = new Menu { Style = (Style)MenuStyles["TrayMenu"] };
        return new TrayMenuWindow(menu, PopulateMenu(menu, trayMenu: true));
    }

    private Action PopulateMenu(ItemsControl menu, bool trayMenu)
    {
        MenuItem? visibility = !IsDebugBuild ? Add("隐藏", "\uE890", TogglePet) : null;
        Add("开始散步", "\uE805", StartWalk);
        Add("原地卧趴", "\uE769", pet.StopWalk);
        Add("回右下角", "\uE80F", ReturnHome);
        var appearances = Add("切换形象", "\uE895", null);
        appearanceMenus.Add(appearances);
        PopulateThemeMenu(Add("界面风格", "\uE790", null));
        menu.Items.Add(new Separator { Style = (Style)MenuStyles["PetMenuDivider"] });
        Add("立即刷新", "\uE72C", monitor.RequestRefresh);
        Add("设置", "\uE713", ShowSettings);
        MenuItem? autoStart = null;
        if (trayMenu)
        {
            autoStart = Add("开机自启", "\uE7E8", ToggleAutoStart);
            autoStart.IsCheckable = true;
            Add("帮助", "\uE897", () => OpenSettings(showHelp: true));
        }
        menu.Items.Add(new Separator { Style = (Style)MenuStyles["PetMenuDivider"] });
        Add("退出", "\uE8AC", () => Quit());
        return () =>
        {
            if (visibility is not null)
            {
                visibility.Header = config.Window.Hidden ? "显示" : "隐藏";
                visibility.IsEnabled = tray?.IsRegistered == true;
            }
            if (autoStart is not null)
                autoStart.IsChecked = config.AutoStart;
            PopulateAppearanceMenu(appearances);
        };

        MenuItem Add(string label, string glyph, Action? action)
        {
            var item = new MenuItem
            {
                Header = label, Tag = glyph, Style = (Style)MenuStyles["PetMenuItem"]
            };
            if (action is not null)
                item.Click += (_, _) =>
                {
                    pet.RecordInteraction();
                    action();
                };
            menu.Items.Add(item);
            return item;
        }
    }

    private void OpenBatteryDetails(string id, Rect target)
    {
        if (monitor.Devices.All(x => x.Id != id))
            return;
        if (batteryWindow is null)
        {
            batteryPanel = new(MenuStyles, history, monitor.RequestRefresh);
            batteryWindow = new(batteryPanel, UpdateBatteryDetails, "蓝电兽 · 电量详情");
        }
        batteryDevice = id;
        batteryWindow.Hide();
        batteryWindow.OpenBeside(target);
        monitor.RequestRefresh();
    }

    private void UpdateBatteryDetails()
    {
        if (monitor.Devices.FirstOrDefault(x => x.Id == batteryDevice) is { } device)
            batteryPanel!.Update(device, config.LowBattery.ClearThreshold);
        else
            // Unpaired, or Bluetooth was turned off. The orbs are gone as well.
            batteryWindow!.Hide();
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
        if (!store.Save(config))
        {
            config.AutoStart = !enabled;
            string message = SettingsWindow.TrySetAutoStart(config.AutoStart)
                ? "无法保存设置。请检查配置目录是否可写后重试。"
                : "无法保存设置，也无法恢复原来的开机启动设置。";
            MessageBox.Show(message, "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        settings?.UpdateAutoStartSelection();
    }

    private void Quit(int code = 0)
    {
        exiting = true;
        Shutdown(code);
    }

    // Without the tray icon nothing could bring the pet back.
    private void HidePet()
    {
        if (tray?.IsRegistered == true && !config.Window.Hidden)
            TogglePet();
    }

    private void TogglePet()
    {
        if (config.Window.Hidden)
        {
            ShowPet();
            return;
        }
        config.Window = config.Window with { Hidden = true };
        pet.Collapse();
        pet.Depart();
        Save();
    }

    private void ShowPet()
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        pet.RecordInteraction();
        pet.ClosePortal();
        config.Window = config.Window with { Hidden = false };
        RefreshFullscreen();
        if (!fullscreenSuppressed)
        {
            pet.Arrive();
            pet.Activate();
        }
        Save();
    }

    private void ConfigureFullscreen()
    {
        if (config.Window.HideInFullscreen)
            fullscreenTimer!.Start();
        else
            fullscreenTimer!.Stop();
        RefreshFullscreen();
    }

    private void RefreshFullscreen()
    {
        bool suppressed = config.Window.HideInFullscreen &&
            (FullscreenWindow.IsActive() ?? fullscreenSuppressed);
        if (suppressed == fullscreenSuppressed)
            return;
        fullscreenSuppressed = suppressed;
        pet.SetFullscreenSuppressed(suppressed);
        if (suppressed)
            pet.Hide();
        else if (!config.Window.Hidden || tray?.IsRegistered != true)
            pet.Show();
    }

    private void ShowSettings() => OpenSettings(showHelp: false);

    private void StartWalk()
    {
        if (!pet.IsPresent)
            ShowPet();
        pet.StartWalk();
    }

    private void ReturnHome()
    {
        pet.ReturnHome();
        if (!pet.IsPresent)
            ShowPet();
    }

    private void OpenSettings(bool showHelp)
    {
        if (settings is null)
        {
            catalog.Refresh();
            settings = new(config, catalog, monitor.Devices, hotkeys!, draft =>
            {
                catalog.GetCurrent(draft);
                return store.Save(draft);
            }, () =>
            {
                ApplyTheme(config.Theme);
                PetDefinition definition = catalog.GetCurrent(config);
                ApplyPetAppearance(definition);
                pet.RefreshAlertPreferences();
                ConfigureFullscreen();
                ConfigureAutoSwitch();
                ConfigureReminders();
                monitor.RefreshView();
                monitor.RequestRefresh();
            }, ApplyTheme);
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
            Dispatcher.BeginInvoke(monitor.Resume);
    }

    // WPF refreshes its cached screen metrics from the same notification. Let that finish first.
    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, pet.HandleDisplayChange);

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
        // A recovered instance that crashes again soon would restart forever.
        if (recovered && Uptime.Elapsed < CrashLoopWindow)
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
