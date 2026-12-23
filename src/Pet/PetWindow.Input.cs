using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BBPet;

// How the pet opens, closes and recognizes the window with the details of a device.
internal sealed record BatteryDetails(Action<string, Rect> Show, Func<string?> ShownDevice, Action Hide);

// Clicking the pet and its orbs, and dragging an orb to the pet's mouth.
internal sealed partial class PetWindow
{
    private const string PetTarget = "pet";
    private const string OverflowTarget = "overflow";
    private const int MouseActivateMessage = 0x0021;
    private const int LeftButtonDownMessage = 0x0201;
    private const int WordBits = 16;
    private const int WordMask = 0xFFFF;
    private static readonly IntPtr DoNotActivate = 3;
    // Reaches from the mouth down to the chest, away from the orbs around the head.
    private const double FeedDrop = 20;
    private const double FeedReach = 48;
    private const double FeedScale = 0.75;
    private const double FeedMargin = 40;
    private static readonly Duration ReturnDuration = TimeSpan.FromMilliseconds(180);

    private sealed record OrbPress(string Id, BatteryOrb Orb, Point Start, Point Seat, bool Repeated);

    private readonly DispatcherTimer overflowTimer = new();
    private string? repeatTarget;
    private double repeatUntil;
    private OrbPress? orbPress;
    private bool feeding;
    private Rect feedBounds = Rect.Empty;
    private bool? overflowPress;

    // Activating this window closes the details. Let the press decide instead, because another orb only switches them.
    private IntPtr OnMouseActivate(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != MouseActivateMessage)
            return IntPtr.Zero;
        bool left = ((lParam.ToInt64() >> WordBits) & WordMask) == LeftButtonDownMessage;
        if (!left || details.ShownDevice() is null)
            return IntPtr.Zero;
        handled = true;
        return DoNotActivate;
    }

    // Clicks act at once, so the second click of a double-click is ignored instead of acting again.
    // ClickCount cannot tell: it restarts when the window moves under the pointer, which happens whenever orbs appear.
    private bool BeginPress(string target, bool keepDetails = false)
    {
        if (Now < repeatUntil && repeatTarget == target)
            return true;
        IgnoreRepeats(target);
        overflow.IsOpen = false;
        if (keepDetails && details.ShownDevice() is not null)
            return false;
        details.Hide();
        if (!IsActive)
            Activate();
        return false;
    }

    private void IgnoreRepeats(string target)
    {
        repeatTarget = target;
        repeatUntil = Now + DoubleClickTime.TotalSeconds;
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        // Activating the window may take the capture away, so do that first.
        bool repeated = BeginPress(PetTarget);
        if (!image.CaptureMouse())
            return;
        if (pose != Pose.Sitting)
            SetPose(Pose.Sitting);
        press = (DesktopPointer(), repeated);
        holdTimer.Start();
        dragOrigin = origin;
        lastDragX = 0;
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (press is not { } gesture || e.LeftButton != MouseButtonState.Pressed)
            return;
        var delta = DesktopPointer() - gesture.Start;
        if (!dragging && !IsDrag(delta))
            return;
        if (!dragging)
        {
            dragging = true;
            holdTimer.Stop();
            CloseHole();
        }
        displacedFrom = null;
        // Follow the pointer, not the pet: the pet stops at the screen edge while the pointer goes on.
        bool turned = TrackDragSwing(delta.X);
        origin = PetLayout.ClampPet(dragOrigin + delta, Sprite, scale, Desktop);
        if (turned)
        {
            RenderPet(Now);
            UpdateTransformationBounds();
            UpdateViewport();
        }
        else
            PositionWindow();
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (press is not { } gesture)
        {
            // The open "+N" list received the press, which closed it.
            IgnoreRepeats(PetTarget);
            return;
        }
        bool clicked = !dragging;
        bool held = clicked && portal == Portal.Ready;
        EndDrag();
        if (held)
        {
            hide();
            // Still open if the pet had to stay because the tray icon is gone.
            CloseHole();
        }
        image.ReleaseMouseCapture();
        if (clicked && !held && !gesture.Repeated)
            Advance();
    }

    // Mouse events are relative to the window, which moves and changes its size during a gesture.
    private Point DesktopPointer()
    {
        Point pixels = GetCursorPos(out var pointer) ? new(pointer.X, pointer.Y) : PointToScreen(Mouse.GetPosition(this));
        return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(pixels);
    }

    private void EndDrag()
    {
        press = null;
        holdTimer.Stop();
        if (!dragging)
            return;
        dragging = false;
        repeatUntil = 0;
        if (pet.Has("land"))
            PlayPetMotion("land", Now);
        RecordInteraction();
        ArrangeOrbits();
        config.Window = config.Window with { X = origin.X, Y = origin.Y };
        save();
    }

    private void HandleOrb(BatteryOrb orb, string id)
    {
        orb.Cursor = Cursors.Hand;
        orb.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            // Activating the window may take the capture away, so do that first.
            bool repeated = BeginPress(id, keepDetails: true);
            if (!orbs.TryGetValue(id, out var item) || !orb.CaptureMouse())
                return;
            feeding = false;
            orbPress = new(id, orb, DesktopPointer(), item.Position, repeated);
        };
        orb.MouseMove += (_, e) => DragOrb(e);
        orb.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ReleaseOrb(id);
        };
        orb.LostMouseCapture += (_, _) =>
        {
            if (orbPress?.Orb != orb)
                return;
            EndOrbPress(returnToSeat: feeding);
            UpdateDevices(allDevices, bluetooth);
        };
    }

    private void DragOrb(MouseEventArgs e)
    {
        if (orbPress is not { } held || e.LeftButton != MouseButtonState.Pressed)
            return;
        Vector moved = DesktopPointer() - held.Start;
        if (!feeding)
        {
            if (!IsDrag(moved) || !CanFeed(held.Id))
                return;
            feeding = true;
            repeatUntil = 0;
            // Resize the window once. Resizing it with every movement would flicker.
            feedBounds = OrbitBounds();
            feedBounds.Inflate(FeedMargin, FeedMargin);
            Panel.SetZIndex(held.Orb, Layer.Raised);
            UpdateViewport();
        }
        const double Radius = BatteryOrb.Diameter / 2;
        Point center = held.Seat + moved / scale;
        center = new(Math.Clamp(center.X, feedBounds.Left + Radius, feedBounds.Right - Radius),
            Math.Clamp(center.Y, feedBounds.Top + Radius, feedBounds.Bottom - Radius));
        orbs[held.Id] = (held.Orb, center);
        Position(held.Orb, center);
        // A smaller orb shows that letting go here feeds it to the pet.
        held.Orb.RenderTransformOrigin = new Point(0.5, 0.5);
        held.Orb.RenderTransform = IsAtMouth(center) ? new ScaleTransform(FeedScale, FeedScale) : Transform.Identity;
    }

    private bool IsAtMouth(Point center)
    {
        // Orbs rest above or below the pet. Only one dragged onto the pet is being fed.
        if (center.Y < Sprite.Top || center.Y > Sprite.Bottom)
            return false;

        // A pet that lowers its head to eat has its mouth below the resting one. Accept both positions.
        Point target = Mouth;
        double upper = Math.Min(target.Y, Sprite.Top + Sprite.Height / 2);
        target.Y = Math.Clamp(center.Y, upper, target.Y + FeedDrop);
        return (center - target).Length <= FeedReach;
    }

    private void ReleaseOrb(string id)
    {
        if (orbPress is not { } held)
        {
            // The open "+N" list received the press, which closed it.
            IgnoreRepeats(id);
            ToggleDetails(id);
            return;
        }
        if (feeding)
        {
            bool eat = IsAtMouth(orbs[id].Position) && CanFeed(id);
            EndOrbPress(returnToSeat: !eat);
            details.Hide();
            if (eat)
                EatSelected(id);
            // Apply readings that arrived while the orb was held. A meal applies them when it ends.
            UpdateDevices(allDevices, bluetooth);
            return;
        }
        EndOrbPress(returnToSeat: false);
        UpdateDevices(allDevices, bluetooth);
        if (!held.Repeated)
            ToggleDetails(id);
    }

    private void EndOrbPress(bool returnToSeat)
    {
        if (orbPress is not { } held)
            return;
        orbPress = null;
        feeding = false;
        held.Orb.ReleaseMouseCapture();
        held.Orb.RenderTransform = Transform.Identity;
        if (returnToSeat)
            ReturnToSeat(held);
        else
            feedBounds = Rect.Empty;
        UpdateViewport();
    }

    private void ReturnToSeat(OrbPress held)
    {
        Point from = orbs[held.Id].Position;
        orbs[held.Id] = (held.Orb, held.Seat);
        Position(held.Orb, held.Seat);
        Panel.SetZIndex(held.Orb, Layer.Orb);
        var x = Slide(from.X - held.Seat.X);
        x.Completed += (_, _) =>
        {
            if (orbPress is not null)
                return;
            feedBounds = Rect.Empty;
            UpdateViewport();
        };
        var offset = new TranslateTransform();
        held.Orb.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.XProperty, x);
        offset.BeginAnimation(TranslateTransform.YProperty, Slide(from.Y - held.Seat.Y));

        static DoubleAnimation Slide(double distance) => new(distance, 0, ReturnDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
    }

    private void ToggleDetails(string id)
    {
        if (details.ShownDevice() == id)
            details.Hide();
        // A refresh may have removed the orb.
        else if (orbs.ContainsKey(id))
            details.Show(id, DetailsAnchor());
    }

    // The pet with all its orbs, in screen pixels. Next to a single orb, the details would cover its neighbors.
    private Rect DetailsAnchor()
    {
        Rect bounds = OrbitBounds();
        return new(scene.PointToScreen(bounds.TopLeft), scene.PointToScreen(bounds.BottomRight));
    }

    private Rect OrbitBounds()
    {
        Rect bounds = Sprite;
        foreach (var (_, position) in orbs.Values)
            bounds.Union(PetLayout.OrbBounds(position));
        if (aggregate is not null)
            bounds.Union(PetLayout.OrbBounds(aggregatePosition));
        return bounds;
    }

    private void HandleOverflow(BatteryOrb orb)
    {
        orb.MouseLeftButtonDown += (_, e) =>
        {
            bool open = overflow.IsOpen;
            overflowPress = !BeginPress(OverflowTarget) && !open;
            e.Handled = true;
        };
        orb.MouseLeftButtonUp += (_, e) =>
        {
            // The open list usually receives the press that closes it, so only the release arrives here.
            if (overflowPress is null)
                IgnoreRepeats(OverflowTarget);
            else if (overflowPress == true && IsExpanded)
                ShowOverflow();
            overflowPress = null;
            e.Handled = true;
        };
    }

    // The second click of a double-click must not close the list, so it starts to close on outside clicks a little later.
    private void KeepOverflowOpen()
    {
        overflow.StaysOpen = true;
        overflowTimer.Interval = DoubleClickTime;
        overflowTimer.Stop();
        overflowTimer.Start();
    }

    private void ReleaseOverflow()
    {
        overflowTimer.Stop();
        if (IsActive)
            overflow.StaysOpen = false;
        else
            overflow.IsOpen = false;
    }

    private static bool IsDrag(Vector moved) =>
        Math.Abs(moved.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(moved.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private static TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(GetDoubleClickTime());

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDoubleClickTime();
}
