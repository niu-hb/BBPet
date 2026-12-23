using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BBPet;

internal enum ConnectionScope { AllPaired, ConnectedOnly }
internal enum UnknownHandling { ShowAsUnknown, HideUnknown, HideUnknownIfDisconnected }
internal enum FrameMode { Fixed, Adaptive }
internal enum ScaleLevel { Small, Medium, Large }
internal enum BatteryNotificationMode { WhenPetHidden, Always, Off }

internal sealed record PetRegistration(string Id, string Name, string Path, bool Builtin);
internal sealed record PetRotationEntry(string Id, bool Enabled);
internal sealed record PetRotationSettings
{
    public const int MinimumSeconds = 5;
    public const int MaximumSeconds = 86400;
    public const int DefaultIntervalSeconds = 300;
    public bool Enabled { get; init; }
    public int IntervalSeconds { get; init; } = DefaultIntervalSeconds;
    public PetRotationEntry[] Entries { get; init; } = [];
    public string[] AvailableParticipants(IEnumerable<PetRegistration> available)
    {
        var ids = available.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Entries.Where(x => x.Enabled && ids.Contains(x.Id)).Select(x => x.Id).ToArray();
    }

    public bool IsValid() => IntervalSeconds is >= MinimumSeconds and <= MaximumSeconds &&
        Entries is not null && Entries.All(x => x is not null && !string.IsNullOrWhiteSpace(x.Id)) &&
        Entries.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Entries.Length &&
        (!Enabled || Entries.Count(x => x.Enabled) >= 2);
}
internal sealed record VisibilitySettings(ConnectionScope ConnectionScope = ConnectionScope.AllPaired,
    UnknownHandling UnknownHandling = UnknownHandling.ShowAsUnknown);
internal sealed record PollingSettings(int ExpandedIntervalSec = 10, int ActiveIntervalSec = 60, int IdleIntervalSec = 180)
{
    public const int MinimumSeconds = 1;
    public const int MaximumSeconds = 3600;
    public bool IsValid() => new[] { ExpandedIntervalSec, ActiveIntervalSec, IdleIntervalSec }
        .All(x => x is >= MinimumSeconds and <= MaximumSeconds);
}
internal sealed record FrameSettings(FrameMode Mode = FrameMode.Fixed, int FixedValue = 60,
    int AdaptiveCeiling = 60, int AdaptiveFloor = 30)
{
    public static readonly int[] Rates = [30, 45, 60];
    public bool IsValid() => Rates.Contains(FixedValue) && Rates.Contains(AdaptiveCeiling) &&
        AdaptiveFloor == Rates[0];
}
internal sealed record WindowSettings(double? X = null, double? Y = null,
    ScaleLevel ScaleLevel = ScaleLevel.Medium, bool Hidden = false, bool HideInFullscreen = true,
    int IdleLieMinutes = WindowSettings.DefaultIdleLieMinutes, int SleepMinutes = WindowSettings.DefaultSleepMinutes)
{
    public const int DefaultIdleLieMinutes = 5;
    public const int DefaultSleepMinutes = 5;
    public const int MaximumRestMinutes = 1440;
    public bool IsValid() => IdleLieMinutes is >= 0 and <= MaximumRestMinutes &&
        SleepMinutes is >= 0 and <= MaximumRestMinutes;
}
internal sealed record LowBatterySettings(int[] Thresholds, int ClearThreshold = 20, int CooldownMinutes = 30,
    BatteryNotificationMode NotificationMode = BatteryNotificationMode.WhenPetHidden)
{
    public const int ClearMargin = 5;
    public const int MaximumThreshold = 100 - ClearMargin;
    public const int MaximumTiers = 5;
    public const int MaximumCooldownMinutes = 1440;
    public static LowBatterySettings Default => new([15, 10, 5]);
    public static bool AreThresholdsAllowed(int[] values) =>
        values.Length is > 0 and <= MaximumTiers && values.All(x => x is > 0 and <= MaximumThreshold);
}
internal sealed record FullBatterySettings(bool Enabled = true, int Level = FullBatterySettings.MaximumLevel)
{
    public const int MinimumLevel = 50;
    public const int MaximumLevel = 100;
    // The level must have been this far below the target. Otherwise a reading that bounces would repeat the reminder.
    public const int RearmMargin = 5;
    public bool IsValid() => Level is >= MinimumLevel and <= MaximumLevel;
}
internal sealed record UpdateSettings(bool AutoCheck = false, string? NotifiedVersion = null);
internal enum BatterySource { WindowsProperty, Gatt }
internal sealed record DeviceCache(int? LastBattery, DateTimeOffset? DisconnectedAt, BatterySource? Source = null,
    DateTimeOffset? ReadAt = null);
internal sealed record AlertState(int LastAlertedThreshold, DateTimeOffset LastAlertTime,
    Dictionary<int, DateTimeOffset> ThresholdTimes, bool Active = true);
internal sealed class DeviceSettings
{
    public List<string> Order { get; init; } = [];
    public Dictionary<string, string> Aliases { get; init; } = [];
    public Dictionary<string, DeviceCache> Cache { get; init; } = [];
    public HashSet<string> MutedAlerts { get; init; } = [];
    public HashSet<string> MutedFull { get; init; } = [];
    public bool ConnectionNotices { get; init; } = true;
    public HashSet<string> MutedConnections { get; init; } = [];
}
internal sealed class Configuration
{
    public int Version { get; init; } = 1;
    public UiTheme Theme { get; set; }
    public string CurrentPet { get; set; } = PetCatalog.DefaultPet;
    public PetRotationSettings PetRotation { get; set; } = new();
    public PetScheduleSettings PetSchedule { get; set; } = new();
    public VisibilitySettings Visibility { get; set; } = new();
    public PollingSettings Polling { get; set; } = new();
    public LowBatterySettings LowBattery { get; set; } = LowBatterySettings.Default;
    public FullBatterySettings FullBattery { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = HotkeySettings.Default;
    public FrameSettings FrameRate { get; set; } = new();
    public WindowSettings Window { get; set; } = new();
    public DeviceSettings Devices { get; set; } = new();
    public Dictionary<string, AlertState> AlertState { get; set; } = [];
    // Devices that have been below the full level since their last full reminder.
    public HashSet<string> FullPending { get; set; } = [];
    public Dictionary<string, BatteryUsage> Usage { get; init; } = [];
    public Reminder[] Reminders { get; set; } = [];
    public bool ReminderSound { get; set; } = true;
    public bool AutoStart { get; set; }

    public void Validate()
    {
        if (Version != 1 || string.IsNullOrWhiteSpace(CurrentPet) ||
            PetRotation?.IsValid() != true || PetSchedule?.IsValid() != true || Visibility is null || Polling?.IsValid() != true || FrameRate?.IsValid() != true ||
            Window?.IsValid() != true ||
            Hotkeys?.IsValid() != true ||
            Devices?.Order is null || Devices.Aliases is null || Devices.Cache is null || Devices.MutedAlerts is null ||
            Devices.MutedConnections is null || Devices.MutedFull is null || FullPending is null ||
            FullBattery?.IsValid() != true || Updates is null || Usage is null || Usage.Values.Any(x => x?.IsValid() != true) ||
            Reminders is null || Reminders.Any(x => x?.IsValid() != true) ||
            AlertState is null || LowBattery?.Thresholds is not { Length: > 0 } ||
            LowBattery.Thresholds.Any(x => x <= 0 || x >= LowBattery.ClearThreshold) ||
            LowBattery.ClearThreshold > 100 || LowBattery.CooldownMinutes <= 0 ||
            Devices.Order.Any(x => x is null) || Devices.Cache.Values.Any(x => x is null || x.LastBattery is < 0 or > 100) ||
            AlertState.Values.Any(x => x?.ThresholdTimes is null))
            throw new JsonException("配置值无效。");
    }
}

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
