using System.Windows;
using System.Windows.Media;

namespace BBPet;

internal sealed partial class PetWindow
{
    private enum Pose { Sitting, Lying, Walking }
    private const double WalkSpeed = 78;
    private const double WalkAcceleration = 260;
    private const double MaximumWalkStepSeconds = 0.1;
    private const double MinimumHorizontalTurn = 12;
    private const double WalkTargetRadius = 250;
    private const double MinimumWalkSegment = 64;
    private const int WalkTargetAttempts = 4;
    private static readonly ScaleTransform FaceRight = new(-1, 1);
    private Pose pose;
    private double poseStart;
    private double lastWalkFrame;
    private double walkSpeed;
    private double walkAnimationSeconds;
    private Point walkTarget;

    public void StartWalk()
    {
        if (!IsVisible || press is not null || pose == Pose.Walking)
            return;
        if (!placed)
            Place();
        if (stage != Stage.Idle)
            Collapse();
        walkSpeed = walkAnimationSeconds = 0;
        displacedFrom = null;
        SetPose(Pose.Walking);
        lastWalkFrame = poseStart;
        ChooseWalkTarget();
        UpdateViewport();
    }

    public void StopWalk()
    {
        if ((!IsVisible && !fullscreenSuppressed) || press is not null)
            return;
        if (stage != Stage.Idle)
            Collapse();
        SetPose(Pose.Lying);
    }

    public void ReturnHome()
    {
        if (image.IsMouseCaptured)
        {
            dragging = false;
            image.ReleaseMouseCapture();
        }
        SetPose(Pose.Sitting);
        if (stage != Stage.Idle)
            Collapse();
        config.Window = config.Window with { X = null, Y = null };
        Place();
        save();
    }

    private void SetPose(Pose next)
    {
        if (pose == next)
            return;
        pose = next;
        poseStart = Now;
        if (next == Pose.Sitting)
            image.RenderTransform = Transform.Identity;
        RenderPet(poseStart);
        UpdateViewport();
    }

    private static Rect MirrorSprite(Rect bounds) =>
        new(2 * Feet.X - bounds.Right, bounds.Top, bounds.Width, bounds.Height);

    private void ChooseWalkTarget()
    {
        Matrix fromDevice = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
        Rect work = MonitorWorkArea.At(scene.PointToScreen(Feet)) is { } pixels
            ? Rect.Transform(pixels, fromDevice)
            : SystemParameters.WorkArea;
        double minX = work.Left - Sprite.Left * scale;
        double minY = work.Top - Sprite.Top * scale;
        double maxX = Math.Max(minX, work.Right - Sprite.Right * scale);
        double maxY = Math.Max(minY, work.Bottom - Sprite.Bottom * scale);
        origin = new Point(Math.Clamp(origin.X, minX, maxX), Math.Clamp(origin.Y, minY, maxY));
        double radius = WalkTargetRadius * scale;
        var nearby = new Rect(
            new Point(Math.Max(minX, origin.X - radius), Math.Max(minY, origin.Y - radius)),
            new Point(Math.Min(maxX, origin.X + radius), Math.Min(maxY, origin.Y + radius)));
        walkTarget = PickWalkTarget(nearby);
        double horizontal = walkTarget.X - origin.X;
        if (Math.Abs(horizontal) >= MinimumHorizontalTurn * scale)
            image.RenderTransform = horizontal > 0 ? FaceRight : Transform.Identity;
    }

    private Point PickWalkTarget(Rect nearby)
    {
        for (int attempt = 0; attempt < WalkTargetAttempts; attempt++)
        {
            Point candidate = new(nearby.Left + Random.Shared.NextDouble() * nearby.Width,
                nearby.Top + Random.Shared.NextDouble() * nearby.Height);
            if ((candidate - origin).Length >= MinimumWalkSegment * scale)
                return candidate;
        }

        return new(origin.X <= nearby.Left + nearby.Width / 2 ? nearby.Right : nearby.Left,
            origin.Y <= nearby.Top + nearby.Height / 2 ? nearby.Bottom : nearby.Top);
    }

    private void AdvanceWalk(double now)
    {
        double elapsed = Math.Min(now - lastWalkFrame, MaximumWalkStepSeconds);
        lastWalkFrame = now;
        Vector remaining = walkTarget - origin;
        double length = remaining.Length;
        // Slow enough to reach zero speed at the waypoint before changing direction.
        double targetSpeed = Math.Min(WalkSpeed, Math.Sqrt(2 * WalkAcceleration * length / scale));
        double speedChange = WalkAcceleration * elapsed;
        double nextSpeed = Math.Clamp(targetSpeed, walkSpeed - speedChange, walkSpeed + speedChange);
        double distance = Math.Min(length, (walkSpeed + nextSpeed) / 2 * elapsed * scale);
        walkAnimationSeconds += distance / (WalkSpeed * scale);
        walkSpeed = nextSpeed;
        if (length <= distance)
        {
            origin = walkTarget;
            walkSpeed = 0;
            ChooseWalkTarget();
        }
        else
            origin += remaining * (distance / length);

        if (bubble.Visibility == Visibility.Visible)
            UpdateViewport();
        else
            PositionWindow();
    }
}
