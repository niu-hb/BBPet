namespace BBPet;

// Decides when a reading deserves a reminder, and remembers what was announced.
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
