using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BBPet;

internal sealed record LaunchHistory(string ExecutablePath, Guid TrayGuid)
{
    private static readonly string FilePath = Path.Combine(ConfigurationStore.Root, "last-launch.json");

    public static bool IsSamePath(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    public static string? FindOtherCopy(string path)
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            var prior = JsonSerializer.Deserialize<LaunchHistory>(stream, ConfigurationStore.Json);
            string? previous = prior?.ExecutablePath;
            return previous is not null && Path.IsPathFullyQualified(previous) &&
                !IsSamePath(previous, path) && File.Exists(previous) ? previous : null;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            ConfigurationStore.Log("读取 BBPet 启动记录失败", error);
            return null;
        }
    }

    public static void Save(string path, Guid trayGuid)
    {
        try
        {
            string staged = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(staged, JsonSerializer.Serialize(new LaunchHistory(path, trayGuid), ConfigurationStore.Json));
            File.Move(staged, FilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { ConfigurationStore.Log("保存 BBPet 启动记录失败", error); }
    }
}

internal static class LaunchNotice
{
    public static bool ConfirmOtherCopy(string previous) =>
        Show(previous, "蓝电兽 · 启动位置", "上次从以下位置启动 BBPet，原程序仍然存在。", confirmLaunch: true);

    public static void ShowRunningCopy(string path) =>
        Show(path, "蓝电兽 · 已在运行", "已唤出正在以下位置运行的 BBPet。", confirmLaunch: false);

    private static bool Show(string path, string title, string text, bool confirmLaunch)
    {
        var window = new Window
        {
            Title = title,
            Width = 510,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.White,
            FontSize = 13
        };
        var body = new StackPanel { Margin = new Thickness(20) };
        body.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBox
        {
            Text = path, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            MaxHeight = 96, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 9, 0, 15), Padding = new Thickness(8, 5, 8, 5)
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button
        {
            Content = confirmLaunch ? "取消" : "知道了", IsCancel = true, IsDefault = !confirmLaunch,
            MinWidth = 74, Padding = new Thickness(8, 5, 8, 5)
        });
        if (confirmLaunch)
        {
            var launch = new Button
            {
                Content = "在此启动", IsDefault = true, MinWidth = 88,
                Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 5, 8, 5)
            };
            launch.Click += (_, _) => window.DialogResult = true;
            buttons.Children.Add(launch);
        }
        body.Children.Add(buttons);
        window.Content = body;
        return window.ShowDialog() == true;
    }
}
