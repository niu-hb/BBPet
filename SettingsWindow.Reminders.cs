using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;

namespace BBPet;

public partial class SettingsWindow
{
    private const int DefaultReminderMinutes = 60;

    private sealed class ReminderRow(Reminder saved) : INotifyPropertyChanged
    {
        private bool enabled = saved.Enabled;
        public event PropertyChangedEventHandler? PropertyChanged;
        public Choice<ReminderKind>[] Kinds { get; } =
        [
            new(ReminderKind.Daily, "每天（时:分）"), new(ReminderKind.Once, "单次（时:分）"),
            new(ReminderKind.Interval, "每隔（分钟）"), new(ReminderKind.Countdown, "倒计时（分钟）")
        ];
        public string Id { get; } = saved.Id;
        public ReminderKind Kind { get; set; } = saved.Kind;
        public string Time { get; set; } = Reminder.UsesTimeOfDay(saved.Kind)
            ? TimeOnly.MinValue.AddMinutes(saved.Minutes).ToString("HH:mm") : saved.Minutes.ToString();
        public string Text { get; set; } = saved.Text;
        public bool Enabled
        {
            get => enabled;
            set
            {
                enabled = value;
                PropertyChanged?.Invoke(this, new(nameof(Enabled)));
            }
        }
    }

    private readonly ObservableCollection<ReminderRow> reminderRows = [];

    private void InitializeReminders()
    {
        foreach (var reminder in config.Reminders)
            reminderRows.Add(new(reminder));
        ReminderList.ItemsSource = reminderRows;
        ReminderSound.IsChecked = config.ReminderSound;
    }

    private void AddReminder(object sender, RoutedEventArgs e) => reminderRows.Add(
        new(new(Guid.NewGuid().ToString("N"), "喝口水，活动一下", ReminderKind.Interval, DefaultReminderMinutes)));

    private void RemoveReminder(object sender, RoutedEventArgs e) =>
        reminderRows.Remove((ReminderRow)((FrameworkElement)sender).DataContext);

    // One-time reminders switch themselves off. Saving afterwards must not start them again.
    internal void UpdateFinishedReminders()
    {
        foreach (var reminder in config.Reminders.Where(x => !x.Enabled))
            if (reminderRows.FirstOrDefault(x => x.Id == reminder.Id) is { } row)
                row.Enabled = false;
    }

    private Reminder[]? ReadReminders()
    {
        var result = new List<Reminder>();
        foreach (var row in reminderRows)
        {
            int? minutes = Reminder.UsesTimeOfDay(row.Kind) ? PetScheduleSettings.ParseTime(row.Time.Trim())
                : int.TryParse(row.Time, out int value) ? value : null;
            var reminder = new Reminder(row.Id, row.Text.Trim(), row.Kind, minutes ?? -1, row.Enabled);
            if (!reminder.IsValid())
            {
                Reject(RemindersTab, ReminderList, reminder.Text.Length == 0 ? "请填写提醒内容。" :
                    $"「{reminder.Text}」的时间无效。定时填写 09:30 这样的时间，间隔和倒计时填写 1–{Reminder.MaximumMinutes} 分钟。");
                return null;
            }
            // Keep a running countdown when only the text or other settings changed.
            var saved = config.Reminders.FirstOrDefault(x => x.Id == row.Id);
            result.Add(saved is not null && saved with { Text = reminder.Text, Due = null } == reminder
                ? reminder with { Due = saved.Due } : reminder.Schedule(DateTimeOffset.Now));
        }
        return result.ToArray();
    }
}
