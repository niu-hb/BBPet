namespace BBPet.Tests;

[TestClass]
public class ReminderTests
{
    private const int TenOClock = 10 * 60;
    // Daily reminders use the local time of day.
    private static readonly DateTimeOffset Nine = new(new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Local));

    private static Reminder Create(ReminderKind kind, int minutes) => new Reminder("a", "text", kind, minutes).Schedule(Nine);

    [TestMethod]
    public void DailyFiresAndMovesToTheNextDay()
    {
        var reminder = Create(ReminderKind.Daily, TenOClock);
        Assert.IsFalse(reminder.Advance(Nine.AddMinutes(59)).Fire);
        var (next, fire) = reminder.Advance(Nine.AddHours(1));
        Assert.IsTrue(fire);
        Assert.AreEqual(new DateTime(2026, 1, 2, 10, 0, 0), next.Due!.Value.LocalDateTime);
    }

    [TestMethod]
    public void RepeatingReminderMissedDuringSleepIsSkipped()
    {
        var (next, fire) = Create(ReminderKind.Interval, 30).Advance(Nine.AddMinutes(41));
        Assert.IsFalse(fire);
        Assert.AreEqual(Nine.AddMinutes(71), next.Due);
    }

    [TestMethod]
    [DataRow(nameof(ReminderKind.Once), TenOClock)]
    [DataRow(nameof(ReminderKind.Countdown), 60)]
    public void SingleReminderFiresLateAndTurnsItselfOff(string kind, int minutes)
    {
        var (next, fire) = Create(Enum.Parse<ReminderKind>(kind), minutes).Advance(Nine.AddHours(5));
        Assert.IsTrue(fire);
        Assert.IsFalse(next.Enabled);
        Assert.IsNull(next.Due);
    }
}
