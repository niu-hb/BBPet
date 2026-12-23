namespace BBPet;

internal enum BluetoothState { Checking, Ready, NoAdapter, RadioOff, Unavailable }

internal sealed record BatteryDevice(string Id, string Name, bool Connected, int? Battery,
    DateTimeOffset? ReadAt = null, BatterySource? Source = null, bool IsCached = false,
    TimeSpan? Remaining = null, DeviceType Type = DeviceType.Unknown)
{
    private const int PreciseHours = 10;
    private const int MaximumHours = 72;
    private static readonly TimeSpan FreshReading = TimeSpan.FromMinutes(1);

    public bool ShouldShow(VisibilitySettings visibility)
    {
        if (visibility.ConnectionScope == ConnectionScope.ConnectedOnly && !Connected)
            return false;
        return Battery.HasValue || visibility.UnknownHandling == UnknownHandling.ShowAsUnknown ||
            (visibility.UnknownHandling == UnknownHandling.HideUnknownIfDisconnected && Connected);
    }

    // Marks the pet and the tray icon. A device that is not connected says nothing about its level now.
    public bool NeedsCharging(int lowLevel) => Connected && Battery < lowLevel;

    public string Level => Battery is int value ? $"{value}%" : "电量未知";
    public string FullText => Battery == FullBatterySettings.MaximumLevel ? $"{Name} 充满电啦" : $"{Name} 已充到 {Battery}%";
    public string Status => Connected ? Level : $"{Level} · 未连接";

    // Counted in connected time, because that is what the forecast is learned from.
    public string? ForecastLabel => Remaining is not { } left ? null : "预计还能用" + (
        left.TotalHours < 1 ? "不到 1 小时" :
        left.TotalHours < PreciseHours ? $"约 {Math.Round(left.TotalHours * 2) / 2:0.#} 小时" :
        left.TotalHours < MaximumHours ? $"约 {left.TotalHours:0} 小时" : $"约 {left.TotalDays:0} 天");

    public string ReadingDetails(DateTimeOffset now)
    {
        if (Battery is null)
            return "暂未读到电量";
        if (!IsCached && ReadAt is { } fresh && now - fresh < FreshReading)
            return "刚刚读取";
        if (ReadAt is not { } read)
            return "上次读数 · 读取时间未知";
        var age = now - read;
        string elapsed = age < FreshReading ? "不到 1 分钟前" :
            age.TotalHours < 1 ? $"{(int)age.TotalMinutes} 分钟前" :
            age.TotalDays < 1 ? $"{(int)age.TotalHours} 小时前" : $"{(int)age.TotalDays} 天前";
        return $"上次读数 · {elapsed}";
    }

    public string SourceLabel => Source switch
    {
        BatterySource.WindowsProperty => "Windows 设备属性",
        BatterySource.Gatt => "蓝牙 GATT 电池服务",
        _ => "未知"
    };
}
