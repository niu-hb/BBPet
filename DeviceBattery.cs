namespace BBPet;

internal enum BluetoothState { Checking, Ready, NoAdapter, RadioOff, Unavailable }

internal sealed record BatteryDevice(string Id, string Name, bool Connected, int? Battery,
    DateTimeOffset? ReadAt = null, BatterySource? Source = null, bool IsCached = false,
    TimeSpan? Remaining = null)
{
    private const int PreciseHours = 10;
    private const int MaximumHours = 72;
    private static readonly TimeSpan FreshReading = TimeSpan.FromMinutes(1);
    public static bool ShouldShow(BatteryDevice device, ConnectionScope connectionScope, UnknownHandling unknownHandling)
    {
        if (connectionScope == ConnectionScope.ConnectedOnly && !device.Connected)
            return false;
        return device.Battery.HasValue || unknownHandling == UnknownHandling.ShowAsUnknown ||
            (unknownHandling == UnknownHandling.HideUnknownIfDisconnected && device.Connected);
    }

    public string Level => Battery is int value ? $"{value}%" : "电量未知";
    public string FullText => Battery == FullBatterySettings.MaximumLevel ? $"{Name} 充满电啦" : $"{Name} 已充到 {Battery}%";
    public string Status => Connected ? Level : $"{Level} · 未连接";

    // Counted in connected time, because that is what the forecast is learned from.
    public string? ForecastLabel => Remaining is not { } left ? null : "预计还能用" + (
        left.TotalHours < 1 ? "不到 1 小时" :
        left.TotalHours < PreciseHours ? $"约 {Math.Round(left.TotalHours * 2) / 2:0.#} 小时" :
        left.TotalHours < MaximumHours ? $"约 {left.TotalHours:0} 小时" : $"约 {left.TotalDays:0} 天");

    public string ReadingDetails(DateTimeOffset now)
    {
        if (Battery is null)
            return "暂未读到电量";
        if (!IsCached && ReadAt is { } fresh && now - fresh < FreshReading)
            return "刚刚读取";
        if (ReadAt is not { } read)
            return "上次读数 · 读取时间未知";
        var age = now - read;
        string elapsed = age < FreshReading ? "不到 1 分钟前" :
            age.TotalHours < 1 ? $"{(int)age.TotalMinutes} 分钟前" :
            age.TotalDays < 1 ? $"{(int)age.TotalHours} 小时前" : $"{(int)age.TotalDays} 天前";
        return $"上次读数 · {elapsed}";
    }

    public string SourceLabel => Source switch
    {
        BatterySource.WindowsProperty => "Windows 设备属性",
        BatterySource.Gatt => "蓝牙 GATT 电池服务",
        _ => "未知"
    };
}

internal sealed class BatteryAlerts(Configuration config)
{
    public bool Disconnect(string id)
    {
        if (!config.AlertState.TryGetValue(id, out var state) || !state.Active)
            return false;
        config.AlertState[id] = state with { Active = false };
        return true;
    }

    // Needs no charging state, which most devices do not report. It also works when a device charges while disconnected.
    public (bool Changed, bool Full) ObserveFull(string id, int value)
    {
        if (value <= config.FullBattery.Level - FullBatterySettings.RearmMargin)
            return (config.FullPending.Add(id), false);
        if (value < config.FullBattery.Level || !config.FullPending.Remove(id))
            return (false, false);
        return (true, config.FullBattery.Enabled && !config.Devices.MutedFull.Contains(id));
    }

    public (bool Changed, int? Threshold) Observe(string id, int value, DateTimeOffset now)
    {
        config.AlertState.TryGetValue(id, out var state);
        if (value >= config.LowBattery.ClearThreshold)
            return (config.AlertState.Remove(id), null);
        if (config.Devices.MutedAlerts.Contains(id))
            return (false, null);

        var thresholds = config.LowBattery.Thresholds.Where(x => value <= x).ToArray();
        if (thresholds.Length == 0)
            return (false, null);

        int threshold = thresholds.Min();
        if (state is { Active: true } && state.LastAlertedThreshold <= threshold)
            return (false, null);

        var times = state is null ? [] : new Dictionary<int, DateTimeOffset>(state.ThresholdTimes);
        if (times.TryGetValue(threshold, out var last) &&
            now - last < TimeSpan.FromMinutes(config.LowBattery.CooldownMinutes))
            return (false, null);

        foreach (int crossed in thresholds)
            times[crossed] = now;
        config.AlertState[id] = new(threshold, now, times);
        return (true, threshold);
    }
}
