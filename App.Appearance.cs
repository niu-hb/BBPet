using System.Windows;
using System.Windows.Controls;

namespace BBPet;

internal sealed partial class App
{
    // Short enough to switch promptly, also after sleep or a clock change.
    private static readonly TimeSpan ScheduleCheckInterval = TimeSpan.FromSeconds(5);
    private readonly List<MenuItem> appearanceMenus = [];

    private void PopulateAppearanceMenu(MenuItem parent)
    {
        catalog.Refresh();
        parent.Items.Clear();
        foreach (var registration in catalog.Available)
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = registration.Name, TextTrimming = System.Windows.TextTrimming.CharacterEllipsis },
                ToolTip = registration.Name, IsCheckable = true, CommandParameter = registration.Id,
                Style = (Style)MenuStyles["PetMenuItem"]
            };
            item.Click += (_, _) => SelectPet(registration.Id);
            parent.Items.Add(item);
        }
        parent.IsEnabled = parent.HasItems;
        UpdateAppearanceMenuSelection();
    }

    private void UpdateAppearanceMenuSelection()
    {
        foreach (var parent in appearanceMenus)
            foreach (MenuItem item in parent.Items)
            {
                bool current = string.Equals(item.CommandParameter as string, config.CurrentPet, StringComparison.OrdinalIgnoreCase);
                item.IsChecked = current;
                item.IsEnabled = !current;
            }
    }

    private void ConfigureAutoSwitch()
    {
        petRotationTimer!.Stop();
        if (config.PetSchedule.Enabled)
        {
            petRotationTimer.Interval = ScheduleCheckInterval;
            petRotationTimer.Start();
            ApplySchedule();
            return;
        }
        if (!config.PetRotation.Enabled)
            return;
        petRotationTimer.Interval = TimeSpan.FromSeconds(config.PetRotation.IntervalSeconds);
        petRotationTimer.Start();
    }

    private void AutoSwitchPet()
    {
        if (config.PetSchedule.Enabled)
            ApplySchedule();
        else
            RotatePet();
    }

    private void ApplySchedule()
    {
        string target = config.PetSchedule.Resolve(DateTime.Now);
        if (pet.IsBeingDragged || string.Equals(target, config.CurrentPet, StringComparison.OrdinalIgnoreCase))
            return;
        catalog.Refresh();
        foreach (string id in new[] { target, config.PetSchedule.DefaultPet })
        {
            if (string.Equals(id, config.CurrentPet, StringComparison.OrdinalIgnoreCase))
                return;
            if (!catalog.TryGet(id, out var definition) || definition is null)
                continue;
            SavePetSelection(id, definition, automatic: true);
            return;
        }
    }

    private void RotatePet()
    {
        if (pet.IsBeingDragged)
            return;
        catalog.Refresh();
        string[] participants = config.PetRotation.AvailableParticipants(catalog.Available);
        if (participants.Length >= 2)
            SelectNextPet(participants, automatic: true);
    }

    private void SwitchPet()
    {
        if (pet.IsBeingDragged)
            return;
        catalog.Refresh();
        SelectNextPet(catalog.Available.Select(x => x.Id).ToArray(), automatic: false);
    }

    private void SelectNextPet(string[] ids, bool automatic)
    {
        int current = Array.FindIndex(ids, id => string.Equals(id, config.CurrentPet, StringComparison.OrdinalIgnoreCase));
        for (int offset = 1; offset <= ids.Length; offset++)
        {
            string next = ids[(current + offset) % ids.Length];
            if (!string.Equals(next, config.CurrentPet, StringComparison.OrdinalIgnoreCase) &&
                catalog.TryGet(next, out var definition) && definition is not null)
            {
                SavePetSelection(next, definition, automatic);
                return;
            }
        }
        if (!automatic && ids.Length > 1)
            MessageBox.Show("没有其他可加载的形象，请检查形象文件。", "蓝电兽",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void SelectPet(string id)
    {
        if (pet.IsBeingDragged || string.Equals(id, config.CurrentPet, StringComparison.OrdinalIgnoreCase))
            return;
        if (!catalog.TryGet(id, out var definition) || definition is null)
        {
            MessageBox.Show("无法加载所选形象，请检查形象文件。", "蓝电兽",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SavePetSelection(id, definition, automatic: false);
    }

    // A pet chosen by hand has priority, so it also turns automatic switching off.
    private void SavePetSelection(string id, PetDefinition definition, bool automatic)
    {
        var previous = config.CurrentPet;
        var (rotation, schedule) = (config.PetRotation, config.PetSchedule);
        bool stopAutoSwitch = !automatic && (rotation.Enabled || schedule.Enabled);
        config.CurrentPet = id;
        if (stopAutoSwitch)
        {
            config.PetRotation = rotation with { Enabled = false };
            config.PetSchedule = schedule with { Enabled = false };
        }
        if (!store.Save(config))
        {
            (config.CurrentPet, config.PetRotation, config.PetSchedule) = (previous, rotation, schedule);
            if (!automatic)
                MessageBox.Show("无法保存形象设置，请检查配置目录是否可写。", "蓝电兽",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        settings?.UpdatePetSelection(previous);
        if (stopAutoSwitch)
        {
            settings?.TurnOffAutoSwitch();
            ConfigureAutoSwitch();
        }
        ApplyPetAppearance(definition, automatic);
    }

    private void ApplyPetAppearance(PetDefinition definition, bool automatic = false)
    {
        pet.ApplySettings(definition, recordInteraction: !automatic);
        UpdateAppearanceMenuSelection();
        if (tray is not null)
        {
            using var icon = PetTrayIcon.Create(definition.TrayImage);
            tray.UpdateIcon(icon);
        }
    }
}
