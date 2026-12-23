using Windows.Devices.Enumeration;

namespace BBPet;

internal enum DeviceType { Unknown, Mouse, Keyboard, Headphones, Speaker, GameController, Pen, Phone, Computer, Watch }

// Recognizes what a device is from the class or appearance it reports over Bluetooth.
internal static class DeviceTypes
{
    private const string CategoryProperty = "System.Devices.Aep.Category";
    private const string ClassMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string ClassMinorProperty = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string AppearanceCategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string AppearanceSubcategoryProperty = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";
    public static readonly string[] Properties =
    [
        CategoryProperty, ClassMajorProperty, ClassMinorProperty, AppearanceCategoryProperty, AppearanceSubcategoryProperty
    ];

    // Used when a device reports no class or an unspecific one.
    private static readonly (string Text, DeviceType Type)[] CategoryNames =
    [
        ("Input.Mouse", DeviceType.Mouse), ("Input.Keyboard", DeviceType.Keyboard), ("Headset", DeviceType.Headphones),
        ("Headphone", DeviceType.Headphones), ("Speaker", DeviceType.Speaker), ("Gam", DeviceType.GameController),
        ("Phone", DeviceType.Phone), ("Computer", DeviceType.Computer), ("Watch", DeviceType.Watch)
    ];

    public static DeviceType Identify(DeviceInformation info)
    {
        var type = FromAppearance(Read(AppearanceCategoryProperty), Read(AppearanceSubcategoryProperty));
        if (type == DeviceType.Unknown)
            type = FromClass(Read(ClassMajorProperty), Read(ClassMinorProperty));
        if (type == DeviceType.Unknown && info.Properties.GetValueOrDefault(CategoryProperty) is string[] categories)
            type = FromCategories(categories);
        return type;

        int? Read(string property) => info.Properties.GetValueOrDefault(property) is ushort value ? value : null;
    }

    // Numbers from the Bluetooth SIG list of appearance values.
    internal static DeviceType FromAppearance(int? category, int? subcategory) => (category, subcategory) switch
    {
        (0x01, _) => DeviceType.Phone,
        (0x02, _) => DeviceType.Computer,
        (0x03, _) => DeviceType.Watch,
        (0x0F, 1) => DeviceType.Keyboard,
        (0x0F, 2) => DeviceType.Mouse,
        (0x0F, 3 or 4) => DeviceType.GameController,
        (0x0F, 5 or 7) => DeviceType.Pen,
        (0x21, _) => DeviceType.Speaker,
        (0x25, _) => DeviceType.Headphones,
        _ => DeviceType.Unknown
    };

    // Numbers from the Bluetooth SIG list of device classes. The upper two bits of a peripheral's
    // minor class mark keyboards and pointing devices, the lower four name other input devices.
    internal static DeviceType FromClass(int? major, int? minor) => (major, minor) switch
    {
        (1, _) => DeviceType.Computer,
        (2, _) => DeviceType.Phone,
        (4, 1 or 2 or 6) => DeviceType.Headphones,
        (4, 5 or 7 or 8 or 10) => DeviceType.Speaker,
        (5, int value) when (value & 0x0F) is 1 or 2 => DeviceType.GameController,
        (5, int value) when (value & 0x0F) is 5 or 7 => DeviceType.Pen,
        (5, int value) when (value & 0x10) != 0 => DeviceType.Keyboard,
        (5, int value) when (value & 0x20) != 0 => DeviceType.Mouse,
        (7, 1) => DeviceType.Watch,
        _ => DeviceType.Unknown
    };

    internal static DeviceType FromCategories(string[] categories) =>
        CategoryNames.FirstOrDefault(x => categories.Any(name => name.Contains(x.Text, StringComparison.OrdinalIgnoreCase))).Type;
}
