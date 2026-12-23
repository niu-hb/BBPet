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
        pet.Notify(device, threshold);
        NotifyBattery(device, $"{device.Name} 快没电啦（{device.Battery}%）{device.ForecastLabel}", BalloonFlags.Warning);
    }

    private void OnBatteryFull(BatteryDevice device)
    {
        pet.NotifyFull(device);
        NotifyBattery(device, device.FullText, BalloonFlags.Info);
    }

    private void NotifyBattery(BatteryDevice device, string text, BalloonFlags flags)
    {
        if (config.LowBattery.NotificationMode == BatteryNotificationMode.Always ||
            (config.LowBattery.NotificationMode == BatteryNotificationMode.WhenPetHidden && !pet.IsPresent))
            tray?.ShowNotification("蓝电兽", text, flags, () =>
            {
                var cursor = TrayIcon.Cursor();
                OpenBatteryDetails(device.Id, new Rect(cursor, cursor));
            });
    }

    // Uses the same rule as the mark on the pet.
    private void UpdateTrayMark(IReadOnlyList<BatteryDevice> devices)
    {
        bool low = devices.Any(x => x.Connected && x.Battery < config.LowBattery.ClearThreshold &&
            BatteryDevice.ShouldShow(x, config.Visibility.ConnectionScope, config.Visibility.UnknownHandling));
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
