using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BBPet;

// The level of one device as a ring, or the number of devices that have no orb of their own.
internal sealed class BatteryOrb : FrameworkElement
{
    public const double Diameter = 52;
    private const double RingRadius = 22;
    private const double RingThickness = 2.6;
    private const int HighLevel = 60;
    private const double MinimumArcOpacity = 0.65;
    private static readonly Point Center = new(Diameter / 2, Diameter / 2);
    private static Typeface captionTypeface = new(SystemFonts.MessageFontFamily, FontStyles.Normal,
        FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface FallbackTypeface = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal,
        FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface IconTypeface = new(DeviceIcon.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Geometry ScaleTicks = CreateScaleTicks();
    private readonly Brush background = Theme.Brush("OrbFill");
    private readonly Brush track = Theme.Brush("OrbTrack");
    private readonly int? level;
    private readonly Brush color;
    private readonly string label;
    private readonly string? icon;
    private readonly bool critical;
    // Changing the opacity of these brushes animates the orb without drawing its text and shapes again.
    private readonly Brush? glow;
    private readonly Brush arc;
    private readonly string? readingLabel;
    private BatteryDevice? device;

    // Without details it shows the number alone, for places that spell out the rest.
    public BatteryOrb(BatteryDevice device, int lowLevel, bool showDetails = true)
    {
        this.device = device;
        level = device.Battery;
        color = Theme.Brush(level is null ? "OrbUnknown" : !device.Connected || device.IsCached ? "OrbDim" :
            level < lowLevel ? "OrbLow" : level > HighLevel ? "OrbHigh" : "OrbMedium");
        label = level is int value ? value.ToString(CultureInfo.InvariantCulture) : "?";
        icon = showDetails ? DeviceIcon.Glyph(device.Type) : null;
        critical = level < lowLevel;
        arc = color;
        if (critical)
        {
            arc = color.Clone();
            arc.Opacity = MinimumArcOpacity;
        }
        if (device.Connected && !device.IsCached && (critical || level > HighLevel))
        {
            glow = color.Clone();
            Tick(0);
        }
        readingLabel = !device.Connected ? "未连接" : device.IsCached ? "上次" : null;
        var details = new ToolTip { Content = DetailText(device) };
        ToolTip = details;
        ToolTipOpening += (_, _) => details.Content = DetailText(this.device!);
        Width = Height = Diameter;
        SetAutomationName($"{device.Name} · {device.Status}");
    }

    internal void UpdateReading(BatteryDevice reading) => device = reading;

    internal static string DetailText(BatteryDevice device) =>
        $"{device.Name} · {(device.Battery is null ? (device.Connected ? "已连接" : "未连接") : device.Status)}\n" +
        device.ReadingDetails(DateTimeOffset.Now) + (device.ForecastLabel is { } forecast ? $"\n{forecast}" : "");

    public BatteryOrb(int overflow)
    {
        color = arc = Theme.Brush("OrbMore");
        label = $"+{overflow}";
        string caption = $"另有 {overflow} 台设备";
        ToolTip = caption;
        Width = Height = Diameter;
        Cursor = System.Windows.Input.Cursors.Hand;
        SetAutomationName(caption);
    }

    public bool Animated => glow is not null;

    public void Tick(double seconds)
    {
        if (glow is null)
            return;
        double pulse = (1 + Math.Sin(seconds * (critical ? 8 : 3))) / 2;
        glow.Opacity = 0.12 + pulse * 0.26;
        if (critical)
            arc.Opacity = MinimumArcOpacity + (1 - MinimumArcOpacity) * pulse;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (glow is not null)
            dc.DrawEllipse(glow, null, Center, Diameter / 2, Diameter / 2);
        dc.DrawEllipse(background, new Pen(track, 2), Center, RingRadius, RingRadius);
        dc.DrawGeometry(null, new Pen(track, 1), ScaleTicks);
        if (level is >= 100)
            dc.DrawEllipse(null, new Pen(color, RingThickness), Center, RingRadius, RingRadius);
        else if (level is > 0)
            DrawArc(dc, level.Value);

        if (icon is null)
        {
            DrawCaption(dc, label, device is null ? 14 : 18, Center.Y);
            return;
        }
        if (readingLabel is null)
        {
            DrawText(dc, IconTypeface, icon, 18, Center.Y - 7);
            DrawCaption(dc, label, 14, Center.Y + 10);
            return;
        }
        // A third line needs a little room from the other two.
        DrawText(dc, IconTypeface, icon, 15, Center.Y - 10);
        DrawCaption(dc, label, 12, Center.Y + 4);
        DrawCaption(dc, readingLabel, 7, Center.Y + 13);
    }

    private static Geometry CreateScaleTicks()
    {
        const int TickCount = 8;
        const double TickInnerRadius = RingRadius - 4;
        const double TickOuterRadius = RingRadius - 2;
        var ticks = new StreamGeometry();
        using (var context = ticks.Open())
        {
            for (int index = 0; index < TickCount; index++)
            {
                double angle = index * 2 * Math.PI / TickCount;
                var radial = new Vector(Math.Sin(angle), -Math.Cos(angle));
                context.BeginFigure(Center + radial * TickInnerRadius, false, false);
                context.LineTo(Center + radial * TickOuterRadius, true, false);
            }
        }
        ticks.Freeze();
        return ticks;
    }

    private void DrawCaption(DrawingContext dc, string text, double size, double centerY)
    {
        try
        {
            DrawText(dc, captionTypeface, text, size, centerY);
        }
        catch (FileNotFoundException error) when (!ReferenceEquals(captionTypeface, FallbackTypeface))
        {
            ConfigurationStore.Log("电量球字体文件不可用，改用备用字体", error);
            captionTypeface = FallbackTypeface;
            DrawText(dc, captionTypeface, text, size, centerY);
        }
    }

    private void DrawText(DrawingContext dc, Typeface typeface, string text, double size, double centerY)
    {
        var caption = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(caption, new Point(Center.X - caption.Width / 2, centerY - caption.Height / 2));
    }

    private void DrawArc(DrawingContext dc, int percent)
    {
        double angle = 2 * Math.PI * percent / 100;
        var end = new Point(Center.X + Math.Sin(angle) * RingRadius,
            Center.Y - Math.Cos(angle) * RingRadius);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(Center.X, Center.Y - RingRadius), false, false);
            context.ArcTo(end, new Size(RingRadius, RingRadius), 0, percent > 50,
                SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        var pen = new Pen(arc, RingThickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, geometry);
    }

    private void SetAutomationName(string name) =>
        System.Windows.Automation.AutomationProperties.SetName(this, name);
}
