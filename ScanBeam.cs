using System.Windows;
using System.Windows.Media;

namespace BBPet;

// The V-shaped line of light that rebuilds the pet, with sparks flying off it.
internal sealed class ScanBeam : FrameworkElement
{
    private const int SparkCount = 18;
    private const double SparkSize = 1.6;
    private const double SparkReach = 26;
    private const double SparkCycles = 3;
    private const double GoldenRatio = 0.618034;
    private static readonly Color Cyan = Color.FromRgb(56, 200, 255);
    // Wide and faint to narrow and bright. This looks like a blur without the cost of one.
    private static readonly Pen[] Strokes =
    [
        Stroke(Cyan, 0.14, 16), Stroke(Cyan, 0.24, 10), Stroke(Cyan, 0.5, 5.5), Stroke(Colors.White, 1, 2.2)
    ];
    private static readonly Brush Spark = SparkBrush();
    private Point left;
    private Point tip;
    private Point right;
    private double progress;
    private double trail;

    public ScanBeam() => IsHitTestVisible = false;

    // Trail points away from the direction of movement: 1 is down and -1 is up.
    public void Show(Point left, Point tip, Point right, double progress, double trail)
    {
        (this.left, this.tip, this.right, this.progress, this.trail) = (left, tip, right, progress, trail);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(left, false, false);
            context.LineTo(tip, true, true);
            context.LineTo(right, true, true);
        }
        line.Freeze();
        foreach (var stroke in Strokes)
            dc.DrawGeometry(null, stroke, line);

        for (int i = 0; i < SparkCount; i++)
        {
            double along = i * GoldenRatio % 1;
            double life = (progress * SparkCycles + i / (double)SparkCount) % 1;
            double x = left.X + along * (right.X - left.X);
            double y = left.Y + (1 - Math.Abs(2 * along - 1)) * (tip.Y - left.Y) + trail * life * SparkReach;
            dc.PushOpacity(1 - life);
            dc.DrawEllipse(Spark, null, new Point(x, y), SparkSize, SparkSize);
            dc.Pop();
        }
    }

    private static Pen Stroke(Color color, double opacity, double width)
    {
        var pen = new Pen(new SolidColorBrush(color) { Opacity = opacity }, width)
        {
            LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
        };
        pen.Freeze();
        return pen;
    }

    private static Brush SparkBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(196, 242, 255));
        brush.Freeze();
        return brush;
    }
}
