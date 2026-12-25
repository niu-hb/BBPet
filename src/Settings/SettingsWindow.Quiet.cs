namespace BBPet;

public partial class SettingsWindow
{
    private void InitializeQuiet()
    {
        UpdateQuietSelection();
        QuietScheduled.IsChecked = config.Quiet.Scheduled;
        QuietSlots.Text = config.Quiet.Slots;
        QuietInFullscreen.IsChecked = config.Quiet.InFullscreen;
    }

    // The menu can switch it while this window is open.
    internal void UpdateQuietSelection() => QuietEnabled.IsChecked = config.Quiet.Enabled;

    private QuietSettings? ReadQuiet()
    {
        var result = new QuietSettings(QuietEnabled.IsChecked == true, QuietScheduled.IsChecked == true, QuietSlots.Text.Trim(),
            QuietInFullscreen.IsChecked == true);
        if (result.IsValid())
            return result;
        Reject(RemindersTab, QuietSlots, "免打扰时段需填写为 22:00-08:00 这样的格式，多段用逗号分隔。");
        return null;
    }
}
