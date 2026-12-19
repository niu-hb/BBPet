using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BBPet;

public partial class SettingsWindow
{
    private readonly PetHotkeys hotkeys;

    private void InitializeShortcuts()
    {
        ShowShortcutChoices(config.Hotkeys);
        foreach (var combo in new[] { StartModifiers, StartKey, StopModifiers, StopKey, HomeModifiers, HomeKey, SwitchPetModifiers, SwitchPetKey })
            combo.SelectionChanged += (_, _) => UpdateShortcutStatus();
        UpdateShortcutHelp();
    }

    private void ResetShortcuts(object sender, RoutedEventArgs e)
    {
        ShowShortcutChoices(HotkeySettings.Default);
        ErrorMessage.Text = "";
    }

    private void ShowShortcutChoices(HotkeySettings shortcuts)
    {
        BindChoices(StartModifiers, StartKey, shortcuts.Start);
        BindChoices(StopModifiers, StopKey, shortcuts.Stop);
        BindChoices(HomeModifiers, HomeKey, shortcuts.Home);
        BindChoices(SwitchPetModifiers, SwitchPetKey, shortcuts.SwitchPet);
        UpdateShortcutStatus();
    }

    private static void BindChoices(ComboBox modifiers, ComboBox key, HotkeyBinding? binding)
    {
        Fill(modifiers, binding?.Modifiers ?? HotkeyBinding.ModifierChoices[0],
            HotkeyBinding.ModifierChoices.Select(value => (value, HotkeyBinding.ModifierLabel(value))).ToArray());
        Fill(key, binding?.Key ?? Key.None, new[] { (Key.None, "禁用") }.Concat(HotkeyBinding.KeyChoices
            .Select(value => (value, HotkeyBinding.KeyLabel(value)))).ToArray());
    }

    private HotkeySettings ReadShortcuts() =>
        new(Read(StartModifiers, StartKey), Read(StopModifiers, StopKey), Read(HomeModifiers, HomeKey),
            Read(SwitchPetModifiers, SwitchPetKey));

    private static HotkeyBinding? Read(ComboBox modifiers, ComboBox key) =>
        key.SelectedValue is Key value && value != Key.None && modifiers.SelectedValue is ShortcutModifiers flags
            ? new(flags, value) : null;

    private void UpdateShortcutStatus()
    {
        var draft = ReadShortcuts();
        Update(StartModifiers, StartKeyStatus, draft.Start, config.Hotkeys.Start);
        Update(StopModifiers, StopKeyStatus, draft.Stop, config.Hotkeys.Stop);
        Update(HomeModifiers, HomeKeyStatus, draft.Home, config.Hotkeys.Home);
        Update(SwitchPetModifiers, SwitchPetKeyStatus, draft.SwitchPet, config.Hotkeys.SwitchPet);

        void Update(ComboBox modifiers, TextBlock status, HotkeyBinding? binding, HotkeyBinding? saved)
        {
            modifiers.IsEnabled = binding is not null;
            status.Text = binding is null ? "已禁用" :
                binding != saved ? "保存时检测占用" : hotkeys.IsRegistered(binding) ? "已注册" : "未注册，可能被其他应用占用";
        }
    }

    private void UpdateShortcutHelp()
    {
        var saved = config.Hotkeys;
        ShortcutHelp.Text = $"{HelpLabel(saved.Start)}　开始散步\n{HelpLabel(saved.Stop)}　原地卧趴\n" +
            $"{HelpLabel(saved.Home)}　走回主屏幕右下角\n{HelpLabel(saved.SwitchPet)}　切换形象";
    }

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
                StartupTab.IsSelected = true;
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
