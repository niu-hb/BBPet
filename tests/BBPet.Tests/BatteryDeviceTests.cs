namespace BBPet.Tests;

[TestClass]
public class BatteryDeviceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [TestMethod]
    [DataRow(0.5, "预计还能用不到 1 小时")]
    [DataRow(2.6, "预计还能用约 2.5 小时")]
    [DataRow(30.2, "预计还能用约 30 小时")]
    [DataRow(96.0, "预计还能用约 4 天")]
    public void ForecastGetsCoarserWithTime(double hours, string expected) =>
        Assert.AreEqual(expected, new BatteryDevice("a", "a", true, 50, Remaining: TimeSpan.FromHours(hours)).ForecastLabel);

    [TestMethod]
    [DataRow(true, 19, true)]
    [DataRow(true, 20, false)]
    [DataRow(false, 5, false)]
    [DataRow(true, null, false)]
    public void OnlyConnectedDevicesNeedCharging(bool connected, int? battery, bool expected) =>
        Assert.AreEqual(expected, new BatteryDevice("a", "a", connected, battery).NeedsCharging(20));

    [TestMethod]
    [DataRow(0, false, "刚刚读取")]
    [DataRow(0, true, "上次读数 · 不到 1 分钟前")]
    [DataRow(5, false, "上次读数 · 5 分钟前")]
    [DataRow(125, true, "上次读数 · 2 小时前")]
    public void DescribesTheAgeOfAReading(int minutes, bool cached, string expected) =>
        Assert.AreEqual(expected, new BatteryDevice("a", "a", true, 50, Now.AddMinutes(-minutes), IsCached: cached).ReadingDetails(Now));

    [TestMethod]
    public void HiddenDevicesFollowTheRules()
    {
        var offline = new BatteryDevice("a", "a", false, 50);
        var unknown = new BatteryDevice("b", "b", false, null);
        Assert.IsTrue(offline.ShouldShow(new()));
        Assert.IsFalse(offline.ShouldShow(new(ConnectionScope.ConnectedOnly)));
        Assert.IsTrue(unknown.ShouldShow(new()));
        Assert.IsFalse(unknown.ShouldShow(new(UnknownHandling: UnknownHandling.HideUnknownIfDisconnected)));
    }
}
