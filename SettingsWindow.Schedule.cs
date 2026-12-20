using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace BBPet;

public partial class SettingsWindow
{
    private enum AutoSwitchMode { Off, Interval, Schedule }

    private sealed class ScheduleChoice(string id, string name, bool enabled, string slots)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string SlotsLabel { get; } = $"{name}的显示时段";
        public bool Enabled { get; set; } = enabled;
        public string Slots { get; set; } = slots;
    }

    private readonly ObservableCollection<ScheduleChoice> scheduleChoices = [];

    private void InitializeAutoSwitch()
    {
        InitializeRotation();
        foreach (var entry in config.PetSchedule.Entries)
            scheduleChoices.Add(new(entry.Id, entry.Id, entry.Enabled, entry.Slots));
        RefreshScheduleChoices(config.PetSchedule.DefaultPet);
        ScheduleList.ItemsSource = scheduleChoices;
        Fill(AutoSwitch, config.PetSchedule.Enabled ? AutoSwitchMode.Schedule :
                config.PetRotation.Enabled ? AutoSwitchMode.Interval : AutoSwitchMode.Off,
            (AutoSwitchMode.Off, "不自动切换"), (AutoSwitchMode.Interval, "按间隔循环"),
            (AutoSwitchMode.Schedule, "按时段显示"));
        UpdateAutoSwitchPanels(null, null);
    }

    internal void TurnOffAutoSwitch() => AutoSwitch.SelectedValue = AutoSwitchMode.Off;

    private void UpdateAutoSwitchPanels(object? sender, SelectionChangedEventArgs? e)
    {
        IntervalPanel.Visibility = AutoSwitch.SelectedValue is AutoSwitchMode.Interval ? Visibility.Visible : Visibility.Collapsed;
        SchedulePanel.Visibility = AutoSwitch.SelectedValue is AutoSwitchMode.Schedule ? Visibility.Visible : Visibility.Collapsed;
        UpdateScheduleSummary(null, null);
    }

    private void RefreshScheduleChoices(string? defaultPet)
    {
        var available = catalog.Available.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var next = scheduleChoices.Select(choice => new ScheduleChoice(choice.Id,
            available.TryGetValue(choice.Id, out var pet) ? pet.Name : $"{choice.Id}（不可用）",
            choice.Enabled, choice.Slots)).ToList();
        foreach (var pet in catalog.Available)
            if (!next.Any(x => string.Equals(x.Id, pet.Id, StringComparison.OrdinalIgnoreCase)))
                next.Add(new(pet.Id, pet.Name, false, ""));
        scheduleChoices.Clear();
        foreach (var choice in next)
            scheduleChoices.Add(choice);

        ScheduleDefault.ItemsSource = catalog.Available;
        ScheduleDefault.SelectedValue = catalog.Available.FirstOrDefault(x =>
            string.Equals(x.Id, defaultPet, StringComparison.OrdinalIgnoreCase))?.Id ?? PetCatalog.DefaultPet;
    }

    private void UpdateScheduleSummary(object? sender, RoutedEventArgs? e)
    {
        // Controls raise change events while the window is still loading.
        if (ScheduleSummary is null || AutoSwitch?.SelectedValue is not AutoSwitchMode.Schedule)
            return;
        string fallback = (ScheduleDefault.SelectedItem as PetRegistration)?.Name ?? "";
        ScheduleSummary.Text = CheckSchedule(out int covered) ??
            (covered == TimeSlot.MinutesPerDay ? "已覆盖全天。"
                : $"已覆盖 {FormatDuration(covered)}，其余 {FormatDuration(TimeSlot.MinutesPerDay - covered)}显示「{fallback}」。");
    }

    private static string FormatDuration(int minutes)
    {
        var duration = TimeSpan.FromMinutes(minutes);
        string minutePart = $"{duration.Minutes} 分钟";
        if (duration.TotalHours < 1)
            return minutePart;
        string hourPart = $"{(int)duration.TotalHours} 小时";
        return duration.Minutes == 0 ? hourPart : $"{hourPart} {minutePart}";
    }

    // Returns the problem that prevents saving, if any.
    private string? CheckSchedule(out int covered)
    {
        covered = 0;
        var owners = new ScheduleChoice?[TimeSlot.MinutesPerDay];
        var participants = scheduleChoices.Where(x => x.Enabled).ToArray();
        if (participants.Length == 0)
            return "请至少勾选一个形象并填写时段。";
        foreach (var choice in participants)
        {
            if (PetScheduleSettings.ParseSlots(choice.Slots) is not { } slots)
                return $"「{choice.Name}」的时段需填写为 08:00-12:00 这样的格式，多段用逗号分隔。";
            for (int minute = 0; minute < owners.Length; minute++)
            {
                if (!slots.Any(x => x.Contains(minute)))
                    continue;
                if (owners[minute] is { } owner)
                    return $"「{owner.Name}」和「{choice.Name}」的时段在 {TimeOnly.MinValue.AddMinutes(minute):HH:mm} 重叠，请调整。";
                owners[minute] = choice;
                covered++;
            }
        }
        return null;
    }

    private PetScheduleSettings? ReadSchedule()
    {
        bool enabled = AutoSwitch.SelectedValue is AutoSwitchMode.Schedule;
        if (enabled && CheckSchedule(out _) is { } problem)
        {
            Reject(AutoSwitchTab, ScheduleList, problem);
            return null;
        }
        return new()
        {
            Enabled = enabled,
            DefaultPet = ScheduleDefault.SelectedValue as string ?? PetCatalog.DefaultPet,
            Entries = scheduleChoices.Select(x => new PetScheduleEntry(x.Id, x.Enabled, x.Slots.Trim())).ToArray()
        };
    }

    private void Reject(TabItem tab, FrameworkElement field, string message)
    {
        tab.IsSelected = true;
        ErrorMessage.Text = message;
        UpdateLayout();
        field.BringIntoView();
        field.Focus();
    }
}
