using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BBPet;

// Changing the form: a line of light turns the old pet into a hologram on its way up and builds the new one on its way down.
internal sealed partial class PetWindow
{
    private const double TransformationSeconds = 1.0;
    private const double GlowPadding = 16;
    private const double ChevronDepth = 36;
    private const double SweepUpEnd = 0.42;
    private const double SweepDownStart = 0.56;
    private const double FlashStart = 0.84;
    private const double FlashOpacity = 0.25;
    private const double BeamFade = 0.1;
    private const double ScanLineSpeed = 60;
    private readonly Image previousAppearance = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Hologram previousHologram = new();
    private readonly Hologram hologram = new();
    private readonly Canvas hologramLayer = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly ScanBeam beam = new();
    private readonly Rectangle flash = new() { Fill = Brushes.White, IsHitTestVisible = false };
    private readonly ImageBrush flashMask = new() { Stretch = Stretch.Fill };
    private bool transformationActive;
    private double transformationStart;
    private Rect previousAppearanceBounds;
    private Rect transformationBounds;

    private void InitializeTransformation()
    {
        flash.OpacityMask = flashMask;
        hologramLayer.Children.Add(hologram);
        hologramLayer.Children.Add(previousHologram);
        foreach (FrameworkElement layer in new FrameworkElement[] { previousAppearance, hologramLayer, flash, beam })
        {
            layer.Visibility = Visibility.Collapsed;
            scene.Children.Add(layer);
            // Keep the transformation over the pet and below its interactive battery orbs and labels.
            Panel.SetZIndex(layer, Layer.InFrontOfPet);
        }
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
        previousAppearance.Visibility = hologramLayer.Visibility = flash.Visibility = beam.Visibility = Visibility.Visible;
        previousAppearance.Opacity = 1;
        hologramLayer.Clip = Geometry.Empty;
        flash.Opacity = beam.Opacity = 0;
        image.Opacity = 0;
    }

    internal static void CopyImagePlacement(Image source, FrameworkElement target)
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

        bool covered = progress >= SweepUpEnd;
        bool revealing = progress >= SweepDownStart;
        double exchange = Phase(progress, SweepUpEnd, SweepDownStart);
        // Beneath the holograms, so neither pet may be there while they fade into each other.
        previousAppearance.Opacity = covered ? 0 : 1;
        if (revealing)
        {
            image.Opacity = 1;
            previousAppearance.Visibility = Visibility.Collapsed;
        }
        double shift = progress * ScanLineSpeed;
        if (!revealing)
            previousHologram.Show(previousAppearance, shift);
        if (covered)
            hologram.Show(image, shift);
        // The new one fades in below the old one, so that they never become transparent together.
        previousHologram.Opacity = 1 - EaseIn(exchange);
        hologram.Opacity = EaseOut(exchange);

        MoveBeam(progress, EaseInOut(Phase(progress, 0, SweepUpEnd)) - EaseInOut(Phase(progress, SweepDownStart, 1)), revealing);
        flash.Opacity = FlashOpacity * Math.Sin(Math.PI * Phase(progress, FlashStart, 1));
        flashMask.ImageSource = image.Source;
        CopyImagePlacement(image, flash);
    }

    // Height is 0 below the pet and 1 above it.
    private void MoveBeam(double progress, double height, bool down)
    {
        // At both ends the whole V has passed the pet and is still inside the window.
        double lowest = transformationBounds.Bottom - GlowPadding;
        double highest = transformationBounds.Top + GlowPadding + ChevronDepth;
        double tipY = lowest + (highest - lowest) * height;
        Point left = new(transformationBounds.Left + GlowPadding / 2, tipY - ChevronDepth);
        Point tip = new((transformationBounds.Left + transformationBounds.Right) / 2, tipY);
        Point right = new(transformationBounds.Right - GlowPadding / 2, tipY - ChevronDepth);
        beam.Show(left, tip, right, progress, down ? -1 : 1);
        beam.Opacity = Math.Min(Phase(progress, 0, BeamFade), 1 - Phase(progress, 1 - BeamFade, 1));

        double bottom = transformationBounds.Bottom + ChevronDepth;
        var below = new StreamGeometry();
        using (var context = below.Open())
        {
            context.BeginFigure(left, true, true);
            context.LineTo(tip, true, false);
            context.LineTo(right, true, false);
            context.LineTo(new Point(right.X, bottom), true, false);
            context.LineTo(new Point(left.X, bottom), true, false);
        }
        below.Freeze();
        hologramLayer.Clip = below;
    }

    private static double EaseInOut(double value) => value * value * (3 - 2 * value);

    private void EndTransformation()
    {
        if (!transformationActive)
            return;
        transformationActive = false;
        image.Opacity = 1;
        previousAppearance.Visibility = hologramLayer.Visibility = flash.Visibility = beam.Visibility = Visibility.Collapsed;
        previousAppearance.Source = flashMask.ImageSource = null;
        previousHologram.Clear();
        hologram.Clear();
    }
}
