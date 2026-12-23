using System.Collections.ObjectModel;
using System.ComponentModel;

namespace BBPet;

public partial class SettingsWindow
{
    private sealed class DeviceChoice(string id, string name, DeviceType type, string alias, bool muted, bool fullMuted,
        bool connectionMuted) : INotifyPropertyChanged
    {
        private string details = "暂未读到电量";
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Icon { get; } = DeviceIcon.Glyph(type);
        public string TypeLabel { get; } = DeviceIcon.Label(type);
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
    }

    private readonly ObservableCollection<DeviceChoice> deviceChoices = [];

    internal void UpdateDeviceDetails(IReadOnlyList<BatteryDevice> devices)
    {
        var known = deviceChoices.Select(x => x.Id).ToHashSet();
        foreach (var device in devices.Where(x => known.Add(x.Id)))
            deviceChoices.Add(new(device.Id, device.Name, device.Type,
                config.Devices.Aliases.GetValueOrDefault(device.Id) ?? "",
                config.Devices.MutedAlerts.Contains(device.Id), config.Devices.MutedFull.Contains(device.Id),
                config.Devices.MutedConnections.Contains(device.Id)));
        var readings = devices.ToDictionary(x => x.Id);
        foreach (var choice in deviceChoices)
            choice.Details = readings.TryGetValue(choice.Id, out var reading) ? FormatDeviceReading(reading) : "暂未读到电量";
    }

    private static string FormatDeviceReading(BatteryDevice reading) =>
        reading.Battery is null ? $"{(reading.Connected ? "已连接" : "未连接")} · 暂未读到电量" :
        $"{reading.Status} · {reading.ReadingDetails(DateTimeOffset.Now)}\n来源：{reading.SourceLabel}" +
        (reading.Connected && !reading.IsCached ? $"\n续航：{reading.ForecastLabel ?? "正在积累数据，电量下降几次后显示"}" : "");

    private DeviceSettings ReadDevices()
    {
        // Devices that are not listed now keep their saved alias and mute state.
        var aliases = new Dictionary<string, string>(config.Devices.Aliases);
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
            Aliases = aliases, Cache = config.Devices.Cache, MutedAlerts = muted, MutedFull = fullMuted,
            ConnectionNotices = ConnectionNotices.IsChecked == true, MutedConnections = connectionMuted
        };
    }
}
