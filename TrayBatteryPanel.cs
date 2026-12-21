using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BBPet;

internal sealed class TrayBatteryPanel : Border
{
    private const double PanelWidth = 312;
    private const double ListHeight = 330;
    private const double RowSpacing = 6;
    private const double NameSize = 13;
    private const double CaptionSize = 11;
    private const double GlyphSize = 14;
    private const double EmptyGlyphSize = 28;
    private const string RefreshGlyph = "";
    private const string BluetoothGlyph = "";
    private static readonly Duration SpinDuration = TimeSpan.FromMilliseconds(700);
    private static readonly FontFamily Glyphs = new("Segoe MDL2 Assets");
    private static readonly Brush Accent = Solid("#8EEBFF");
    private static readonly Brush Body = Solid("#DBEAFB");
    private static readonly Brush Muted = Solid("#9CB1CA");
    private static readonly Brush CardFill = Solid("#B3172941");
    private static readonly Brush CardEdge = Solid("#273B57");
    private static readonly Brush Online = Solid("#5DECC2");
    private static readonly Brush Offline = Solid("#778395");
    private readonly StackPanel rows = new();
    private readonly TextBlock summary = Label("", CaptionSize, Muted);
    private readonly RotateTransform spin = new();

    public TrayBatteryPanel(ResourceDictionary styles, Action refresh)
    {
        Focusable = true;
        FocusVisualStyle = null;
        Width = PanelWidth;
        Padding = new Thickness(12);
        CornerRadius = new CornerRadius(10);
        Background = Gradient("#13233C", "#0B1222");
        BorderBrush = Gradient("#4C9DBD", "#3A3F78");
        BorderThickness = new Thickness(1);
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI, Microsoft YaHei UI"));

        var layout = new DockPanel();
        var header = BuildHeader(styles, refresh);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        var list = new ScrollViewer
        {
            Content = rows, MaxHeight = ListHeight, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        list.Resources.Add(typeof(ScrollBar), styles["PanelScrollBar"]);
        layout.Children.Add(list);
        Child = layout;
    }

    public void Update(IReadOnlyList<BatteryDevice> devices, BluetoothState state, VisibilitySettings visibility, int lowLevel)
    {
        var visible = devices.Where(x => BatteryDevice.ShouldShow(x, visibility.ConnectionScope, visibility.UnknownHandling)).ToArray();
        summary.Text = $"{visible.Length} 台设备 · {visible.Count(x => x.Connected)} 台已连接";
        summary.Visibility = visible.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        rows.Children.Clear();
        if (visible.Length == 0)
        {
            rows.Children.Add(EmptyState(state switch
            {
                BluetoothState.Checking => "正在检查蓝牙设备…",
                BluetoothState.NoAdapter => "没有可用的蓝牙适配器",
                BluetoothState.RadioOff => "蓝牙已关闭",
                BluetoothState.Unavailable => "暂时无法读取蓝牙状态",
                _ => devices.Count == 0 ? "没有已配对的蓝牙设备" : "没有符合显示规则的设备"
            }));
            return;
        }

        foreach (var device in visible)
            rows.Children.Add(DeviceRow(device, lowLevel, isLast: device == visible[^1]));
    }

    private DockPanel BuildHeader(ResourceDictionary styles, Action refresh)
    {
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 10) };
        var icon = Glyph(RefreshGlyph, GlyphSize);
        icon.RenderTransform = spin;
        icon.RenderTransformOrigin = new Point(0.5, 0.5);
        var button = new Button { Content = icon, Style = (Style)styles["PanelIconButton"], ToolTip = "刷新" };
        AutomationProperties.SetName(button, "刷新");
        button.Click += (_, _) =>
        {
            if (SystemParameters.ClientAreaAnimation)
                spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, SpinDuration)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
            refresh();
        };
        DockPanel.SetDock(button, Dock.Right);
        header.Children.Add(button);

        var heading = Label("蓝牙电量", 14, Accent);
        heading.FontWeight = FontWeights.SemiBold;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(heading);
        titles.Children.Add(summary);
        header.Children.Add(titles);
        return header;
    }

    private static Border DeviceRow(BatteryDevice device, int lowLevel, bool isLast)
    {
        // The row already spells out everything in the orb's tooltip.
        var orb = new BatteryOrb(device, lowLevel)
        {
            ToolTip = null, IsHitTestVisible = false, Margin = new Thickness(0, 0, 10, 0)
        };
        DockPanel.SetDock(orb, Dock.Left);

        var name = Label(device.Name, NameSize, device.Connected ? Body : Muted);
        name.FontWeight = FontWeights.SemiBold;
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = device.Name;

        var status = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        status.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6, Height = 6, Fill = device.Connected ? Online : Offline,
            Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center
        });
        status.Children.Add(Label(
            $"{(device.Connected ? "已连接" : "未连接")} · {device.ReadingDetails(DateTimeOffset.Now)}", CaptionSize, Muted));

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(name);
        details.Children.Add(status);
        if (device.ForecastLabel is { } forecast)
            details.Children.Add(Label(forecast, CaptionSize, Muted));
        var content = new DockPanel();
        content.Children.Add(orb);
        content.Children.Add(details);
        return new Border
        {
            Background = CardFill, BorderBrush = CardEdge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, isLast ? 0 : RowSpacing), Child = content
        };
    }

    private static StackPanel EmptyState(string message)
    {
        var icon = Glyph(BluetoothGlyph, EmptyGlyphSize);
        icon.Foreground = Offline;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var text = Label(message, NameSize, Muted);
        text.TextAlignment = TextAlignment.Center;
        text.Margin = new Thickness(0, 10, 0, 0);
        var empty = new StackPanel { Margin = new Thickness(0, 18, 0, 24) };
        empty.Children.Add(icon);
        empty.Children.Add(text);
        return empty;
    }

    private static TextBlock Glyph(string glyph, double size) => new() { Text = glyph, FontFamily = Glyphs, FontSize = size };

    private static TextBlock Label(string text, double size, Brush foreground) =>
        new() { Text = text, FontSize = size, Foreground = foreground, TextWrapping = TextWrapping.Wrap };

    private static Brush Solid(string color)
    {
        var brush = new SolidColorBrush(Parse(color));
        brush.Freeze();
        return brush;
    }

    private static Brush Gradient(string from, string to)
    {
        var brush = new LinearGradientBrush(Parse(from), Parse(to), new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
}
