namespace BBPet.Tests;

[TestClass]
public class BatteryUsageTests
{
    private const BatterySource Source = BatterySource.Gatt;
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LongestGap = TimeSpan.FromMinutes(10);

    private static BatteryUsage Observe(BatteryUsage? previous, int value, double minutes, BatterySource source = Source) =>
        BatteryUsage.Observe(previous, value, source, Start.AddMinutes(minutes), LongestGap);

    // Loses 1% every 10 minutes.
    private static BatteryUsage Drain(int from, int to)
    {
        var usage = Observe(null, from, 0);
        for (int level = from - 1, minutes = 10; level >= to; level--, minutes += 10)
            usage = Observe(usage, level, minutes);
        return usage;
    }

    [TestMethod]
    public void NeedsEnoughDropsForAForecast()
    {
        Assert.IsNull(Drain(100, 95).Remaining(95));
        Assert.IsNotNull(Drain(100, 94).Remaining(94));
    }

    [TestMethod]
    public void ForecastFollowsTheRate() =>
        Assert.AreEqual(900, Drain(100, 90).Remaining(90)!.Value.TotalMinutes, delta: 0.01);

    [TestMethod]
    public void UnwatchedTimeDoesNotCount()
    {
        var usage = Drain(100, 90);
        var later = Observe(usage, 80, minutes: 10_000);
        Assert.HasCount(usage.Drops.Length, later.Drops);
        Assert.IsFalse(later.Anchored);
    }

    [TestMethod]
    public void ChargingKeepsWhatWasLearned()
    {
        var usage = Drain(100, 90);
        var charged = Observe(usage, 100, 105);
        CollectionAssert.AreEqual(usage.Drops, charged.Drops);
        Assert.AreEqual(100, charged.Level);
    }

    [TestMethod]
    public void SmallBounceIsNotACharge() => Assert.AreEqual(90, Observe(Drain(100, 90), 92, 105).Level);

    [TestMethod]
    public void OldDropsAreForgotten() => Assert.AreEqual(40, Drain(100, 20).Drops.Sum(x => x.Percent));
}
