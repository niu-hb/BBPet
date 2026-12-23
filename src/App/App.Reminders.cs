using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification.Interop;

namespace BBPet;

internal sealed partial class App
{
    // Comparing with the clock also works after sleep, unlike a timer set to the due time.
    private static readonly TimeSpan ReminderCheckInterval = TimeSpan.FromSeconds(2);
    private DispatcherTimer? reminderTimer;

    private void ConfigureReminders()
    {
        if (reminderTimer is null)
        {
            reminderTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = ReminderCheckInterval };
            reminderTimer.Tick += (_, _) => CheckReminders();
        }
        reminderTimer.IsEnabled = config.Reminders.Any(x => x.Enabled);
    }

    private void CheckReminders()
    {
        var now = DateTimeOffset.Now;
        var steps = config.Reminders.Select(x => (Current: x, Step: x.Advance(now))).ToArray();
        if (steps.All(x => x.Current == x.Step.Next))
            return;
        config.Reminders = steps.Select(x => x.Step.Next).ToArray();
        Save();
        settings?.UpdateFinishedReminders();
        ConfigureReminders();
        foreach (var (reminder, step) in steps.Where(x => x.Step.Fire))
        {
            if (HoldBack(reminder.Id, reminder.Text, isBattery: false, () => true))
                continue;
            pet.Remind(reminder.Text);
            tray?.ShowNotification("蓝电兽 · 提醒", reminder.Text,
                config.ReminderSound ? BalloonFlags.Info : BalloonFlags.Info | BalloonFlags.NoSound);
        }
    }
}
