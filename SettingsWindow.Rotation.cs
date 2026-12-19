using System.Collections.ObjectModel;
using System.Windows;

namespace BBPet;

public partial class SettingsWindow
{
    private sealed class RotationChoice(string id, string name, bool enabled)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public bool Enabled { get; set; } = enabled;
    }

    private readonly ObservableCollection<RotationChoice> rotationChoices = [];

    private void InitializeRotation()
    {
        RotationEnabled.IsChecked = config.PetRotation.Enabled;
        RotationInterval.Text = config.PetRotation.IntervalSeconds.ToString();
        foreach (var entry in config.PetRotation.Entries)
            rotationChoices.Add(new(entry.Id, entry.Id, entry.Enabled));
        RefreshRotationChoices(rotationChoices.Count == 0);
        RotationOrder.ItemsSource = rotationChoices;
    }

    private void RefreshRotationChoices(bool selectNew = false)
    {
        string? selected = (RotationOrder.SelectedItem as RotationChoice)?.Id;
        var available = catalog.Available.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var next = rotationChoices.Select(choice => new RotationChoice(choice.Id,
            available.TryGetValue(choice.Id, out var pet) ? pet.Name : $"{choice.Id}（不可用）", choice.Enabled)).ToList();
        foreach (var pet in catalog.Available)
            if (!next.Any(x => string.Equals(x.Id, pet.Id, StringComparison.OrdinalIgnoreCase)))
                next.Add(new(pet.Id, pet.Name, selectNew));
        rotationChoices.Clear();
        foreach (var choice in next)
            rotationChoices.Add(choice);
        RotationOrder.SelectedItem = next.FirstOrDefault(x => x.Id == selected);
    }

    private void SelectRotationChoice(object sender, RoutedEventArgs e) =>
        RotationOrder.SelectedItem = ((FrameworkElement)sender).DataContext;

    private void MovePetUp(object sender, RoutedEventArgs e) => MoveRotationChoice(-1);
    private void MovePetDown(object sender, RoutedEventArgs e) => MoveRotationChoice(1);

    private void MoveRotationChoice(int offset)
    {
        int index = RotationOrder.SelectedIndex;
        int destination = index + offset;
        if (index < 0 || destination < 0 || destination >= rotationChoices.Count)
            return;
        rotationChoices.Move(index, destination);
        RotationOrder.SelectedIndex = destination;
        RotationOrder.ScrollIntoView(RotationOrder.SelectedItem);
    }

    private PetRotationSettings? ReadRotation()
    {
        if (!int.TryParse(RotationInterval.Text, out int seconds) ||
            seconds is < PetRotationSettings.MinimumSeconds or > PetRotationSettings.MaximumSeconds)
        {
            AppearanceTab.IsSelected = true;
            ErrorMessage.Text = $"自动切换间隔需为 {PetRotationSettings.MinimumSeconds}–{PetRotationSettings.MaximumSeconds} 秒的整数。";
            return null;
        }
        bool enabled = RotationEnabled.IsChecked == true;
        var entries = rotationChoices.Select(x => new PetRotationEntry(x.Id, x.Enabled)).ToArray();
        if (enabled && entries.Count(x => x.Enabled) < 2)
        {
            AppearanceTab.IsSelected = true;
            ErrorMessage.Text = "请至少勾选两个形象参与自动切换。";
            return null;
        }
        return new() { Enabled = enabled, IntervalSeconds = seconds, Entries = entries };
    }
}
