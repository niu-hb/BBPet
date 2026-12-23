using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BBPet;

// A copy of the pet in glowing blue with scan lines. It covers the pet completely, but keeps some of its shading.
internal sealed class Hologram : Canvas
{
    private const double LineSpacing = 4;
    private const double LineHeight = 1.3;
    private const double ShadingOpacity = 0.42;
    private const double LineOpacity = 0.55;
    private static readonly Brush Tint = CreateTint();
    private static readonly Color LineColor = Color.FromRgb(176, 240, 255);
    private readonly TranslateTransform lineShift = new();
    private readonly ImageBrush mask = new() { Stretch = Stretch.Fill };
    private readonly Rectangle body = new() { Fill = Tint };
    private readonly Rectangle lines;
    private readonly Image shading = new() { Stretch = Stretch.Fill, Opacity = ShadingOpacity };

    public Hologram()
    {
        IsHitTestVisible = false;
        var line = new GeometryDrawing(new SolidColorBrush(LineColor), null,
            new RectangleGeometry(new Rect(0, 0, LineSpacing, LineHeight)));
        lines = new Rectangle
        {
            Opacity = LineOpacity,
            Fill = new DrawingBrush(line)
            {
                TileMode = TileMode.Tile, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, LineSpacing, LineSpacing),
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, LineSpacing, LineSpacing),
                Transform = lineShift
            }
        };
        body.OpacityMask = lines.OpacityMask = mask;
        Children.Add(body);
        Children.Add(shading);
        Children.Add(lines);
    }

    public void Show(Image source, double shift)
    {
        mask.ImageSource = shading.Source = source.Source;
        lineShift.Y = shift % LineSpacing;
        foreach (FrameworkElement layer in Children)
            PetWindow.CopyImagePlacement(source, layer);
    }

    public void Clear() => mask.ImageSource = shading.Source = null;

    private static Brush CreateTint()
    {
        var brush = new LinearGradientBrush(Color.FromRgb(30, 150, 226), Color.FromRgb(12, 84, 178), 90);
        brush.Freeze();
        return brush;
    }
}
