namespace BBPet;

internal enum BluetoothState { Checking, Ready, NoAdapter, RadioOff, Unavailable }

internal sealed record BatteryDevice(string Id, string Name, bool Connected, int? Battery)
{
    public static bool ShouldShow(BatteryDevice device, ConnectionScope connectionScope, UnknownHandling unknownHandling)
    {
        if (connectionScope == ConnectionScope.ConnectedOnly && !device.Connected)
            return false;
        return device.Battery.HasValue || unknownHandling == UnknownHandling.ShowAsUnknown ||
            (unknownHandling == UnknownHandling.HideUnknownIfDisconnected && device.Connected);
    }

    public string Level => Battery is int value ? $"{value}%" : "电量未知";
    public string Status => Connected ? Level : $"{Level} · 未连接";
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

    public (bool Changed, int? Threshold) Observe(string id, int value, DateTimeOffset now)
    {
        config.AlertState.TryGetValue(id, out var state);
        if (value >= config.LowBattery.ClearThreshold)
            return (config.AlertState.Remove(id), null);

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
