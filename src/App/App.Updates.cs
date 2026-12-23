using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification.Interop;

namespace BBPet;

internal sealed partial class App
{
    // The network is often not ready yet when Windows starts BBPet.
    private static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan UpdateRetryInterval = TimeSpan.FromHours(1);
    private DispatcherTimer? updateTimer;

    private void ConfigureUpdates()
    {
        // The result is reported by the tray icon, which Debug builds do not have.
        if (IsDebugBuild || config.Updates.AutoCheck == updateTimer?.IsEnabled)
            return;
        if (updateTimer is null)
        {
            updateTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            updateTimer.Tick += async (_, _) => await CheckUpdateAsync();
        }
        updateTimer.Interval = FirstUpdateCheck;
        updateTimer.IsEnabled = config.Updates.AutoCheck;
    }

    private async Task CheckUpdateAsync()
    {
        updateTimer!.Interval = UpdateCheckInterval;
        try
        {
            var latest = await UpdateChecker.ReadLatestAsync();
            // The setting may have been turned off meanwhile. Each version is announced once.
            if (exiting || !config.Updates.AutoCheck || !UpdateChecker.IsNewer(latest) ||
                config.Updates.NotifiedVersion == latest.ToString() || tray?.IsRegistered != true)
                return;
            if (IsQuiet)
            {
                updateTimer.Interval = UpdateRetryInterval;
                return;
            }
            tray.ShowNotification("蓝电兽 · 发现新版本", $"{latest} 可以下载了，点击打开下载页。",
                BalloonFlags.Info | BalloonFlags.NoSound, UpdateChecker.OpenDownloadPage);
            config.Updates = config.Updates with { NotifiedVersion = latest.ToString() };
            Save();
        }
        catch (Exception error) when (UpdateChecker.IsNetworkError(error))
        {
            updateTimer.Interval = UpdateRetryInterval;
            ConfigurationStore.Log("检查更新失败", error);
        }
    }
}
