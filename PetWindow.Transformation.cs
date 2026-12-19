using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ShapePath = System.Windows.Shapes.Path;

namespace BBPet;

internal sealed partial class PetWindow
{
    private const double TransformationSeconds = 1.0;
    private const double GlowPadding = 16;
    private const double ChevronDepth = 36;
    private const double GlowBlurRadius = 6;
    private const double PeakGlowOpacity = 0.75;
    private const double Halfway = 0.5;
    private const double GlowWidth = 12;
    private const double HighlightWidth = 3;
    private readonly Image previousAppearance = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Canvas glowLayer = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly Rectangle glowBody = new() { Fill = Brushes.White, IsHitTestVisible = false };
    private readonly ShapePath glowBeam = new() { Stroke = Brushes.DeepSkyBlue, StrokeThickness = GlowWidth,
        StrokeLineJoin = PenLineJoin.Round, Effect = new BlurEffect { Radius = GlowBlurRadius }, IsHitTestVisible = false };
    private readonly ShapePath glowHighlight = new() { Stroke = Brushes.White, StrokeThickness = HighlightWidth,
        StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private readonly ImageBrush silhouetteMask = new() { Stretch = Stretch.Fill };
    private bool transformationActive;
    private double transformationStart;
    private Rect previousAppearanceBounds;
    private Rect transformationBounds;

    private void InitializeTransformation()
    {
        glowBody.OpacityMask = silhouetteMask;
        glowLayer.Children.Add(glowBody);
        previousAppearance.Visibility = glowLayer.Visibility = glowBeam.Visibility =
            glowHighlight.Visibility = Visibility.Collapsed;
        scene.Children.Add(previousAppearance);
        scene.Children.Add(glowLayer);
        scene.Children.Add(glowBeam);
        scene.Children.Add(glowHighlight);
        Panel.SetZIndex(previousAppearance, 1);
        // Keep the transformation over the pet and below its interactive battery orbs and labels.
        Panel.SetZIndex(glowLayer, 1);
        Panel.SetZIndex(glowBeam, 1);
        Panel.SetZIndex(glowHighlight, 1);
    }

    private void BeginTransformation()
    {
        if (!transformationActive || previousAppearance.Visibility != Visibility.Visible)
        {
            previousAppearance.Source = image.Source;
            CopyImagePlacement(image, previousAppearance);
            previousAppearanceBounds = Sprite;
        }
        transformationStart = Now;
        transformationActive = true;
        previousAppearance.Visibility = glowLayer.Visibility = glowBeam.Visibility =
            glowHighlight.Visibility = Visibility.Visible;
        glowLayer.Clip = Geometry.Empty;
        glowBeam.Opacity = glowHighlight.Opacity = 0;
        image.Opacity = 0;
    }

    private static void CopyImagePlacement(Image source, FrameworkElement target)
    {
        target.Width = source.Width;
        target.Height = source.Height;
        target.RenderTransform = source.RenderTransform;
        target.RenderTransformOrigin = source.RenderTransformOrigin;
        PlaceElement(target, new Point(Canvas.GetLeft(source), Canvas.GetTop(source)));
    }

    private void RebasePreviousAppearance(Point previousOrigin, double previousScale)
    {
        if (!transformationActive || (previousOrigin == origin && previousScale == scale))
            return;
        // A different anchor or scale can move the window; keep the old silhouette at its former screen position.
        double ratio = previousScale / scale;
        Vector offset = (previousOrigin - origin) / scale;
        Point position = new(Canvas.GetLeft(previousAppearance) * ratio, Canvas.GetTop(previousAppearance) * ratio);
        previousAppearance.Width *= ratio;
        previousAppearance.Height *= ratio;
        PlaceElement(previousAppearance, position + offset);
        previousAppearanceBounds = new Rect(
            new Point(previousAppearanceBounds.X * ratio, previousAppearanceBounds.Y * ratio) + offset,
            new Size(previousAppearanceBounds.Width * ratio, previousAppearanceBounds.Height * ratio));
    }

    private void UpdateTransformationBounds()
    {
        if (!transformationActive)
            return;
        transformationBounds = Rect.Union(previousAppearanceBounds, Sprite);
        transformationBounds.Inflate(GlowPadding, GlowPadding + ChevronDepth);
    }

    private void TickTransformation(double now)
    {
        if (!transformationActive)
            return;
        double progress = Math.Clamp((now - transformationStart) / TransformationSeconds, 0, 1);
        if (progress >= 1)
        {
            EndTransformation();
            UpdateViewport();
            return;
        }

        bool revealing = progress >= Halfway;
        double phase = (revealing ? progress - Halfway : progress) / Halfway;
        if (revealing)
        {
            image.Opacity = 1;
            previousAppearance.Visibility = Visibility.Collapsed;
        }

        Image silhouette = revealing ? image : previousAppearance;
        CopyImagePlacement(silhouette, glowBody);
        silhouetteMask.ImageSource = silhouette.Source;
        double centerY = transformationBounds.Bottom + ChevronDepth -
            (transformationBounds.Height + ChevronDepth) * phase;
        double edgeY = centerY - ChevronDepth;
        Point left = new(transformationBounds.Left + GlowPadding / 2, edgeY);
        Point center = new((transformationBounds.Left + transformationBounds.Right) / 2, centerY);
        Point right = new(transformationBounds.Right - GlowPadding / 2, edgeY);
        var edge = new StreamGeometry();
        using (var context = edge.Open())
        {
            context.BeginFigure(left, false, false);
            context.LineTo(center, true, false);
            context.LineTo(right, true, false);
        }
        edge.Freeze();
        glowBeam.Data = glowHighlight.Data = edge;
        double intensity = revealing ? 1 - phase : phase;
        glowBeam.Opacity = intensity * PeakGlowOpacity;
        glowHighlight.Opacity = intensity;
        // The V-shaped front covers the old silhouette below it, then reveals the new one from below.
        double closingY = revealing ? transformationBounds.Top - ChevronDepth : transformationBounds.Bottom + ChevronDepth;
        var mask = new StreamGeometry();
        using (var context = mask.Open())
        {
            context.BeginFigure(left, true, true);
            context.LineTo(center, true, false);
            context.LineTo(right, true, false);
            context.LineTo(new Point(right.X, closingY), true, false);
            context.LineTo(new Point(left.X, closingY), true, false);
        }
        mask.Freeze();
        glowLayer.Clip = mask;
    }

    private void EndTransformation()
    {
        if (!transformationActive)
            return;
        transformationActive = false;
        image.Opacity = 1;
        previousAppearance.Visibility = glowLayer.Visibility = glowBeam.Visibility =
            glowHighlight.Visibility = Visibility.Collapsed;
        previousAppearance.Source = silhouetteMask.ImageSource = null;
    }
}
