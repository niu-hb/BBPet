using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BBPet;

// Shows one device with its recent history.
internal sealed class BatteryDetailPanel : Decorator
{
    private const double PanelWidth = 312;
    private const double NameSize = 13;
    private const double CaptionSize = 11;
    private const double GlyphSize = 14;
    private const double TypeIconSize = 18;
    private const string RefreshGlyph = "";
    private static readonly Duration SpinDuration = TimeSpan.FromMilliseconds(700);
    private readonly Plate card = CreatePlate("DeviceFill", "CardEdge", "ControlCut");
    private readonly BatteryHistory history;
    private readonly RotateTransform spin = new();
    private readonly TextBlock typeIcon = Glyph("", TypeIconSize);

    public BatteryDetailPanel(ResourceDictionary styles, BatteryHistory history, Action refresh)
    {
        this.history = history;
        Focusable = true;
        FocusVisualStyle = null;
        Width = PanelWidth;
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI, Microsoft YaHei UI"));

        var layout = new DockPanel();
        var header = BuildHeader(styles, refresh);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        card.CornerRadius = new CornerRadius(8);
        card.Padding = new Thickness(9, 7, 10, 7);
        layout.Children.Add(card);
        var plate = CreatePlate("PanelFill", "PanelEdge", "PanelCut");
        plate.Padding = new Thickness(12);
        plate.CornerRadius = new CornerRadius(10);
        plate.Rivets = true;
        plate.Child = layout;
        Child = plate;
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

        var heading = Label("电量", 14, "HeadingText");
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        typeIcon.Margin = new Thickness(8, 0, 0, 0);
        typeIcon.HorizontalAlignment = HorizontalAlignment.Left;
        typeIcon.VerticalAlignment = VerticalAlignment.Center;
        typeIcon.SetResourceReference(TextBlock.ForegroundProperty, "HeadingText");
        header.Children.Add(typeIcon);
        return header;
    }

    public void Update(BatteryDevice device, int lowLevel)
    {
        typeIcon.Text = DeviceIcon.Glyph(device.Type);
        typeIcon.ToolTip = DeviceIcon.Label(device.Type);
        AutomationProperties.SetName(typeIcon, DeviceIcon.Label(device.Type));

        // The card already spells out everything in the orb's tooltip.
        var orb = new BatteryOrb(device, lowLevel, showDetails: false)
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
        var chart = new BatteryHistoryChart(history.Runs(device.Id)) { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(chart, Dock.Bottom);
        content.Children.Add(chart);
        content.Children.Add(orb);
        content.Children.Add(details);
        card.Child = content;
    }

    private static Plate CreatePlate(string fill, string edge, string cut)
    {
        var plate = new Plate { BorderThickness = new Thickness(1) };
        plate.SetResourceReference(Border.BackgroundProperty, fill);
        plate.SetResourceReference(Border.BorderBrushProperty, edge);
        plate.SetResourceReference(Plate.CutProperty, cut);
        return plate;
    }

    private static TextBlock Glyph(string glyph, double size) => new() { Text = glyph, FontFamily = DeviceIcon.Font, FontSize = size };

    private static TextBlock Label(string text, double size, string color)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }
}
