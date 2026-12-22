using System.Windows;
using System.Windows.Media;

namespace BBPet;

// One half of a black hole. The pet is drawn between the back and the front half, so that it falls through the disc.
internal sealed class BlackHole : FrameworkElement
{
    private const double SphereRatio = 0.46;
    private const double DiscRatio = 0.27;
    private const double DiscTilt = -14;
    private const double SpinTurns = 1.6;
    private const int SparkCount = 22;
    private const double SparkTurns = 0.8;
    private const double SparkCycles = 2;
    private const double SparkSize = 1.8;
    private const double TrailAngle = 0.3;
    private static readonly Pen Trail = CreateTrail();
    private const double GoldenAngle = 2.39996;
    private const double FlashRatio = 0.55;
    // Transparent in the middle, white-hot at the inner edge and fading out.
    private static readonly Brush Disc = Radial((0.44, Color.FromArgb(0, 200, 240, 255)), (0.5, Color.FromArgb(255, 255, 255, 255)),
        (0.58, Color.FromArgb(235, 160, 235, 255)), (0.7, Color.FromArgb(190, 70, 165, 255)),
        (0.86, Color.FromArgb(100, 112, 88, 255)), (1, Color.FromArgb(0, 90, 60, 220)));
    private static readonly Brush Glow = Radial(
        (0, Color.FromArgb(235, 6, 8, 24)), (0.42, Color.FromArgb(215, 26, 22, 78)),
        (0.7, Color.FromArgb(90, 70, 82, 230)), (1, Color.FromArgb(0, 40, 120, 255)));
    private static readonly Brush Sphere = Radial((0, Colors.Black), (0.8, Colors.Black),
        (0.88, Color.FromArgb(255, 225, 246, 255)), (0.93, Color.FromArgb(150, 90, 180, 255)), (1, Color.FromArgb(0, 80, 90, 255)));
    private static readonly Brush Flash = Radial((0, Colors.White), (0.3, Color.FromArgb(200, 160, 230, 255)),
        (1, Color.FromArgb(0, 80, 140, 255)));
    private readonly bool front;
    private double progress;
    private double open;
    private double flash;

    public BlackHole(bool front)
    {
        this.front = front;
        IsHitTestVisible = false;
    }

    // Open is the size of the hole and flash the size of the light in its middle, both between 0 and 1.
    public void Show(double progress, double open, double flash)
    {
        this.flash = flash;
        this.progress = progress;
        this.open = open;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double radius = Width / 2;
        Point center = new(radius, radius);
        double size = radius * open;
        if (size > 0)
        {
            if (!front)
            {
                dc.DrawEllipse(Glow, null, center, size, size);
                dc.DrawEllipse(Sphere, null, center, size * SphereRatio, size * SphereRatio);
            }
            dc.PushTransform(new RotateTransform(DiscTilt, center.X, center.Y));
            DrawDisc(dc, center, size);
            DrawSparks(dc, center, size);
            dc.Pop();
        }
        if (flash > 0)
            dc.DrawEllipse(Flash, null, center, radius * FlashRatio * flash, radius * FlashRatio * flash);
    }

    private void DrawDisc(DrawingContext dc, Point center, double size)
    {
        double height = size * DiscRatio;
        dc.PushClip(new RectangleGeometry(new Rect(center.X - size, front ? center.Y : center.Y - height, 2 * size, height)));
        dc.DrawEllipse(Disc, null, center, size, height);
        dc.Pop();
    }

    // Matter circles the disc and falls towards the middle.
    private void DrawSparks(DrawingContext dc, Point center, double size)
    {
        for (int i = 0; i < SparkCount; i++)
        {
            double life = (progress * SparkCycles + i / (double)SparkCount) % 1;
            double angle = i * GoldenAngle + 2 * Math.PI * (progress * SpinTurns + life * SparkTurns);
            double distance = size * (1 - life * (1 - SphereRatio));
            // The lower half of the disc is nearer to the viewer.
            if (Math.Sin(angle) > 0 != front)
                continue;
            dc.PushOpacity(Math.Sin(Math.PI * life));
            dc.DrawLine(Trail, OnDisc(angle - TrailAngle), OnDisc(angle));
            dc.Pop();

            Point OnDisc(double at) => new(center.X + Math.Cos(at) * distance, center.Y + Math.Sin(at) * distance * DiscRatio);
        }
    }

    private static Pen CreateTrail()
    {
        var pen = new Pen(Brushes.White, SparkSize) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static Brush Radial(params (double Offset, Color Color)[] stops)
    {
        var brush = new RadialGradientBrush();
        foreach (var (offset, color) in stops)
            brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }
}
