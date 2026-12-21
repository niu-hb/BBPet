namespace BBPet;

internal enum ReminderKind { Daily, Once, Interval, Countdown }

// Minutes is a time of day for Daily and Once, and a duration for Interval and Countdown.
internal sealed record Reminder(string Id, string Text, ReminderKind Kind, int Minutes, bool Enabled = true,
    DateTimeOffset? Due = null)
{
    public const int MaximumMinutes = 1440;
    // A repeating reminder missed by more than this, such as during sleep, waits for its next turn.
    private static readonly TimeSpan LateLimit = TimeSpan.FromMinutes(10);

    public static bool UsesTimeOfDay(ReminderKind kind) => kind is ReminderKind.Daily or ReminderKind.Once;
    private bool Repeats => Kind is ReminderKind.Daily or ReminderKind.Interval;

    public bool IsValid() => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Text) &&
        (UsesTimeOfDay(Kind) ? Minutes is >= 0 and < TimeSlot.MinutesPerDay : Minutes is > 0 and <= MaximumMinutes);

    public Reminder Schedule(DateTimeOffset now) => this with { Due = Enabled ? NextDue(now) : null };

    public (Reminder Next, bool Fire) Advance(DateTimeOffset now)
    {
        if (!Enabled || now < Due)
            return (this, false);
        if (Due is not { } due)
            return (Schedule(now), false);
        return Repeats ? (Schedule(now), now - due <= LateLimit) : (this with { Enabled = false, Due = null }, true);
    }

    private DateTimeOffset NextDue(DateTimeOffset now)
    {
        if (!UsesTimeOfDay(Kind))
            return now.AddMinutes(Minutes);
        var local = now.LocalDateTime;
        var due = local.Date.AddMinutes(Minutes);
        return new(due > local ? due : due.AddDays(1));
    }
}
