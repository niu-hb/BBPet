using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BBPet;

// A border that a theme can turn into an armour plate with cut corners. Without a cut it is an ordinary border.
internal sealed class Plate : Border
{
    private const double MinorCutRatio = 0.35;
    private const double BevelInset = 1.5;
    private const double RivetRadius = 1.7;
    private const double RivetInset = 7;
    private const double MarkLength = 16;
    private const double MarkThickness = 2;

    public static readonly DependencyProperty CutProperty = Register<double>(nameof(Cut), 0d);
    public static readonly DependencyProperty RivetsProperty = Register<bool>(nameof(Rivets), false);
    private static readonly DependencyProperty BevelProperty = Register<Brush>("Bevel", null);
    private static readonly DependencyProperty RivetFillProperty = Register<Brush>("RivetFill", null);
    private static readonly DependencyProperty MarkProperty = Register<Brush>("Mark", null);

    private static DependencyProperty Register<T>(string name, object? initial) => DependencyProperty.Register(name,
        typeof(T), typeof(Plate), new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));

    public Plate()
    {
        SetResourceReference(BevelProperty, "PlateBevel");
        SetResourceReference(RivetFillProperty, "PlateRivet");
        SetResourceReference(MarkProperty, "PlateMark");
    }

    public double Cut { get => (double)GetValue(CutProperty); set => SetValue(CutProperty, value); }

    // Large panels also carry rivets and a colored mark.
    public bool Rivets { get => (bool)GetValue(RivetsProperty); set => SetValue(RivetsProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double cut = Math.Min(Cut, Math.Min(ActualWidth, ActualHeight) / 3);
        if (cut <= 0)
        {
            base.OnRender(dc);
            return;
        }
        var bounds = new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1);
        dc.DrawGeometry(Background, new Pen(BorderBrush, 1), Outline(bounds, cut));
        if (Background is SolidColorBrush { Color.A: 0 })
            return;

        bounds.Inflate(-BevelInset, -BevelInset);
        dc.DrawGeometry(null, new Pen((Brush)GetValue(BevelProperty), 1), Outline(bounds, cut));
        // A thicker side of an ordinary border becomes a strip of light.
        if (BorderThickness.Left > 1)
            dc.DrawRectangle(BorderBrush, null, new Rect(1, cut + 1, BorderThickness.Left - 1,
                Math.Max(0, ActualHeight - cut * (1 + MinorCutRatio) - 2)));
        if (Rivets)
            DrawDetails(dc, cut);
    }

    private void DrawDetails(DrawingContext dc, double cut)
    {
        var rim = new Pen(BorderBrush, 0.6);
        var fill = (Brush)GetValue(RivetFillProperty);
        dc.DrawEllipse(fill, rim, new Point(ActualWidth - RivetInset, RivetInset), RivetRadius, RivetRadius);
        dc.DrawEllipse(fill, rim, new Point(RivetInset, ActualHeight - RivetInset), RivetRadius, RivetRadius);
        dc.DrawRectangle((Brush)GetValue(MarkProperty), null, new Rect(cut + 2, 1, MarkLength, MarkThickness));
    }

    private static Geometry Outline(Rect bounds, double cut)
    {
        double minor = cut * MinorCutRatio;
        var outline = new StreamGeometry();
        using (var context = outline.Open())
        {
            context.BeginFigure(new Point(bounds.Left + cut, bounds.Top), true, true);
            context.PolyLineTo(
            [
                new(bounds.Right - minor, bounds.Top), new(bounds.Right, bounds.Top + minor),
                new(bounds.Right, bounds.Bottom - cut), new(bounds.Right - cut, bounds.Bottom),
                new(bounds.Left + minor, bounds.Bottom), new(bounds.Left, bounds.Bottom - minor),
                new(bounds.Left, bounds.Top + cut)
            ], true, false);
        }
        outline.Freeze();
        return outline;
    }
}
