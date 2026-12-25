namespace BBPet.Tests;

[TestClass]
public class BatteryHistoryTests
{
    private const string Id = "mouse";
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LongestGap = TimeSpan.FromMinutes(10);
    private readonly BatteryHistory history = new();

    private void Observe(int level, double minutes) => history.Observe(Id, level, Start.AddMinutes(minutes), LongestGap);

    [TestMethod]
    public void SameLevelExtendsTheRun()
    {
        Observe(50, 0);
        Observe(50, 5);
        Observe(51, 10);
        var run = Assert.ContainsSingle(history.Runs(Id));
        Assert.AreEqual(Start.AddMinutes(10), run.To);
        Assert.AreEqual(50, run.Level);
    }

    [TestMethod]
    public void GapStartsARunThatIsNotJoined()
    {
        Observe(50, 0);
        Observe(50, 11);
        Assert.HasCount(2, history.Runs(Id));
        Assert.IsFalse(history.Runs(Id)[1].Joined);
    }

    [TestMethod]
    public void OldAndFutureRunsAreDropped()
    {
        Observe(50, 0);
        Observe(40, BatteryHistory.Kept.TotalMinutes + 1);
        Assert.AreEqual(40, Assert.ContainsSingle(history.Runs(Id)).Level);
        Observe(30, 0);
        Assert.AreEqual(30, Assert.ContainsSingle(history.Runs(Id)).Level);
    }

    [TestMethod]
    public void FindsChargesAndIgnoresBounces()
    {
        int[] levels = [50, 40, 60, 80, 70, 72, 60];
        var runs = levels.Select((level, i) =>
            new BatteryRun(Start.AddHours(i), Start.AddHours(i).AddMinutes(30), level, Joined: true)).ToArray();
        var charge = Assert.ContainsSingle(BatteryHistory.Charges(runs));
        Assert.AreEqual(new BatteryCharge(Start.AddHours(1).AddMinutes(30), Start.AddHours(3), 40, 80), charge);
    }
}
