namespace BBPet.Tests;

[TestClass]
public class TrayBatteryTipTests
{
    private const int WindowsLimit = 127;

    private static string Build(bool quiet, params BatteryDevice[] devices) =>
        TrayBatteryTip.Build(devices, BluetoothState.Ready, new(), quiet);

    [TestMethod]
    public void ListsConnectedDevicesByLevel() => Assert.AreEqual("蓝电兽 BBPet\n键盘 8%\n耳机 90%（上次）",
        Build(false, new("a", "耳机", true, 90, IsCached: true), new("b", "键盘", true, 8), new("c", "鼠标", false, 5)));

    [TestMethod]
    public void ShowsDoNotDisturb() => Assert.AreEqual("蓝电兽 BBPet · 免打扰\n已连接的设备暂无电量", Build(true));

    [TestMethod]
    public void StaysWithinTheWindowsLimit()
    {
        var devices = Enumerable.Range(0, 200).Select(i => new BatteryDevice($"{i}", new string('长', 60), true, 100, IsCached: true));
        Assert.IsLessThanOrEqualTo(WindowsLimit, Build(true, [.. devices]).Length);
    }

    [TestMethod]
    public void DoesNotCutAnEmojiInHalf()
    {
        string name = new string('a', 18) + "\U0001F600" + "bcd";
        Assert.Contains(new string('a', 18) + "… 50%", Build(false, new BatteryDevice("a", name, true, 50)));
    }
}
