using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace BBPet;

// Draws the recorded levels as steps: solid while watched, green while charging and dashed across gaps.
internal sealed class BatteryHistoryChart : FrameworkElement
{
    private const double PlotHeight = 78;
    private const double AxisWidth = 26;
    private const double LineHeight = 15;
    private const double TextSize = 10;
    private const double EdgeSpace = 6;
    private const double LineThickness = 1.6;
    private const double AreaOpacity = 0.14;
    private const int FullLevel = 100;
    private const int LevelStep = 50;
    private const int ShortSpanDays = 2;
    private const int ShortSpanTickHours = 6;
    private static readonly TimeSpan MinimumSpan = TimeSpan.FromDays(1);
    private static readonly Typeface TextTypeface = new("Segoe UI, Microsoft YaHei UI");
    private readonly IReadOnlyList<BatteryRun> runs;
    private readonly string summary;
    private readonly DateTimeOffset end = DateTimeOffset.Now;
    private readonly DateTimeOffset start;

    public BatteryHistoryChart(IReadOnlyList<BatteryRun> runs)
    {
        this.runs = runs;
        // A device with little history would otherwise be squeezed into the right edge.
        var span = runs.Count == 0 ? MinimumSpan : end - runs[0].From;
        start = end - (span < MinimumSpan ? MinimumSpan : span > BatteryHistory.Kept ? BatteryHistory.Kept : span);
        summary = Summarize(runs);
        Height = runs.Count == 0 ? LineHeight : PlotHeight + 2 * LineHeight + EdgeSpace;
        AutomationProperties.SetName(this, summary);
    }

    private static string Summarize(IReadOnlyList<BatteryRun> runs)
    {
        if (runs.Count == 0)
            return "还没有记录，读到电量后开始";
        var charges = BatteryHistory.Charges(runs);
        if (charges.Count == 0)
            return "还没有记录到充电";
        var last = charges[^1];
        return $"最近充电 {last.From.LocalDateTime:M/d HH:mm}–{last.To.LocalDateTime:M/d HH:mm}，{last.FromLevel}% → {last.ToLevel}%";
    }

    private double X(DateTimeOffset time) =>
        AxisWidth + Math.Clamp((time - start) / (end - start), 0, 1) * (ActualWidth - AxisWidth - EdgeSpace);

    private static double Y(int level) => EdgeSpace + (FullLevel - level) * PlotHeight / FullLevel;

    protected override void OnRender(DrawingContext dc)
    {
        Brush muted = Theme.Brush("MutedText");
        // A transparent surface keeps the whole chart clickable as part of its row.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (runs.Count == 0)
        {
            DrawText(dc, summary, muted, new Point(0, 0));
            return;
        }
        DrawGrid(dc, muted);
        DrawLevels(dc, muted);
        DrawText(dc, summary, muted, new Point(0, EdgeSpace + PlotHeight + LineHeight));
    }

    private void DrawGrid(DrawingContext dc, Brush muted)
    {
        var grid = new Pen(Theme.Brush("CardEdge"), 1);
        for (int level = 0; level <= FullLevel; level += LevelStep)
        {
            dc.DrawLine(grid, new Point(AxisWidth, Y(level)), new Point(ActualWidth - EdgeSpace, Y(level)));
            var label = Text(level.ToString(CultureInfo.InvariantCulture), muted);
            dc.DrawText(label, new Point(AxisWidth - label.Width - 4, Y(level) - label.Height / 2));
        }

        bool shortSpan = end - start <= TimeSpan.FromDays(ShortSpanDays);
        double nextFree = 0;
        for (var tick = start.LocalDateTime.Date; tick <= end.LocalDateTime;
            tick = shortSpan ? tick.AddHours(ShortSpanTickHours) : tick.AddDays(1))
        {
            if (tick < start.LocalDateTime)
                continue;
            double x = X(tick);
            dc.DrawLine(grid, new Point(x, Y(FullLevel)), new Point(x, Y(0)));
            var label = Text(tick.ToString(shortSpan && tick.Hour != 0 ? "HH:mm" : "M/d", CultureInfo.InvariantCulture), muted);
            double left = Math.Min(x - label.Width / 2, ActualWidth - label.Width);
            if (left < nextFree)
                continue;
            dc.DrawText(label, new Point(left, Y(0) + 1));
            nextFree = left + label.Width + 4;
        }
    }

    private void DrawLevels(DrawingContext dc, Brush muted)
    {
        Brush accent = Theme.Brush("HeadingText");
        Brush area = accent.Clone();
        area.Opacity = AreaOpacity;
        var draining = LinePen(accent);
        var charging = LinePen(Theme.Brush("DeviceOnline"));
        var gap = new Pen(muted, 1) { DashStyle = DashStyles.Dash };
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            var next = i + 1 < runs.Count ? runs[i + 1] : null;
            bool rises = next is not null && next.Level > run.Level;
            bool rose = i > 0 && runs[i - 1].Level < run.Level;
            var stop = next is { Joined: true } ? next.From : run.To;
            Point left = new(X(run.From), Y(run.Level));
            Point right = new(X(stop), Y(run.Level));
            dc.DrawRectangle(area, null, new Rect(left, new Point(right.X, Y(0))));
            dc.DrawLine(rises && rose ? charging : draining, left, right);
            if (next is not null)
                dc.DrawLine(!next.Joined ? gap : rises ? charging : draining, right, new Point(X(next.From), Y(next.Level)));
        }
    }

    private static Pen LinePen(Brush brush) =>
        new(brush, LineThickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    private void DrawText(DrawingContext dc, string text, Brush brush, Point position) => dc.DrawText(Text(text, brush), position);

    private FormattedText Text(string text, Brush brush) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        TextTypeface, TextSize, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
