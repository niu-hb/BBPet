using System.Windows;
using System.Windows.Media.Imaging;
using Hardcodet.Wpf.TaskbarNotification.Interop;

namespace BBPet;

// Battery notifications, and the low battery mark on the tray icon.
internal sealed partial class App
{
    private BitmapSource? trayImage;
    private bool trayLow;

    private void OnLowBattery(BatteryDevice device, int threshold)
    {
        string text = $"{device.Name} 快没电啦（{device.Battery}%）{device.ForecastLabel}";
        if (HoldBack(device.Id, text, isBattery: true, () => DeviceNow(device.Id) is not { Connected: true, Battery: not null } now ||
            now.NeedsCharging(config.LowBattery.ClearThreshold)))
            return;
        pet.Notify(device, threshold);
        NotifyBattery(device, text, BalloonFlags.Warning);
    }

    private void OnBatteryFull(BatteryDevice device)
    {
        if (HoldBack(device.Id, device.FullText, isBattery: true, () =>
            DeviceNow(device.Id) is not { Connected: true, Battery: int level } || level >= config.FullBattery.Level))
            return;
        pet.NotifyFull(device);
        NotifyBattery(device, device.FullText, BalloonFlags.Info);
    }

    private BatteryDevice? DeviceNow(string id) => monitor.Devices.FirstOrDefault(x => x.Id == id);

    private bool ShouldNotifyBattery() => config.LowBattery.NotificationMode == BatteryNotificationMode.Always ||
        (config.LowBattery.NotificationMode == BatteryNotificationMode.WhenPetHidden && !pet.IsPresent);

    private void NotifyBattery(BatteryDevice device, string text, BalloonFlags flags)
    {
        if (ShouldNotifyBattery())
            tray?.ShowNotification("蓝电兽", text, flags, () =>
            {
                var cursor = TrayIcon.Cursor();
                OpenBatteryDetails(device.Id, new Rect(cursor, cursor));
            });
    }

    private void UpdateTrayTip() =>
        tray?.UpdateTip(TrayBatteryTip.Build(monitor.Devices, monitor.State, config.Visibility, IsQuiet));

    // Uses the same rule as the mark on the pet.
    private void UpdateTrayMark(IReadOnlyList<BatteryDevice> devices)
    {
        bool low = devices.Any(x => x.NeedsCharging(config.LowBattery.ClearThreshold) && x.ShouldShow(config.Visibility));
        if (low == trayLow)
            return;
        trayLow = low;
        RefreshTrayIcon();
    }

    private void RefreshTrayIcon()
    {
        if (tray is null || trayImage is null)
            return;
        using var icon = PetTrayIcon.Create(trayImage, trayLow);
        tray.UpdateIcon(icon);
    }
}
