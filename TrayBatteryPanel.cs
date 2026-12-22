using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BBPet;

internal sealed class TrayBatteryPanel : Decorator
{
    private const double PanelWidth = 312;
    private const double ListHeight = 330;
    private const double RowSpacing = 6;
    private const double NameSize = 13;
    private const double CaptionSize = 11;
    private const double GlyphSize = 14;
    private const double EmptyGlyphSize = 28;
    private const double ChevronSize = 10;
    private const string ExpandGlyph = "\uE70D";
    private const string CollapseGlyph = "\uE70E";
    private const string RefreshGlyph = "";
    private const string BluetoothGlyph = "";
    private static readonly Duration SpinDuration = TimeSpan.FromMilliseconds(700);
    private static readonly FontFamily Glyphs = new("Segoe MDL2 Assets");
    private readonly StackPanel rows = new();
    private readonly ResourceDictionary styles;
    private readonly BatteryHistory history;
    private Action rebuild = () => { };
    private string? expanded;
    private readonly TextBlock summary = Label("", CaptionSize, "MutedText");
    private readonly RotateTransform spin = new();

    public TrayBatteryPanel(ResourceDictionary styles, BatteryHistory history, Action refresh)
    {
        this.styles = styles;
        this.history = history;
        Focusable = true;
        FocusVisualStyle = null;
        Width = PanelWidth;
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
        var plate = CreatePlate("PanelFill", "PanelEdge", "PanelCut");
        plate.Padding = new Thickness(12);
        plate.CornerRadius = new CornerRadius(10);
        plate.Rivets = true;
        plate.Child = layout;
        Child = plate;
    }

    public void Update(IReadOnlyList<BatteryDevice> devices, BluetoothState state, VisibilitySettings visibility, int lowLevel)
    {
        rebuild = () => Update(devices, state, visibility, lowLevel);
        string? focused = (Keyboard.FocusedElement as Button)?.Tag as string;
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
            rows.Children.Add(DeviceRow(device, lowLevel, focused, isLast: device == visible[^1]));
    }

    private void ToggleHistory(string id)
    {
        expanded = expanded == id ? null : id;
        rebuild();
        if (rows.Children.OfType<FrameworkElement>().FirstOrDefault(x => (string?)x.Tag == expanded) is { } row)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => row.BringIntoView());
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

        var heading = Label("蓝牙电量", 14, "HeadingText");
        heading.FontWeight = FontWeights.SemiBold;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(heading);
        titles.Children.Add(summary);
        header.Children.Add(titles);
        return header;
    }

    private Plate DeviceRow(BatteryDevice device, int lowLevel, string? focused, bool isLast)
    {
        // The row already spells out everything in the orb's tooltip.
        var orb = new BatteryOrb(device, lowLevel)
        {
            ToolTip = null, IsHitTestVisible = false, Margin = new Thickness(0, 0, 10, 0)
        };
        DockPanel.SetDock(orb, Dock.Left);

        var name = Label(device.Name, NameSize, device.Connected ? "BodyText" : "MutedText");
        name.FontWeight = FontWeights.SemiBold;
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.ToolTip = device.Name;

        var status = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        status.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6, Height = 6, Fill = Theme.Brush(device.Connected ? "DeviceOnline" : "DeviceOffline"),
            Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center
        });
        status.Children.Add(Label(
            $"{(device.Connected ? "已连接" : "未连接")} · {device.ReadingDetails(DateTimeOffset.Now)}", CaptionSize, "MutedText"));

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(name);
        details.Children.Add(status);
        if (device.ForecastLabel is { } forecast)
            details.Children.Add(Label(forecast, CaptionSize, "MutedText"));
        var content = new DockPanel();
        bool open = expanded == device.Id;
        if (open)
        {
            var chart = new BatteryHistoryChart(history.Runs(device.Id)) { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(chart, Dock.Bottom);
            content.Children.Add(chart);
        }
        content.Children.Add(orb);
        content.Children.Add(HistoryButton(device, open, focused == device.Id));
        content.Children.Add(details);
        var row = CreatePlate("DeviceFill", "CardEdge", "ControlCut");
        row.CornerRadius = new CornerRadius(8);
        row.Padding = new Thickness(9, 7, 10, 7);
        row.Margin = new Thickness(0, 0, 0, isLast ? 0 : RowSpacing);
        row.Child = content;
        row.Tag = device.Id;
        row.Cursor = Cursors.Hand;
        row.MouseLeftButtonUp += (_, _) => ToggleHistory(device.Id);
        return row;
    }

    // Clicking anywhere on the row does the same. The button makes it visible and reachable by keyboard.
    private Button HistoryButton(BatteryDevice device, bool open, bool focus)
    {
        var button = new Button
        {
            Content = Glyph(open ? CollapseGlyph : ExpandGlyph, ChevronSize), Tag = device.Id,
            Style = (Style)styles["PanelIconButton"], VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, $"{(open ? "收起" : "查看")} {device.Name} 的电量历史");
        button.Click += (_, _) => ToggleHistory(device.Id);
        // Every reading rebuilds the rows, which must not take the keyboard focus away.
        if (focus)
            button.Loaded += (_, _) => button.Focus();
        DockPanel.SetDock(button, Dock.Right);
        return button;
    }

    private static Plate CreatePlate(string fill, string edge, string cut)
    {
        var plate = new Plate { BorderThickness = new Thickness(1) };
        plate.SetResourceReference(Border.BackgroundProperty, fill);
        plate.SetResourceReference(Border.BorderBrushProperty, edge);
        plate.SetResourceReference(Plate.CutProperty, cut);
        return plate;
    }

    private static StackPanel EmptyState(string message)
    {
        var icon = Glyph(BluetoothGlyph, EmptyGlyphSize);
        icon.Foreground = Theme.Brush("DeviceOffline");
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var text = Label(message, NameSize, "MutedText");
        text.TextAlignment = TextAlignment.Center;
        text.Margin = new Thickness(0, 10, 0, 0);
        var empty = new StackPanel { Margin = new Thickness(0, 18, 0, 24) };
        empty.Children.Add(icon);
        empty.Children.Add(text);
        return empty;
    }

    private static TextBlock Glyph(string glyph, double size) => new() { Text = glyph, FontFamily = Glyphs, FontSize = size };

    private static TextBlock Label(string text, double size, string color)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }
}
