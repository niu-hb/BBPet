using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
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
    private readonly Func<Configuration, bool> persist;
    private readonly ObservableCollection<BatteryDevice> order;
    private readonly Dictionary<string, string> aliases;
    private readonly HashSet<string> mutedDevices;
    private IReadOnlyDictionary<string, BatteryDevice> currentReadings;
    private BatteryDevice? dragDevice;
    private Point dragStart;
    private bool selecting;
    private bool updatingPetChoices;
    private string? unavailablePet;
    private FileSystemWatcher? petWatcher;
    private CancellationTokenSource? rescan;
    private bool closed;
    private sealed record Choice<T>(T Value, string Label);

    internal SettingsWindow(Configuration config, PetCatalog catalog, IReadOnlyList<BatteryDevice> devices,
        PetHotkeys hotkeys, Func<Configuration, bool> persist, Action apply)
    {
        this.config = config;
        this.catalog = catalog;
        this.apply = apply;
        this.persist = persist;
        this.hotkeys = hotkeys;
        aliases = new(config.Devices.Aliases);
        mutedDevices = new(config.Devices.MutedAlerts);
        currentReadings = devices.ToDictionary(x => x.Id);
        order = new(devices);
        InitializeComponent();
        CustomPetHelp.Text = $"把形象文件夹放入 %AppData%\\{App.ProfileName}\\pets，再在「宠物外观」中选择。";
        if (App.IsDebugBuild)
            StartupTab.Visibility = Visibility.Collapsed;
        Pet.SelectionChanged += (_, _) =>
        {
            if (!updatingPetChoices)
                unavailablePet = null;
        };
        LoadPets(config.CurrentPet);
        InitializeRotation();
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
        Order.ItemsSource = order;
        Alias.IsEnabled = false;
        MuteDevice.IsEnabled = false;
        Fill(NotificationMode, config.LowBattery.NotificationMode,
            (BatteryNotificationMode.WhenPetHidden, "仅在宠物隐藏时发送"),
            (BatteryNotificationMode.Always, "始终发送"), (BatteryNotificationMode.Off, "关闭 Windows 通知"));
        InitializeLowBattery();
        HideInFullscreen.IsChecked = config.Window.HideInFullscreen;
        IdleLieMinutes.Text = config.Window.IdleLieMinutes.ToString();
        InitializeShortcuts();
        StartWatchingPets();
        Closed += (_, _) =>
        {
            closed = true;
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

    private void SelectDevice(object sender, SelectionChangedEventArgs e)
    {
        selecting = true;
        var device = Order.SelectedItem as BatteryDevice;
        Alias.IsEnabled = MuteDevice.IsEnabled = device is not null;
        Alias.Text = device is null ? "" : aliases.GetValueOrDefault(device.Id) ?? "";
        MuteDevice.IsChecked = device is not null && mutedDevices.Contains(device.Id);
        selecting = false;
        ShowDeviceReading();
    }

    internal void UpdateDeviceDetails(IReadOnlyList<BatteryDevice> devices)
    {
        currentReadings = devices.ToDictionary(x => x.Id);
        var orderedIds = order.Select(x => x.Id).ToHashSet();
        foreach (var device in devices.Where(x => orderedIds.Add(x.Id)))
            order.Add(device);
        ShowDeviceReading();
    }

    private void ShowDeviceReading()
    {
        DeviceDetails.Text = Order.SelectedItem is not BatteryDevice selected ? "" :
            currentReadings.GetValueOrDefault(selected.Id) is { } reading
                ? FormatDeviceReading(reading) : "暂未读到电量";
    }

    private static string FormatDeviceReading(BatteryDevice reading) =>
        reading.Battery is null ? $"{(reading.Connected ? "已连接" : "未连接")} · 暂未读到电量" :
        $"{reading.Status} · {reading.ReadingDetails(DateTimeOffset.Now)}\n来源：{reading.SourceLabel}";

    private void EditDeviceMute(object sender, RoutedEventArgs e)
    {
        if (selecting || Order.SelectedItem is not BatteryDevice device)
            return;
        if (MuteDevice.IsChecked == true)
            mutedDevices.Add(device.Id);
        else
            mutedDevices.Remove(device.Id);
    }

    private void EditAlias(object sender, TextChangedEventArgs e)
    {
        if (selecting || Order.SelectedItem is not BatteryDevice device)
            return;
        string value = Alias.Text.Trim();
        if (value.Length == 0)
            aliases.Remove(device.Id);
        else
            aliases[device.Id] = value;
    }

    private void RecordDrag(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(Order);
        dragDevice = ItemAt(e.OriginalSource)?.Content as BatteryDevice;
    }

    private void StartDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragDevice is null)
            return;
        var delta = e.GetPosition(Order) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        var device = dragDevice;
        dragDevice = null;
        DragDrop.DoDragDrop(Order, device, DragDropEffects.Move);
    }

    private void Reorder(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BatteryDevice)) is not BatteryDevice source ||
            ItemAt(e.OriginalSource)?.Content is not BatteryDevice target)
            return;
        int from = order.IndexOf(source);
        int to = order.IndexOf(target);
        if (from < 0 || to < 0 || from == to)
            return;
        order.Move(from, to);
        e.Handled = true;
    }

    private ListBoxItem? ItemAt(object source) => source is DependencyObject element
        ? ItemsControl.ContainerFromElement(Order, element) as ListBoxItem : null;

    private void MoveDeviceUp(object sender, RoutedEventArgs e) => MoveDevice(-1);
    private void MoveDeviceDown(object sender, RoutedEventArgs e) => MoveDevice(1);
    private void CancelSettings(object sender, RoutedEventArgs e) => Close();

    private void MoveDevice(int offset)
    {
        int from = Order.SelectedIndex;
        int to = from + offset;
        if (from >= 0 && to >= 0 && to < order.Count)
            order.Move(from, to);
    }

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IdleLieMinutes.Text, out int idleLieMinutes) ||
            idleLieMinutes is < 0 or > WindowSettings.MaximumIdleLieMinutes)
        {
            AppearanceTab.IsSelected = true;
            ErrorMessage.Text = $"自动卧趴需为 0–{WindowSettings.MaximumIdleLieMinutes} 分钟的整数。";
            return;
        }

        if (!int.TryParse(Expanded.Text, out int expanded) || !int.TryParse(Active.Text, out int active) ||
            !int.TryParse(Idle.Text, out int idle) || !new PollingSettings(expanded, active, idle).IsValid())
        {
            PollingTab.IsSelected = true;
            ErrorMessage.Text = $"刷新间隔需为 {PollingSettings.MinimumSeconds}–{PollingSettings.MaximumSeconds} 秒的整数。";
            return;
        }

        if (ReadLowBattery() is not { } lowBattery || ReadRotation() is not { } rotation)
            return;

        int selectedRate = (int)Rate.SelectedValue;
        var draft = new Configuration
        {
            Version = config.Version,
            CurrentPet = (string)Pet.SelectedValue,
            PetRotation = rotation,
            Visibility = new((ConnectionScope)Scope.SelectedValue, (UnknownHandling)Unknown.SelectedValue),
            Polling = new(expanded, active, idle),
            FrameRate = selectedRate == Adaptive
                ? config.FrameRate with { Mode = FrameMode.Adaptive, AdaptiveCeiling = (int)Ceiling.SelectedValue }
                : new(FrameMode.Fixed, selectedRate, (int)Ceiling.SelectedValue),
            Window = config.Window with
            {
                ScaleLevel = (ScaleLevel)Scale.SelectedValue,
                HideInFullscreen = HideInFullscreen.IsChecked == true,
                IdleLieMinutes = idleLieMinutes
            },
            AutoStart = AutoStart.IsChecked == true,
            Hotkeys = ReadShortcuts(),
            LowBattery = lowBattery,
            Devices = new()
            {
                Order = order.Select(x => x.Id).Concat(config.Devices.Order).Distinct().ToList(),
                Aliases = aliases,
                Cache = config.Devices.Cache,
                MutedAlerts = mutedDevices
            },
            AlertState = ReferenceEquals(lowBattery.Thresholds, config.LowBattery.Thresholds) ? config.AlertState : []
        };
        if (!TryCommitSettings(draft))
            return;

        ApplySavedSettings(draft);
        apply();
        Close();
    }

    private void ApplySavedSettings(Configuration draft)
    {
        config.CurrentPet = draft.CurrentPet;
        config.PetRotation = draft.PetRotation;
        config.Visibility = draft.Visibility;
        config.Polling = draft.Polling;
        config.FrameRate = draft.FrameRate;
        config.Window = draft.Window;
        config.AutoStart = draft.AutoStart;
        config.Hotkeys = draft.Hotkeys;
        config.LowBattery = draft.LowBattery;
        if (!ReferenceEquals(draft.AlertState, config.AlertState))
            config.AlertState.Clear();
        config.Devices.Order.Clear();
        config.Devices.Order.AddRange(draft.Devices.Order);
        config.Devices.Aliases.Clear();
        foreach (var entry in draft.Devices.Aliases)
            config.Devices.Aliases.Add(entry.Key, entry.Value);
        config.Devices.MutedAlerts.Clear();
        config.Devices.MutedAlerts.UnionWith(draft.Devices.MutedAlerts);
    }

    internal void UpdatePetSelection(string previous)
    {
        string selection = SelectedPetId();
        RefreshPetChoices(string.Equals(selection, previous, StringComparison.OrdinalIgnoreCase) ? config.CurrentPet : selection);
    }

    internal void UpdateAutoStartSelection() => AutoStart.IsChecked = config.AutoStart;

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
