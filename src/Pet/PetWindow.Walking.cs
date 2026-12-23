using System.Windows;
using System.Windows.Media;

namespace BBPet;

// Walking around, lying down and returning to the corner.
internal sealed partial class PetWindow
{
    private enum Pose { Sitting, Lying, Walking }
    private const double WalkSpeed = 58;
    private const double HomeWalkSpeed = 76;
    private const double WalkAcceleration = 180;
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
    private bool returningHome;

    public void StartWalk()
    {
        RecordInteraction();
        if (!IsVisible || press is not null || (pose == Pose.Walking && !returningHome))
            return;
        if (!placed)
            Place();
        if (stage != Stage.Idle)
            Collapse();
        walkSpeed = walkAnimationSeconds = 0;
        returningHome = false;
        displacedFrom = null;
        // WPF can render during the pose's viewport update. Seed the destination and clock first.
        walkTarget = origin;
        lastWalkFrame = Now;
        SetPose(Pose.Walking);
        // Pose changes may clamp the origin, so always choose a waypoint from the adjusted position.
        Point previousOrigin = origin;
        ChooseWalkTarget();
        RebasePreviousAppearance(previousOrigin, scale);
        UpdateTransformationBounds();
        UpdateViewport();
    }

    public void StopWalk()
    {
        RecordInteraction();
        if ((!IsVisible && !fullscreenSuppressed) || press is not null)
            return;
        if (stage != Stage.Idle)
            Collapse();
        SetPose(Pose.Lying);
    }

    public void ReturnHome()
    {
        RecordInteraction();
        if (returningHome)
            return;
        if (image.IsMouseCaptured)
        {
            dragging = false;
            image.ReleaseMouseCapture();
        }
        if (stage != Stage.Idle)
            Collapse();
        if (!placed)
            Place();
        if (pose != Pose.Walking)
            walkAnimationSeconds = 0;
        walkSpeed = 0;
        displacedFrom = null;
        walkTarget = HomeOrigin();
        // Save the destination now. Quitting on the way must not bring back the old position.
        config.Window = config.Window with { X = null, Y = null };
        save();
        // Already there. Starting a walk first would make the pet stand up only to sit down again.
        if (walkTarget == origin)
        {
            FinishReturnHome();
            return;
        }
        returningHome = true;
        lastWalkFrame = Now;
        SetPose(Pose.Walking);
        if (returningHome)
            FaceWalkTarget();
    }

    private void SetPose(Pose next)
    {
        if (pose == next)
            return;
        poseStart = Now;
        BeginPoseTransition(pose, next);
        pose = next;
        RecordInteraction();
        if (next != Pose.Walking)
            returningHome = false;
        if (next == Pose.Sitting && !dragMirrorOffset.HasValue)
            image.RenderTransform = Transform.Identity;
        Point previousOrigin = origin;
        if (placed)
            origin = PetLayout.ClampPet(origin, Sprite, scale, NearestMonitor(origin));
        RebasePreviousAppearance(previousOrigin, scale);
        RenderPet(poseStart);
        UpdateTransformationBounds();
        UpdateViewport();
    }

    private static Rect MirrorSprite(Rect bounds) =>
        new(2 * Feet.X - bounds.Right, bounds.Top, bounds.Width, bounds.Height);

    private void ChooseWalkTarget()
    {
        if (returningHome)
        {
            walkTarget = HomeOrigin();
            FaceWalkTarget();
            return;
        }
        var target = PresentationSource.FromVisual(this)?.CompositionTarget;
        Rect work = target is not null &&
            MonitorWorkArea.At(target.TransformToDevice.Transform(origin + (Vector)Feet * scale)) is { } pixels
            ? Rect.Transform(pixels, target.TransformFromDevice)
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
        FaceWalkTarget();
    }

    private void FaceWalkTarget()
    {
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
        // Layout can raise a nested rendering event before the outer frame finishes.
        if (now <= lastWalkFrame)
            return;
        double elapsed = Math.Min(now - lastWalkFrame, MaximumWalkStepSeconds);
        lastWalkFrame = now;
        // Put the feet on the ground while standing up. The steps then follow the distance covered.
        if (now < poseTransitionEnd)
            return;
        Vector remaining = walkTarget - origin;
        double length = remaining.Length;
        // Slow enough to reach zero speed at the waypoint before changing direction.
        double cruisingSpeed = returningHome ? HomeWalkSpeed : WalkSpeed;
        double targetSpeed = Math.Min(cruisingSpeed, Math.Sqrt(2 * WalkAcceleration * length / scale));
        double speedChange = WalkAcceleration * elapsed;
        double nextSpeed = Math.Clamp(targetSpeed, walkSpeed - speedChange, walkSpeed + speedChange);
        double distance = Math.Min(length, (walkSpeed + nextSpeed) / 2 * elapsed * scale);
        walkAnimationSeconds += distance / (cruisingSpeed * scale);
        walkSpeed = nextSpeed;
        if (length <= distance)
        {
            origin = walkTarget;
            walkSpeed = 0;
            if (returningHome)
            {
                FinishReturnHome();
                return;
            }
            ChooseWalkTarget();
        }
        else
            origin += remaining * (distance / length);

        if (bubble.Visibility == Visibility.Visible)
            UpdateViewport();
        else
            PositionWindow();
    }

    private void FinishReturnHome()
    {
        origin = walkTarget;
        home = origin;
        displacedFrom = null;
        SetPose(Pose.Sitting);
    }

    // Nothing advances a walk while the pet is hidden, so finish the way home at once.
    private void EndHiddenWalk()
    {
        if (returningHome)
            FinishReturnHome();
        else
            SetPose(Pose.Sitting);
    }
}
