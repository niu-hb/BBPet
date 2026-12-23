using System.ComponentModel;
using System.Windows;

namespace BBPet;

public partial class SettingsWindow
{
    private readonly PetHotkeys hotkeys;

    private ShortcutRow[] shortcutRows = [];

    private sealed class ShortcutRow(string label, Action changed) : INotifyPropertyChanged
    {
        private HotkeyBinding? shortcut;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Label { get; } = label;
        public string Status { get; private set; } = "";
        public HotkeyBinding? Shortcut
        {
            get => shortcut;
            set
            {
                shortcut = value;
                changed();
            }
        }

        public void Load(HotkeyBinding? binding) => shortcut = binding;

        public void Update(string status)
        {
            Status = status;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    private void InitializeShortcuts()
    {
        shortcutRows = HotkeySettings.Labels.Select(label => new ShortcutRow(label, UpdateShortcutStatus)).ToArray();
        ShowShortcuts(config.Hotkeys);
        ShortcutList.ItemsSource = shortcutRows;
        UpdateShortcutHelp();
    }

    private void ResetShortcuts(object sender, RoutedEventArgs e)
    {
        ShowShortcuts(HotkeySettings.Default);
        ErrorMessage.Text = "";
    }

    private void ShowShortcuts(HotkeySettings shortcuts)
    {
        foreach (var (row, binding) in shortcutRows.Zip(shortcuts.Values()))
            row.Load(binding);
        UpdateShortcutStatus();
    }

    private HotkeySettings ReadShortcuts() => new(shortcutRows[0].Shortcut, shortcutRows[1].Shortcut,
        shortcutRows[2].Shortcut, shortcutRows[3].Shortcut);

    private void ClearShortcut(object sender, RoutedEventArgs e) =>
        ((ShortcutRow)((FrameworkElement)sender).DataContext).Shortcut = null;

    private void UpdateShortcutStatus()
    {
        foreach (var (row, saved) in shortcutRows.Zip(config.Hotkeys.Values()))
            row.Update(ShortcutStatus(row, saved));
    }

    private string ShortcutStatus(ShortcutRow row, HotkeyBinding? saved)
    {
        if (row.Shortcut is not { } binding)
            return "已禁用";
        if (shortcutRows.FirstOrDefault(x => x != row && x.Shortcut == binding) is { } other)
            return $"与「{other.Label}」重复";
        if (binding == saved && hotkeys.IsRegistered(binding))
            return "已注册";
        return hotkeys.IsAvailable(binding) ? "可用，保存后生效" : "已被其他程序或 Windows 占用，请换一个";
    }

    private void UpdateShortcutHelp() => ShortcutHelp.Text = string.Join('\n',
        config.Hotkeys.Values().Zip(HotkeySettings.Labels, (saved, label) => $"{HelpLabel(saved)}　{label}"));

    private string HelpLabel(HotkeyBinding? saved) => saved is null ? "已禁用" :
        hotkeys.IsRegistered(saved) ? saved.Display : $"{saved.Display}（未注册）";

    private void RetryShortcuts(object sender, RoutedEventArgs e)
    {
        if (ReadShortcuts() != config.Hotkeys)
        {
            ErrorMessage.Text = "请先保存快捷键修改。";
            return;
        }
        ErrorMessage.Text = hotkeys.RetryMissing(config.Hotkeys);
        UpdateShortcutStatus();
        UpdateShortcutHelp();
    }

    private bool TryCommitSettings(Configuration draft)
    {
        if (!draft.Hotkeys.IsValid())
        {
            ShortcutsTab.IsSelected = true;
            ErrorMessage.Text = "不同动作不能使用重复的快捷键。";
            return false;
        }

        bool Commit()
        {
            bool startupChanged = !App.IsDebugBuild && draft.AutoStart != config.AutoStart;
            if (startupChanged && !TrySetAutoStart(draft.AutoStart))
            {
                GeneralTab.IsSelected = true;
                ErrorMessage.Text = "无法写入 Windows 开机启动设置。";
                return false;
            }
            if (persist(draft))
                return true;

            ErrorMessage.Text = startupChanged && !TrySetAutoStart(config.AutoStart)
                ? "无法保存设置，也无法恢复原来的开机启动设置。" : "无法保存设置。请检查配置目录是否可写后重试。";
            return false;
        }

        string? error = null;
        bool sameShortcuts = draft.Hotkeys == config.Hotkeys;
        bool applied = sameShortcuts ? Commit() : hotkeys.TryApply(draft.Hotkeys, Commit, out error);
        if (applied)
        {
            if (sameShortcuts)
                hotkeys.RetryMissing(draft.Hotkeys);
            return true;
        }
        if (error is not null)
        {
            ShortcutsTab.IsSelected = true;
            ErrorMessage.Text = error;
        }
        return false;
    }
}
