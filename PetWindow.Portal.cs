using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BBPet;

// Hiding and showing the pet: a black hole pulls it in, and lets it jump out again.
internal sealed partial class PetWindow
{
    private enum Portal { Closed, Ready, Canceled, Leaving, Arriving }
    private static readonly TimeSpan HoldDuration = TimeSpan.FromMilliseconds(800);
    private const double CancelSeconds = 0.18;
    private const double HoleRatio = 0.68;
    private const double LeaveSeconds = 1.0;
    private const double LeaveHoleOpened = 0.24;
    private const double PullStart = 0.14;
    private const double PullEnd = 0.8;
    private const double PullTurns = 1.25;
    private const double PullOrbit = 14;
    // Faster than leaving, because the user is waiting for the pet.
    private const double ArriveSeconds = 0.85;
    private const double ArriveHoleOpened = 0.22;
    private const double JumpStart = 0.18;
    private const double JumpEnd = 0.86;
    private const double JumpTurns = 0.8;
    private const double JumpOvershoot = 1.9;
    private const double JumpInFront = 0.4;
    private const double ArriveFlashEnd = 0.42;
    private const double ArriveHoleCloses = 0.55;
    private const int BehindPet = -1;
    private const int InFrontOfPet = 1;
    private readonly BlackHole holeBack = new(front: false);
    private readonly BlackHole holeFront = new(front: true);
    // A copy moves through the hole, because the transform of the real image also says which way the pet faces.
    private readonly Image portalImage = new() { Stretch = Stretch.Fill };
    private readonly Canvas portalPet = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly RotateTransform portalRotation = new();
    private readonly ScaleTransform portalScale = new();
    private readonly TranslateTransform portalOffset = new();
    private Portal portal;
    private double portalStart;
    private double holeOpened;
    private Rect portalBounds;

    // False as soon as the pet starts to leave.
    public bool IsPresent => IsVisible && portal != Portal.Leaving;

    private void InitializePortal()
    {
        portalPet.Children.Add(portalImage);
        portalPet.RenderTransform = new TransformGroup { Children = { portalRotation, portalScale, portalOffset } };
        foreach (FrameworkElement layer in new FrameworkElement[] { holeBack, portalPet, holeFront })
        {
            layer.Visibility = Visibility.Collapsed;
            scene.Children.Add(layer);
        }
        Panel.SetZIndex(holeBack, BehindPet);
    }

    // Holding the pet opens the hole behind it. Letting go sends the pet in, and moving it closes the hole again.
    private void OpenHole()
    {
        holdTimer.Stop();
        if (press is null || dragging || portal != Portal.Closed || !canHide())
            return;
        EndTransformation();
        portal = Portal.Ready;
        portalStart = Now;
        PlaceHole();
        TickPortal(portalStart);
        UpdateViewport();
        SelectFrameSource();
    }

    private void CloseHole()
    {
        if (portal != Portal.Ready)
            return;
        holeOpened = HoleProgress(Now);
        portal = Portal.Canceled;
        portalStart = Now;
    }

    // The hole opens exactly as at the beginning of leaving, so that leaving can continue from here.
    private double HoleProgress(double now) => Math.Min((now - portalStart) / LeaveSeconds, LeaveHoleOpened);

    private static double HoleSize(double progress) => EaseOut(Phase(progress, 0, LeaveHoleOpened));

    public void Depart()
    {
        if (!IsPresent)
            return;
        double opened = portal == Portal.Ready ? HoleProgress(Now) : 0;
        ClosePortal();
        if (stage != Stage.Idle || notice is not null)
            Collapse();
        EndTransformation();
        OpenPortal(Portal.Leaving, opened);
        SelectFrameSource();
    }

    // Shows the hidden window. The portal opens first, so that the pet does not appear for a moment before it jumps out.
    public void Arrive()
    {
        if (IsVisible)
            return;
        OpenPortal(Portal.Arriving);
        Show();
        // Creating the window for the first time takes long enough to skip the beginning.
        portalStart = Now;
    }

    private void OpenPortal(Portal direction, double progress = 0)
    {
        portal = direction;
        double now = Now;
        portalStart = now - progress * LeaveSeconds;
        image.Opacity = 0;
        scene.IsHitTestVisible = false;
        bubble.Visibility = badge.Visibility = Visibility.Collapsed;
        PlaceHole();
        portalPet.Visibility = Visibility.Visible;
        TickPortal(now);
        UpdateViewport();
    }

    private void PlaceHole()
    {
        Point center = new(Sprite.Left + Sprite.Width / 2, Sprite.Top + Sprite.Height / 2);
        double radius = Math.Max(normalSprite.Width, normalSprite.Height) * HoleRatio;
        portalBounds = new Rect(center.X - radius, center.Y - radius, 2 * radius, 2 * radius);
        foreach (var hole in new[] { holeBack, holeFront })
        {
            hole.Width = hole.Height = 2 * radius;
            PlaceElement(hole, portalBounds.TopLeft);
        }
        portalRotation.CenterX = portalScale.CenterX = center.X;
        portalRotation.CenterY = portalScale.CenterY = center.Y;
        holeBack.Visibility = holeFront.Visibility = Visibility.Visible;
    }

    private void TickPortal(double now)
    {
        if (portal == Portal.Closed)
            return;
        if (portal is Portal.Ready or Portal.Canceled)
        {
            TickHole(now);
            return;
        }
        bool leaving = portal == Portal.Leaving;
        double progress = (now - portalStart) / (leaving ? LeaveSeconds : ArriveSeconds);
        if (progress >= 1)
        {
            if (leaving)
                // Closes the portal through OnVisibilityChanged, after the pet can no longer be seen.
                Hide();
            else
            {
                ClosePortal();
                if (pose == Pose.Sitting && pet.Has("land"))
                    PlayPetMotion("land", now);
            }
            return;
        }
        // The pet may start to walk or change its form meanwhile.
        portalImage.Source = image.Source;
        CopyImagePlacement(image, portalImage);
        if (leaving)
            Leave(progress);
        else
            JumpOut(progress);
    }

    private void TickHole(double now)
    {
        double elapsed = now - portalStart;
        Panel.SetZIndex(holeFront, InFrontOfPet);
        if (portal == Portal.Ready)
            ShowHole(elapsed / LeaveSeconds, HoleSize(HoleProgress(now)), 0);
        else if (elapsed < CancelSeconds)
            ShowHole(elapsed / LeaveSeconds, HoleSize(holeOpened) * (1 - EaseIn(elapsed / CancelSeconds)), 0);
        else
            ClosePortal();
    }

    private void Leave(double progress)
    {
        double closing = Phase(progress, PullEnd, 1);
        double open = HoleSize(progress) * (1 - EaseIn(closing));
        ShowHole(progress, open, Math.Sin(Math.PI * closing));
        Panel.SetZIndex(holeFront, InFrontOfPet);

        double pull = EaseIn(Phase(progress, PullStart, PullEnd));
        double turn = 2 * Math.PI * PullTurns * pull;
        double orbit = PullOrbit * Math.Sin(Math.PI * pull);
        MovePortalPet(1 - pull, turn, new Vector(Math.Cos(turn), Math.Sin(turn)) * orbit);
    }

    private void JumpOut(double progress)
    {
        double open = EaseOut(Phase(progress, 0, ArriveHoleOpened)) * (1 - EaseIn(Phase(progress, ArriveHoleCloses, 1)));
        ShowHole(progress, open, Math.Sin(Math.PI * Phase(progress, 0, ArriveFlashEnd)));

        // Grows past the full size and settles back.
        double jump = Phase(progress, JumpStart, JumpEnd);
        double left = jump - 1;
        double size = 1 + (JumpOvershoot + 1) * left * left * left + JumpOvershoot * left * left;
        // The pet leaves the disc behind once it is big enough to be nearer than its front half.
        Panel.SetZIndex(holeFront, size < JumpInFront ? InFrontOfPet : BehindPet);
        // Upright again long before it reaches the full size.
        MovePortalPet(Math.Max(0, size), -2 * Math.PI * JumpTurns * EaseIn(EaseIn(1 - jump)), default);
    }

    private void ShowHole(double progress, double open, double flash)
    {
        holeBack.Show(progress, open, 0);
        holeFront.Show(progress, open, flash);
    }

    private void MovePortalPet(double size, double turn, Vector offset)
    {
        portalScale.ScaleX = portalScale.ScaleY = size;
        portalRotation.Angle = turn * 180 / Math.PI;
        portalOffset.X = offset.X;
        portalOffset.Y = offset.Y;
    }

    // Also used to bring the pet back when it is called while leaving.
    public void ClosePortal()
    {
        if (portal == Portal.Closed)
            return;
        portal = Portal.Closed;
        image.Opacity = 1;
        scene.IsHitTestVisible = true;
        badge.Visibility = Visibility.Visible;
        holeBack.Visibility = portalPet.Visibility = holeFront.Visibility = Visibility.Collapsed;
        portalImage.Source = null;
        UpdateLabels(Now);
        UpdateViewport();
        SelectFrameSource();
    }

    // How far a part of an animation has come, between 0 and 1.
    private static double Phase(double progress, double start, double end) =>
        Math.Clamp((progress - start) / (end - start), 0, 1);

    private static double EaseIn(double value) => value * value;

    private static double EaseOut(double value) => 1 - EaseIn(1 - value);
}
