using System.Text.Json;

namespace BBPet.Tests;

[TestClass]
public class ConfigurationTests
{
    private static Configuration Read(string json)
    {
        var config = JsonSerializer.Deserialize<Configuration>(json, ConfigurationStore.Json)!;
        config.Validate();
        return config;
    }

    [TestMethod]
    public void OldFilesGetDefaultsForNewSettings()
    {
        var config = Read("""{"version":1,"currentPet":"fox","quiet":{"enabled":true},"devices":{"aliases":{"a":"鼠标"}}}""");
        Assert.AreEqual("fox", config.CurrentPet);
        Assert.IsTrue(config.Quiet.Enabled);
        Assert.IsTrue(config.Quiet.InFullscreen);
        Assert.AreEqual("鼠标", config.Devices.Aliases["a"]);
        Assert.IsEmpty(config.Devices.Types);
    }

    [TestMethod]
    public void SettingsSurviveSavingAndLoading()
    {
        var config = new Configuration { Quiet = new(true, true, "12:00-13:00", InFullscreen: false) };
        config.Devices.Types["a"] = DeviceType.Speaker;
        var loaded = Read(JsonSerializer.Serialize(config, ConfigurationStore.Json));
        Assert.AreEqual(config.Quiet, loaded.Quiet);
        Assert.AreEqual(DeviceType.Speaker, loaded.Devices.Types["a"]);
    }

    [TestMethod]
    [DataRow("""{"version":2}""")]
    [DataRow("""{"quiet":{"scheduled":true,"slots":"abc"}}""")]
    [DataRow("""{"fullBattery":{"level":10}}""")]
    [DataRow("""{"devices":{"types":{"a":"toaster"}}}""")]
    [DataRow("""{"devices":{"types":null}}""")]
    public void InvalidFilesAreRejected(string json) => Assert.Throws<JsonException>(() => Read(json));
}
