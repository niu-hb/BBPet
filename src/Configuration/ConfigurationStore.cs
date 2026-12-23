using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BBPet;

internal sealed class ConfigurationStore
{
    private const long LogSizeLimit = 512 * 1024;
    private static readonly object LogLock = new();
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        App.ProfileName);
    private static readonly string ConfigPath = Path.Combine(Root, "config.json");
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public void Initialize()
    {
        Directory.CreateDirectory(Root);
        string probe = Path.Combine(Root, Path.GetRandomFileName());
        using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
        if (!App.IsDebugBuild)
            PortableDataImport.Run(Path.Combine(AppContext.BaseDirectory, "data"), Root);
    }

    // Read failures reach the caller: continuing with defaults would let the next save overwrite intact settings.
    public Configuration Load()
    {
        try
        {
            return ReadValidated(ConfigPath);
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (JsonException error)
        {
            Log("配置无效，使用默认值", error);
            File.Move(ConfigPath, ConfigPath + $".invalid-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            return new();
        }
    }

    internal static Configuration ReadValidated(string path)
    {
        using var stream = File.OpenRead(path);
        var config = JsonSerializer.Deserialize<Configuration>(stream, Json) ?? throw new JsonException();
        config.Validate();
        return config;
    }

    public bool Save(Configuration config)
    {
        try
        {
            Directory.CreateDirectory(Root);
            string temp = ConfigPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(config, Json));
            File.Move(temp, ConfigPath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log("保存配置失败", error);
            return false;
        }
    }

    public static void Log(string message, Exception? error = null)
    {
        lock (LogLock)
        {
            try
            {
                string folder = Path.Combine(Root, "logs");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "bbpet.log");
                if (File.Exists(path) && new FileInfo(path).Length >= LogSizeLimit)
                    File.Move(path, Path.Combine(folder, "bbpet.previous.log"), overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message} {error}{Environment.NewLine}");
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceError(failure.ToString()); }
        }
    }
}
