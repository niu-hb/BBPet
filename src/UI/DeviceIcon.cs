using System.Windows.Media;

namespace BBPet;

// Icons for device types, from the icon font that comes with Windows.
internal static class DeviceIcon
{
    public static readonly FontFamily Font = new("Segoe MDL2 Assets");

    public static string Glyph(DeviceType type) => type switch
    {
        DeviceType.Mouse => "\uE962",
        DeviceType.Keyboard => "\uE765",
        DeviceType.Headphones => "\uE7F6",
        DeviceType.Speaker => "\uE7F5",
        DeviceType.GameController => "\uE7FC",
        DeviceType.Pen => "\uE76D",
        DeviceType.Phone => "\uE8EA",
        DeviceType.Computer => "\uE7F8",
        DeviceType.Watch => "\uE916",
        _ => "\uE702"
    };

    public static string Label(DeviceType type) => type switch
    {
        DeviceType.Mouse => "鼠标",
        DeviceType.Keyboard => "键盘",
        DeviceType.Headphones => "耳机",
        DeviceType.Speaker => "音箱",
        DeviceType.GameController => "游戏手柄",
        DeviceType.Pen => "手写笔",
        DeviceType.Phone => "手机",
        DeviceType.Computer => "电脑",
        DeviceType.Watch => "手表",
        _ => "蓝牙设备"
    };
}
