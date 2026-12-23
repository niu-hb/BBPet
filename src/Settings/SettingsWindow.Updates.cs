using System.Windows;

namespace BBPet;

public partial class SettingsWindow
{
    private void InitializeUpdates()
    {
        // Debug builds have no tray icon to report a new version.
        if (App.IsDebugBuild)
            AutoCheckUpdates.Visibility = Visibility.Collapsed;
        AutoCheckUpdates.IsChecked = config.Updates.AutoCheck;
        UpdateStatus.Text = $"当前版本 {UpdateChecker.CurrentLabel}";
    }

    private async void CheckUpdate(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateStatus.Text = "正在检查…";
        try
        {
            var latest = await UpdateChecker.ReadLatestAsync();
            bool newer = UpdateChecker.IsNewer(latest);
            DownloadUpdate.Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
            UpdateStatus.Text = newer ? $"发现新版本 {latest}，当前版本 {UpdateChecker.CurrentLabel}"
                : $"当前版本 {UpdateChecker.CurrentLabel} 已是最新";
        }
        catch (Exception error) when (UpdateChecker.IsNetworkError(error))
        {
            ConfigurationStore.Log("检查更新失败", error);
            UpdateStatus.Text = "检查失败，请确认能访问 GitHub 后重试。";
        }
        finally { CheckUpdateButton.IsEnabled = true; }
    }

    private void OpenDownloadPage(object sender, RoutedEventArgs e) => UpdateChecker.OpenDownloadPage();
}
