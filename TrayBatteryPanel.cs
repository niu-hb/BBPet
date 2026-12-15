using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BBPet;

internal sealed class TrayBatteryPanel : Border
{
    private const double PanelWidth = 300;
    private const double ListHeight = 260;
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(121, 216, 243));
    private static readonly Brush Body = new SolidColorBrush(Color.FromRgb(219, 234, 250));
    private readonly StackPanel rows = new();
    private readonly ScrollViewer list;

    public TrayBatteryPanel(Action refresh)
    {
        Focusable = true;
        Width = PanelWidth;
        Padding = new Thickness(12);
        CornerRadius = new CornerRadius(6);
        Background = new SolidColorBrush(Color.FromRgb(16, 28, 48));
        BorderBrush = new SolidColorBrush(Color.FromRgb(63, 119, 149));
        BorderThickness = new Thickness(1);

        var layout = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(header, Dock.Top);
        var button = new Button { Content = "刷新", Padding = new Thickness(8, 2, 8, 2) };
        button.Click += (_, _) => refresh();
        DockPanel.SetDock(button, Dock.Right);
        header.Children.Add(button);
        var heading = Label("蓝牙电量", Accent);
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        layout.Children.Add(header);
        list = new ScrollViewer { Content = rows, MaxHeight = ListHeight };
        layout.Children.Add(list);
        Child = layout;
    }

    public void Update(IReadOnlyList<BatteryDevice> devices, BluetoothState state, VisibilitySettings visibility)
    {
        var visible = devices.Where(x => BatteryDevice.ShouldShow(x, visibility.ConnectionScope, visibility.UnknownHandling)).ToArray();
        rows.Children.Clear();
        if (visible.Length == 0)
        {
            rows.Children.Add(Label(state switch
            {
                BluetoothState.Checking => "正在检查蓝牙设备…",
                BluetoothState.NoAdapter => "没有可用的蓝牙适配器",
                BluetoothState.RadioOff => "蓝牙已关闭",
                BluetoothState.Unavailable => "暂时无法读取蓝牙状态",
                _ => devices.Count == 0 ? "没有已配对的蓝牙设备" : "没有符合显示规则的设备"
            }, Body));
            return;
        }

        foreach (var device in visible)
        {
            var row = Label(BatteryOrb.DetailText(device), Body);
            row.Margin = new Thickness(0, 0, 8, 8);
            rows.Children.Add(row);
        }
    }

    private static TextBlock Label(string text, Brush foreground) =>
        new() { Text = text, Foreground = foreground, TextWrapping = TextWrapping.Wrap };
}
