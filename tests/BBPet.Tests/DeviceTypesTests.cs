namespace BBPet.Tests;

[TestClass]
public class DeviceTypesTests
{
    [TestMethod]
    [DataRow(1, 1, nameof(DeviceType.Computer))]
    [DataRow(2, 3, nameof(DeviceType.Phone))]
    [DataRow(4, 1, nameof(DeviceType.Headphones))]
    [DataRow(4, 5, nameof(DeviceType.Speaker))]
    [DataRow(5, 0x10, nameof(DeviceType.Keyboard))]
    [DataRow(5, 0x20, nameof(DeviceType.Mouse))]
    [DataRow(5, 0x30, nameof(DeviceType.Keyboard))]
    [DataRow(5, 0x02, nameof(DeviceType.GameController))]
    [DataRow(5, 0x25, nameof(DeviceType.Pen))]
    [DataRow(7, 1, nameof(DeviceType.Watch))]
    [DataRow(8, 1, nameof(DeviceType.Unknown))]
    [DataRow(null, null, nameof(DeviceType.Unknown))]
    public void RecognizesDeviceClass(int? major, int? minor, string expected) =>
        Assert.AreEqual(expected, DeviceTypes.FromClass(major, minor).ToString());

    [TestMethod]
    [DataRow(0x0F, 1, nameof(DeviceType.Keyboard))]
    [DataRow(0x0F, 2, nameof(DeviceType.Mouse))]
    [DataRow(0x0F, 4, nameof(DeviceType.GameController))]
    [DataRow(0x03, 0, nameof(DeviceType.Watch))]
    [DataRow(0x25, 1, nameof(DeviceType.Headphones))]
    [DataRow(0x0F, 0, nameof(DeviceType.Unknown))]
    [DataRow(null, null, nameof(DeviceType.Unknown))]
    public void RecognizesAppearance(int? category, int? subcategory, string expected) =>
        Assert.AreEqual(expected, DeviceTypes.FromAppearance(category, subcategory).ToString());

    [TestMethod]
    public void FallsBackToCategoryNames()
    {
        Assert.AreEqual(DeviceType.Headphones, DeviceTypes.FromCategories(["Other", "Communication.Headset.Bluetooth"]));
        Assert.AreEqual(DeviceType.Unknown, DeviceTypes.FromCategories(["Other"]));
    }
}
