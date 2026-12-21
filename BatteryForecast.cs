namespace BBPet;

internal sealed record BatteryDrop(int Percent, double Minutes);

// Learns how fast a device drains from the connected time between two drops. It needs no timer of its own:
// every successful reading is observed, and only a drop of the level produces a sample.
internal sealed record BatteryUsage(int Level, BatterySource Source, DateTimeOffset SeenAt, BatteryDrop[] Drops,
    double Minutes = 0, bool Anchored = false)
{
    // Some devices bounce by a percent or two. A larger rise means the device was charged.
    private const int RiseTolerance = 2;
    // Keep recent samples only, so the forecast follows a change in how the device is used.
    private const int KeptPercent = 40;
    private const int MinimumPercent = 5;
    private const double MinimumMinutes = 30;

    public static BatteryUsage Observe(BatteryUsage? previous, int value, BatterySource source, DateTimeOffset now,
        TimeSpan longestGap)
    {
        if (previous is null || previous.Source != source || value > previous.Level + RiseTolerance)
            return new(value, source, now, previous?.Drops ?? []);

        var elapsed = now - previous.SeenAt;
        // Time while the device or the computer was off does not count as use.
        bool watched = elapsed >= TimeSpan.Zero && elapsed <= longestGap;
        double minutes = previous.Minutes + (watched ? elapsed.TotalMinutes : 0);
        if (value >= previous.Level)
            return previous with { SeenAt = now, Minutes = minutes };

        // The first drop after charging or an unwatched drop started at an unknown point within its step.
        var drops = watched && previous.Anchored
            ? Trim([.. previous.Drops, new(previous.Level - value, minutes)]) : previous.Drops;
        return new(value, source, now, drops, Anchored: watched);
    }

    public TimeSpan? Remaining(int value)
    {
        int percent = Drops.Sum(x => x.Percent);
        double minutes = Drops.Sum(x => x.Minutes);
        if (percent < MinimumPercent || minutes < MinimumMinutes)
            return null;
        double rate = percent / minutes;
        // Devices that report steps of 10% stay on one value for long, so subtract what was used since the last drop.
        double usedSinceDrop = Math.Min(Minutes * rate, Drops[^1].Percent);
        return TimeSpan.FromMinutes(Math.Max(0, value - usedSinceDrop) / rate);
    }

    public bool IsValid() => Drops is not null && Minutes >= 0 && Drops.All(x => x is { Percent: > 0, Minutes: >= 0 });

    private static BatteryDrop[] Trim(BatteryDrop[] drops)
    {
        int first = 0;
        int percent = drops.Sum(x => x.Percent);
        while (percent - drops[first].Percent >= KeptPercent)
            percent -= drops[first++].Percent;
        return drops[first..];
    }
}
