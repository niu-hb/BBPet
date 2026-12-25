namespace BBPet.Tests;

[TestClass]
public class BatteryAlertsTests
{
    private const string Id = "mouse";
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly Configuration config = new();
    private readonly BatteryAlerts alerts;

    public BatteryAlertsTests() => alerts = new(config);

    private int? Observe(int value, int minutes = 0) => alerts.Observe(Id, value, Start.AddMinutes(minutes)).Threshold;

    [TestMethod]
    public void AlertsOncePerThreshold()
    {
        Assert.IsNull(Observe(16));
        Assert.AreEqual(15, Observe(15));
        Assert.IsNull(Observe(14));
        Assert.AreEqual(10, Observe(9));
        Assert.AreEqual(5, Observe(5));
        Assert.IsNull(Observe(1));
    }

    [TestMethod]
    public void SkippedThresholdsAlertOnlyForTheLowest()
    {
        Assert.AreEqual(5, Observe(3));
        Assert.IsNull(Observe(8, minutes: 60));
    }

    [TestMethod]
    public void ChargingRearmsTheAlert()
    {
        Assert.AreEqual(15, Observe(15));
        Assert.IsNull(Observe(20, minutes: 1));
        Assert.AreEqual(15, Observe(15, minutes: 2));
    }

    [TestMethod]
    public void ReconnectingRepeatsOnlyAfterTheCooldown()
    {
        Assert.AreEqual(15, Observe(15));
        Assert.IsTrue(alerts.Disconnect(Id));
        Assert.IsNull(Observe(15, minutes: 29));
        Assert.AreEqual(15, Observe(15, minutes: 30));
    }

    [TestMethod]
    public void MutedDeviceDoesNotAlert()
    {
        config.Devices.MutedAlerts.Add(Id);
        Assert.IsNull(Observe(3));
    }

    [TestMethod]
    public void FullAlertNeedsAChargeFromBelowTheMargin()
    {
        Assert.IsFalse(alerts.ObserveFull(Id, 100).Full);
        Assert.IsFalse(alerts.ObserveFull(Id, 96).Full);
        Assert.IsFalse(alerts.ObserveFull(Id, 100).Full);
        Assert.IsFalse(alerts.ObserveFull(Id, 95).Full);
        Assert.IsTrue(alerts.ObserveFull(Id, 100).Full);
        Assert.IsFalse(alerts.ObserveFull(Id, 100).Full);
    }

    [TestMethod]
    public void FullAlertRespectsLevelAndMute()
    {
        config.FullBattery = new(Level: 80);
        alerts.ObserveFull(Id, 50);
        Assert.IsTrue(alerts.ObserveFull(Id, 80).Full);
        config.Devices.MutedFull.Add(Id);
        alerts.ObserveFull(Id, 50);
        Assert.IsFalse(alerts.ObserveFull(Id, 80).Full);
    }
}
