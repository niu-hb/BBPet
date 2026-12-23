using System.Windows;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification.Interop;

namespace BBPet;

// Do not disturb: holds back bubbles and Windows notifications, and sums them up afterwards.
internal sealed partial class App
{
    private const int MissedLines = 3;
    private static readonly TimeSpan QuietCheckInterval = TimeSpan.FromSeconds(10);

    // StillTrue is asked afterwards, because a device may have been charged or used meanwhile.
    private sealed record Missed(string Key, string Text, bool IsBattery, Func<bool> StillTrue);

    private readonly List<Missed> missed = [];
    private DispatcherTimer? quietTimer;
    private bool wasQuiet;
    // Turning it off by hand during a scheduled period lasts until that period ends.
    private bool periodSkipped;

    private bool InQuietPeriod => config.Quiet.InPeriod(DateTime.Now);
    private bool IsQuiet => config.Quiet.Enabled || (InQuietPeriod && !periodSkipped);

    private void ConfigureQuiet()
    {
        if (quietTimer is null)
        {
            quietTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = QuietCheckInterval };
            quietTimer.Tick += (_, _) => RefreshQuiet();
        }
        quietTimer.IsEnabled = config.Quiet.Scheduled;
        RefreshQuiet();
    }

    private void RefreshQuiet()
    {
        if (!InQuietPeriod)
            periodSkipped = false;
        if (IsQuiet == wasQuiet)
            return;
        wasQuiet = !wasQuiet;
        UpdateTrayTip();
        if (!wasQuiet)
            ReportMissed();
    }

    private void ToggleQuiet()
    {
        bool enable = !IsQuiet;
        bool inPeriod = InQuietPeriod;
        var previous = config.Quiet;
        config.Quiet = previous with { Enabled = enable && !inPeriod };
        if (config.Quiet != previous && !store.Save(config))
        {
            config.Quiet = previous;
            MessageBox.Show("无法保存免打扰设置，请检查配置目录是否可写。", "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        periodSkipped = !enable && inPeriod;
        settings?.UpdateQuietSelection();
        RefreshQuiet();
    }

    // Returns true if the message must not appear now. Only the latest one with the same key is kept.
    private bool HoldBack(string key, string text, bool isBattery, Func<bool> stillTrue)
    {
        if (!IsQuiet)
            return false;
        missed.RemoveAll(x => x.Key == key);
        missed.Add(new(key, text, isBattery, stillTrue));
        return true;
    }

    private void ReportMissed()
    {
        var current = missed.Where(x => x.StillTrue()).ToArray();
        missed.Clear();
        if (current.Length == 0)
            return;
        var lines = current.Take(MissedLines).Select(x => x.Text).Prepend("免打扰期间的提醒：");
        if (current.Length > MissedLines)
            lines = lines.Append($"还有 {current.Length - MissedLines} 条");
        string text = string.Join('\n', lines);
        bool notify = current.Any(x => !x.IsBattery) || ShouldNotifyBattery();
        pet.Remind(text);
        if (notify)
            tray?.ShowNotification("蓝电兽", text, BalloonFlags.Info | BalloonFlags.NoSound);
    }
}
