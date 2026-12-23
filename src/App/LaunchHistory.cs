using System.IO;
using System.Text.Json;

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
