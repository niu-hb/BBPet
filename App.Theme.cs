using System.Windows;
using System.Windows.Controls;

namespace BBPet;

internal sealed partial class App
{
    private readonly List<MenuItem> themeMenus = [];

    private void PopulateThemeMenu(MenuItem parent)
    {
        foreach (var (theme, label) in Theme.Choices)
        {
            var item = new MenuItem
            {
                Header = label, IsCheckable = true, CommandParameter = theme, Style = (Style)MenuStyles["PetMenuItem"]
            };
            item.Click += (_, _) => SelectTheme(theme);
            parent.Items.Add(item);
        }
        themeMenus.Add(parent);
        UpdateThemeMenuSelection();
    }

    private void UpdateThemeMenuSelection()
    {
        foreach (MenuItem item in themeMenus.SelectMany(x => x.Items.Cast<MenuItem>()))
        {
            bool current = config.Theme.Equals(item.CommandParameter);
            item.IsChecked = current;
            item.IsEnabled = !current;
        }
    }

    private void SelectTheme(UiTheme theme)
    {
        var previous = config.Theme;
        config.Theme = theme;
        if (!store.Save(config))
        {
            config.Theme = previous;
            // The click has already moved the check mark.
            UpdateThemeMenuSelection();
            MessageBox.Show("无法保存界面风格，请检查配置目录是否可写。", "蓝电兽", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        settings?.UpdateThemeSelection();
        ApplyTheme(theme);
    }

    private void ApplyTheme(UiTheme theme)
    {
        Theme.Apply(theme);
        pet.RefreshTheme();
        if (settings is not null)
            Theme.ApplyMode(settings);
        UpdateThemeMenuSelection();
    }
}
