using System.Collections.ObjectModel;
using System.ComponentModel;

namespace BBPet;

public partial class SettingsWindow
{
    // No value means the type is recognized automatically.
    private sealed record TypeOption(DeviceType? Value, string Label);

    private static readonly TypeOption[] TypeOptions =
    [
        new(null, "自动识别"),
        .. Enum.GetValues<DeviceType>().Where(x => x != DeviceType.Unknown).Select(x => new TypeOption(x, DeviceIcon.Label(x))),
        new(DeviceType.Unknown, "其他蓝牙设备")
    ];

    private sealed class DeviceChoice(string id, string name, DeviceType? chosenType, string alias, bool muted, bool fullMuted,
        bool connectionMuted) : INotifyPropertyChanged
    {
        private string details = "暂未读到电量";
        private DeviceType recognizedType;
        private TypeOption selectedType = TypeOptions.First(x => x.Value == chosenType);
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Icon => DeviceIcon.Glyph(SelectedType.Value ?? recognizedType);
        public string TypeLabel => DeviceIcon.Label(SelectedType.Value ?? recognizedType);
        public IReadOnlyList<TypeOption> Types => TypeOptions;
        public TypeOption SelectedType
        {
            get => selectedType;
            set
            {
                selectedType = value;
                NotifyType();
            }
        }
        public DeviceType RecognizedType
        {
            set
            {
                if (recognizedType == value)
                    return;
                recognizedType = value;
                NotifyType();
            }
        }
        public string Alias { get; set; } = alias;
        public bool Muted { get; set; } = muted;
        public bool FullMuted { get; set; } = fullMuted;
        public bool ConnectionMuted { get; set; } = connectionMuted;
        public string Details
        {
            get => details;
            set
            {
                details = value;
                PropertyChanged?.Invoke(this, new(nameof(Details)));
            }
        }

        private void NotifyType()
        {
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
            PropertyChanged?.Invoke(this, new(nameof(TypeLabel)));
        }
    }

    private readonly ObservableCollection<DeviceChoice> deviceChoices = [];

    internal void UpdateDeviceDetails(IReadOnlyList<BatteryDevice> devices)
    {
        var known = deviceChoices.Select(x => x.Id).ToHashSet();
        foreach (var device in devices.Where(x => known.Add(x.Id)))
            deviceChoices.Add(new(device.Id, device.Name,
                config.Devices.Types.TryGetValue(device.Id, out var type) ? type : null,
                config.Devices.Aliases.GetValueOrDefault(device.Id) ?? "",
                config.Devices.MutedAlerts.Contains(device.Id), config.Devices.MutedFull.Contains(device.Id),
                config.Devices.MutedConnections.Contains(device.Id)));
        var readings = devices.ToDictionary(x => x.Id);
        foreach (var choice in deviceChoices)
        {
            var reading = readings.GetValueOrDefault(choice.Id);
            choice.Details = reading is null ? "暂未读到电量" : FormatDeviceReading(reading);
            // With a saved choice, the reading carries that choice and not the recognized type.
            if (reading is not null && !config.Devices.Types.ContainsKey(choice.Id))
                choice.RecognizedType = reading.Type;
        }
    }

    private static string FormatDeviceReading(BatteryDevice reading) =>
        reading.Battery is null ? $"{(reading.Connected ? "已连接" : "未连接")} · 暂未读到电量" :
        $"{reading.Status} · {reading.ReadingDetails(DateTimeOffset.Now)}\n来源：{reading.SourceLabel}" +
        (reading.Connected && !reading.IsCached ? $"\n续航：{reading.ForecastLabel ?? "正在积累数据，电量下降几次后显示"}" : "");

    private DeviceSettings ReadDevices()
    {
        // Devices that are not listed now keep their saved alias, type and mute state.
        var aliases = new Dictionary<string, string>(config.Devices.Aliases);
        var types = new Dictionary<string, DeviceType>(config.Devices.Types);
        var muted = new HashSet<string>(config.Devices.MutedAlerts);
        var fullMuted = new HashSet<string>(config.Devices.MutedFull);
        var connectionMuted = new HashSet<string>(config.Devices.MutedConnections);
        foreach (var choice in deviceChoices)
        {
            string alias = choice.Alias.Trim();
            if (alias.Length == 0)
                aliases.Remove(choice.Id);
            else
                aliases[choice.Id] = alias;
            if (choice.SelectedType.Value is { } type)
                types[choice.Id] = type;
            else
                types.Remove(choice.Id);
            if (choice.Muted)
                muted.Add(choice.Id);
            else
                muted.Remove(choice.Id);
            if (choice.FullMuted)
                fullMuted.Add(choice.Id);
            else
                fullMuted.Remove(choice.Id);
            if (choice.ConnectionMuted)
                connectionMuted.Add(choice.Id);
            else
                connectionMuted.Remove(choice.Id);
        }
        return new()
        {
            Order = deviceChoices.Select(x => x.Id).Concat(config.Devices.Order).Distinct().ToList(),
            Aliases = aliases, Types = types, Cache = config.Devices.Cache, MutedAlerts = muted, MutedFull = fullMuted,
            ConnectionNotices = ConnectionNotices.IsChecked == true, MutedConnections = connectionMuted
        };
    }
}
