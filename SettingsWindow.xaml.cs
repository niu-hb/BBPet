using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BBPet;

public partial class SettingsWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "BBPet";
    private const int Adaptive = 0;
    private static readonly TimeSpan PetRescanDelay = TimeSpan.FromMilliseconds(350);
    private readonly Configuration config;
    private readonly PetCatalog catalog;
    private readonly Action apply;
    private readonly Action<UiTheme> previewTheme;
    private readonly Func<Configuration, bool> persist;
    private bool updatingPetChoices;
    private string? unavailablePet;
    private FileSystemWatcher? petWatcher;
    private CancellationTokenSource? rescan;
    private bool closed;
    private sealed record Choice<T>(T Value, string Label);

    internal SettingsWindow(Configuration config, PetCatalog catalog, IReadOnlyList<BatteryDevice> devices,
        PetHotkeys hotkeys, Func<Configuration, bool> persist, Action apply, Action<UiTheme> previewTheme)
    {
        this.config = config;
        this.catalog = catalog;
        this.apply = apply;
        this.previewTheme = previewTheme;
        this.persist = persist;
        this.hotkeys = hotkeys;
        InitializeComponent();
        Theme.ApplyMode(this);
        Fill(InterfaceTheme, config.Theme, Theme.Choices);
        InitializeHelp();
        if (App.IsDebugBuild)
            StartupCard.Visibility = Visibility.Collapsed;
        Pet.SelectionChanged += (_, _) =>
        {
            if (updatingPetChoices)
                return;
            unavailablePet = null;
            // Choosing a pet by hand has priority. Automatic switching can be selected again afterwards.
            TurnOffAutoSwitch();
        };
        LoadPets(config.CurrentPet);
        InitializeAutoSwitch();
        Fill(Scale, config.Window.ScaleLevel, (ScaleLevel.Small, "小"), (ScaleLevel.Medium, "中"), (ScaleLevel.Large, "大"));
        Fill(Scope, config.Visibility.ConnectionScope, (ConnectionScope.AllPaired, "全部已配对设备"),
            (ConnectionScope.ConnectedOnly, "仅已连接"));
        Fill(Unknown, config.Visibility.UnknownHandling, (UnknownHandling.ShowAsUnknown, "显示灰色问号球"),
            (UnknownHandling.HideUnknown, "隐藏所有未知电量设备"),
            (UnknownHandling.HideUnknownIfDisconnected, "仅隐藏未连接且电量未知的设备"));
        Fill(Ceiling, config.FrameRate.AdaptiveCeiling, FrameSettings.Rates.Select(x => (x, $"{x} fps")).ToArray());
        Fill(Rate, config.FrameRate.Mode == FrameMode.Adaptive ? Adaptive : config.FrameRate.FixedValue,
            FrameSettings.Rates.Select(x => (x, $"{x} fps")).Append((Adaptive, "自适应")).ToArray());
        UpdateCeiling(null, null);
        Expanded.Text = config.Polling.ExpandedIntervalSec.ToString();
        Active.Text = config.Polling.ActiveIntervalSec.ToString();
        Idle.Text = config.Polling.IdleIntervalSec.ToString();
        UpdateAutoStartSelection();
        UpdateDeviceDetails(devices);
        Order.ItemsSource = deviceChoices;
        Fill(NotificationMode, config.LowBattery.NotificationMode,
            (BatteryNotificationMode.WhenPetHidden, "仅在宠物隐藏时发送"),
            (BatteryNotificationMode.Always, "始终发送"), (BatteryNotificationMode.Off, "关闭 Windows 通知"));
        InitializeLowBattery();
        ConnectionNotices.IsChecked = config.Devices.ConnectionNotices;
        InitializeReminders();
        HideInFullscreen.IsChecked = config.Window.HideInFullscreen;
        IdleLieMinutes.Text = config.Window.IdleLieMinutes.ToString();
        SleepMinutes.Text = config.Window.SleepMinutes.ToString();
        InitializeShortcuts();
        StartWatchingPets();
        Closed += (_, _) =>
        {
            closed = true;
            // Undo a preview that was not saved.
            previewTheme(config.Theme);
            rescan?.Cancel();
            petWatcher?.Dispose();
        };
    }

    private static void Fill<T>(ComboBox source, T selected, params (T Value, string Label)[] choices)
    {
        source.DisplayMemberPath = nameof(Choice<T>.Label);
        source.SelectedValuePath = nameof(Choice<T>.Value);
        source.ItemsSource = choices.Select(x => new Choice<T>(x.Value, x.Label)).ToArray();
        source.SelectedValue = selected;
    }

    private void LoadPets(string selection)
    {
        updatingPetChoices = true;
        try
        {
            if (Pet.ItemsSource is not IEnumerable<PetRegistration> previous || !previous.SequenceEqual(catalog.Available))
                Pet.ItemsSource = catalog.Available;
            Pet.SelectedValue = catalog.Available.FirstOrDefault(x =>
                string.Equals(x.Id, selection, StringComparison.OrdinalIgnoreCase))?.Id ?? selection;
            if (Pet.SelectedIndex >= 0)
            {
                unavailablePet = null;
                return;
            }
            unavailablePet = selection;
            Pet.SelectedValue = PetCatalog.DefaultPet;
        }
        finally
        {
            updatingPetChoices = false;
        }
    }

    private void OpenPets(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(PetCatalog.CustomRoot);
            var launch = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            launch.ArgumentList.Add(PetCatalog.CustomRoot);
            using var process = Process.Start(launch);
        }
        catch (Exception error)
        {
            ConfigurationStore.Log("打开自定义形象目录失败", error);
            ErrorMessage.Text = "无法打开形象目录。";
        }
    }

    private void ScanPets(object sender, RoutedEventArgs e) => RescanPets();

    private void RescanPets()
    {
        // Files being copied or edited can make a pet briefly unavailable. Select it again once it loads.
        string selected = SelectedPetId();
        catalog.Refresh();
        RefreshPetChoices(selected);
    }

    private string SelectedPetId()
    {
        string selected = Pet.SelectedValue as string ?? config.CurrentPet;
        return selected == PetCatalog.DefaultPet && unavailablePet is not null ? unavailablePet : selected;
    }

    private void RefreshPetChoices(string selection)
    {
        if (Pet.ItemsSource is IEnumerable<PetRegistration> previous && previous.SequenceEqual(catalog.Available))
        {
            if (!string.Equals(SelectedPetId(), selection, StringComparison.OrdinalIgnoreCase))
                LoadPets(selection);
            return;
        }
        LoadPets(selection);
        RefreshRotationChoices();
        RefreshScheduleChoices(ScheduleDefault.SelectedValue as string);
        UpdateScheduleSummary(null, null);
    }

    private void StartWatchingPets()
    {
        try
        {
            petWatcher = new FileSystemWatcher(PetCatalog.CustomRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
            };
            petWatcher.Created += PetFilesChanged;
            petWatcher.Changed += PetFilesChanged;
            petWatcher.Deleted += PetFilesChanged;
            petWatcher.Renamed += PetFilesChanged;
            petWatcher.Error += (_, e) => ConfigurationStore.Log("形象目录监视失败", e.GetException());
            petWatcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { ConfigurationStore.Log("无法监视形象目录", error); }
    }

    private void PetFilesChanged(object sender, FileSystemEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!closed)
                _ = QueuePetRescanAsync();
        }));

    private async Task QueuePetRescanAsync()
    {
        rescan?.Cancel();
        using var pending = new CancellationTokenSource();
        rescan = pending;
        try
        {
            // A copied skin arrives as a series of filesystem changes.
            await Task.Delay(PetRescanDelay, pending.Token);
            RescanPets();
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception error) { ConfigurationStore.Log("重新扫描形象失败", error); }
        finally
        {
            if (ReferenceEquals(rescan, pending))
                rescan = null;
        }
    }

    private void UpdateCeiling(object? sender, SelectionChangedEventArgs? e)
    {
        if (Ceiling is not null)
            Ceiling.IsEnabled = Rate.SelectedValue is Adaptive;
    }

    private void CancelSettings(object sender, RoutedEventArgs e) => Close();

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (!TryReadRestMinutes(IdleLieMinutes, "自动卧趴", out int idleLieMinutes) ||
            !TryReadRestMinutes(SleepMinutes, "入睡", out int sleepMinutes))
            return;

        if (!int.TryParse(Expanded.Text, out int expanded) || !int.TryParse(Active.Text, out int active) ||
            !int.TryParse(Idle.Text, out int idle) || !new PollingSettings(expanded, active, idle).IsValid())
        {
            Reject(DevicesTab, Expanded, $"刷新间隔需为 {PollingSettings.MinimumSeconds}–{PollingSettings.MaximumSeconds} 秒的整数。");
            return;
        }

        if (ReadLowBattery() is not { } lowBattery || ReadFullBattery() is not { } fullBattery ||
            ReadRotation() is not { } rotation ||
            ReadSchedule() is not { } schedule || ReadReminders() is not { } reminders)
            return;

        int selectedRate = (int)Rate.SelectedValue;
        var draft = new Configuration
        {
            Version = config.Version,
            Theme = (UiTheme)InterfaceTheme.SelectedValue,
            CurrentPet = (string)Pet.SelectedValue,
            PetRotation = rotation,
            PetSchedule = schedule,
            Visibility = new((ConnectionScope)Scope.SelectedValue, (UnknownHandling)Unknown.SelectedValue),
            Polling = new(expanded, active, idle),
            FrameRate = selectedRate == Adaptive
                ? config.FrameRate with { Mode = FrameMode.Adaptive, AdaptiveCeiling = (int)Ceiling.SelectedValue }
                : new(FrameMode.Fixed, selectedRate, (int)Ceiling.SelectedValue),
            Window = config.Window with
            {
                ScaleLevel = (ScaleLevel)Scale.SelectedValue,
                HideInFullscreen = HideInFullscreen.IsChecked == true,
                IdleLieMinutes = idleLieMinutes,
                SleepMinutes = sleepMinutes
            },
            AutoStart = AutoStart.IsChecked == true,
            Hotkeys = ReadShortcuts(),
            LowBattery = lowBattery,
            FullBattery = fullBattery,
            Usage = config.Usage,
            Reminders = reminders,
            ReminderSound = ReminderSound.IsChecked == true,
            Devices = ReadDevices(),
            AlertState = ReferenceEquals(lowBattery.Thresholds, config.LowBattery.Thresholds) ? config.AlertState : [],
            FullPending = fullBattery.Level == config.FullBattery.Level ? config.FullPending : []
        };
        if (!TryCommitSettings(draft))
            return;

        ApplySavedSettings(draft);
        apply();
        Close();
    }

    private bool TryReadRestMinutes(TextBox source, string name, out int minutes)
    {
        if (int.TryParse(source.Text, out minutes) && minutes is >= 0 and <= WindowSettings.MaximumRestMinutes)
            return true;
        Reject(GeneralTab, source, $"{name}需为 0–{WindowSettings.MaximumRestMinutes} 分钟的整数。");
        return false;
    }

    private void ApplySavedSettings(Configuration draft)
    {
        config.Theme = draft.Theme;
        config.CurrentPet = draft.CurrentPet;
        config.PetRotation = draft.PetRotation;
        config.PetSchedule = draft.PetSchedule;
        config.Visibility = draft.Visibility;
        config.Polling = draft.Polling;
        config.FrameRate = draft.FrameRate;
        config.Window = draft.Window;
        config.AutoStart = draft.AutoStart;
        config.Hotkeys = draft.Hotkeys;
        config.LowBattery = draft.LowBattery;
        config.Reminders = draft.Reminders;
        config.ReminderSound = draft.ReminderSound;
        config.Devices = draft.Devices;
        config.AlertState = draft.AlertState;
        config.FullBattery = draft.FullBattery;
        config.FullPending = draft.FullPending;
    }

    internal void UpdatePetSelection(string previous)
    {
        string selection = SelectedPetId();
        RefreshPetChoices(string.Equals(selection, previous, StringComparison.OrdinalIgnoreCase) ? config.CurrentPet : selection);
    }

    private void PreviewTheme(object sender, SelectionChangedEventArgs e)
    {
        // The initial selection is not a preview.
        if (IsLoaded && InterfaceTheme.SelectedValue is UiTheme theme)
            previewTheme(theme);
    }

    internal void UpdateThemeSelection() => InterfaceTheme.SelectedValue = config.Theme;

    internal void UpdateAutoStartSelection() => AutoStart.IsChecked = config.AutoStart;

    private void InitializeHelp()
    {
        CustomPetHelp.Text = $"把形象文件夹放入 %AppData%\\{App.ProfileName}\\pets，再在「外观」中选择。文件夹名需与形象配置中的 id 一致，" +
            "制作方法见项目 README。";
        string version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? "未知";
        AboutHelp.Text = $"版本 {version}\n设置和运行日志保存在 %AppData%\\{App.ProfileName}。更新或移动程序文件不会影响设置。";
    }

    internal void OpenHelp()
    {
        UpdateShortcutHelp();
        HelpTab.IsSelected = true;
    }

    internal static bool TrySetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                string launch = App.LaunchCommand();
                string? existing = key.GetValue(RunName) as string;
                if (!string.Equals(existing, launch, StringComparison.OrdinalIgnoreCase))
                    key.SetValue(RunName, launch);
            }
            else
                key.DeleteValue(RunName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            ConfigurationStore.Log("更新开机启动失败", error);
            return false;
        }
    }
}
