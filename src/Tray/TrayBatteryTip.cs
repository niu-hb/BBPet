namespace BBPet;

internal static class TrayBatteryTip
{
    public const string Title = "蓝电兽 BBPet";
    // Windows limits the whole tooltip to 127 characters.
    private const int DeviceLimit = 3;
    private const int NameLimit = 20;

    public static string Build(IReadOnlyList<BatteryDevice> devices, BluetoothState state, VisibilitySettings visibility,
        bool quiet)
    {
        string title = quiet ? $"{Title} · 免打扰" : Title;
        var connected = devices.Where(x => x.Connected && x.Battery.HasValue && x.ShouldShow(visibility))
            .OrderBy(x => x.Battery).ToArray();
        if (connected.Length == 0)
            return $"{title}\n{EmptyText(state)}";

        var lines = connected.Take(DeviceLimit)
            .Select(x => $"{Shorten(x.Name)} {x.Level}{(x.IsCached ? "（上次）" : "")}").Prepend(title);
        if (connected.Length > DeviceLimit)
            lines = lines.Append($"另有 {connected.Length - DeviceLimit} 台设备");
        return string.Join('\n', lines);
    }

    private static string EmptyText(BluetoothState state) => state switch
    {
        BluetoothState.Ready => "已连接的设备暂无电量",
        BluetoothState.Checking => "正在检查蓝牙设备…",
        BluetoothState.NoAdapter => "没有可用的蓝牙适配器",
        BluetoothState.RadioOff => "蓝牙已关闭",
        _ => "暂时无法读取蓝牙状态"
    };

    private static string Shorten(string name)
    {
        if (name.Length <= NameLimit)
            return name;
        int length = NameLimit - 1;
        // Do not leave half of a surrogate pair, such as an emoji in an alias.
        if (char.IsHighSurrogate(name[length - 1]))
            length--;
        return name[..length] + "…";
    }
}
