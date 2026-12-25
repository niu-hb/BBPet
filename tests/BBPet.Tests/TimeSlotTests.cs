namespace BBPet.Tests;

[TestClass]
public class TimeSlotTests
{
    [TestMethod]
    [DataRow("22:00-08:00")]
    [DataRow("9:00-12:00，13:00至18:00")]
    [DataRow("20：00～24:00")]
    public void AcceptsSlots(string text) => Assert.IsNotNull(PetScheduleSettings.ParseSlots(text));

    [TestMethod]
    [DataRow("")]
    [DataRow("22:00")]
    [DataRow("25:00-08:00")]
    [DataRow("08:00-08:00")]
    [DataRow("24:00-08:00")]
    [DataRow("09:00-10:00,abc")]
    public void RejectsInvalidSlots(string text) => Assert.IsNull(PetScheduleSettings.ParseSlots(text));

    [TestMethod]
    [DataRow("22:00-08:00", 22, 0, true)]
    [DataRow("22:00-08:00", 0, 0, true)]
    [DataRow("22:00-08:00", 7, 59, true)]
    [DataRow("22:00-08:00", 8, 0, false)]
    [DataRow("22:00-08:00", 21, 59, false)]
    [DataRow("12:00-13:00,22:00-24:00", 12, 30, true)]
    [DataRow("12:00-13:00,22:00-24:00", 23, 59, true)]
    [DataRow("12:00-13:00,22:00-24:00", 0, 0, false)]
    public void QuietPeriodCoversTheSlots(string slots, int hour, int minute, bool expected)
    {
        var now = new DateTime(2026, 1, 1, hour, minute, 0);
        Assert.AreEqual(expected, new QuietSettings(Scheduled: true, Slots: slots).InPeriod(now));
        Assert.IsFalse(new QuietSettings(Scheduled: false, Slots: slots).InPeriod(now));
    }

    [TestMethod]
    public void QuietSlotsAreCheckedOnlyWhenScheduled()
    {
        Assert.IsTrue(new QuietSettings(Slots: "abc").IsValid());
        Assert.IsFalse(new QuietSettings(Scheduled: true, Slots: "abc").IsValid());
    }

    [TestMethod]
    public void ScheduleFallsBackToTheDefaultPet()
    {
        var schedule = new PetScheduleSettings
        {
            DefaultPet = "mecha",
            Entries = [new("fox", true, "9:00-12:00"), new("tiger", false, "0:00-24:00")]
        };
        Assert.AreEqual("fox", schedule.Resolve(new(2026, 1, 1, 9, 0, 0)));
        Assert.AreEqual("mecha", schedule.Resolve(new(2026, 1, 1, 12, 0, 0)));
    }
}
