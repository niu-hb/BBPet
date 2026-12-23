using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace BBPet;

internal sealed partial class PetWindow
{
    private const int ExtendedStyle = -20;
    private const int ToolWindowStyle = 0x80;

    // ShowInTaskbar alone still lists the pet in Alt+Tab.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr window = new WindowInteropHelper(this).Handle;
        SetWindowLong(window, ExtendedStyle, GetWindowLong(window, ExtendedStyle) | ToolWindowStyle);
        HwndSource.FromHwnd(window).AddHook(OnMouseActivate);
    }

    private void Place()
    {
        Point defaultHome = HomeOrigin();
        origin = new(config.Window.X ?? defaultHome.X, config.Window.Y ?? defaultHome.Y);
        home = config.Window.X is null && config.Window.Y is null ? origin : null;
        MoveOnScreen(origin);
        placed = true;
        UpdateViewport();
    }

    private Point HomeOrigin()
    {
        var work = SystemParameters.WorkArea;
        const double Margin = 12;
        return new(work.Right - normalSprite.Right * scale - Margin,
            work.Bottom - normalSprite.Bottom * scale - Margin);
    }

    public void HandleDisplayChange()
    {
        // A drag keeps the pet within the desktop and stores the new position when it ends.
        if (!placed || press is not null)
            return;
        if (origin == home && pose != Pose.Walking)
            Place();
        else
            MoveOnScreen(displacedFrom ?? origin);
        // Windows may have moved the window itself, so always apply the position again.
        PositionWindow();
        if (pose == Pose.Walking)
        {
            displacedFrom = null;
            walkSpeed = 0;
            ChooseWalkTarget();
        }
        ArrangeOrbits();
    }

    private void MoveOnScreen(Point desired)
    {
        origin = PetLayout.ClampPet(desired, Sprite, scale, NearestMonitor(desired));
        // Games change the resolution and laptops are undocked temporarily. Return once the display is back.
        displacedFrom = origin == desired ? null : desired;
    }

    // The virtual desktop can contain gaps between monitors of different sizes, so use a real monitor.
    private Rect NearestMonitor(Point petOrigin)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target)
            return Desktop;
        Point center = petOrigin + new Vector(Sprite.Left + Sprite.Width / 2, Sprite.Top + Sprite.Height / 2) * scale;
        return MonitorWorkArea.BoundsAt(target.TransformToDevice.Transform(center)) is { } pixels
            ? Rect.Transform(pixels, target.TransformFromDevice) : Desktop;
    }

    private static Rect Desktop => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    private Rect ScreenInScene
    {
        get
        {
            Rect desktop = Desktop;
            return new((desktop.Left - origin.X) / scale, (desktop.Top - origin.Y) / scale,
                desktop.Width / scale, desktop.Height / scale);
        }
    }

    private void UpdateViewport()
    {
        if (updatingViewport)
            return;
        updatingViewport = true;
        try
        {
            LayoutViewport();
        }
        finally
        {
            updatingViewport = false;
        }
    }

    private void LayoutViewport()
    {
        Rect bounds = Sprite;
        foreach (var (_, position) in orbs.Values)
            bounds.Union(PetLayout.OrbBounds(position));
        if (aggregate is not null)
            bounds.Union(PetLayout.OrbBounds(aggregatePosition));
        if (moving is not null)
        {
            bounds.Union(PetLayout.OrbBounds(movingOrigin));
            bounds.Union(PetLayout.OrbBounds(Mouth));
        }
        if (badge.Text.Length > 0)
        {
            badge.Measure(new Size(SceneWidth, SceneHeight));
            Point marker = new(Sprite.Right - badge.DesiredSize.Width, Sprite.Top);
            PlaceElement(badge, marker);
            bounds.Union(new Rect(marker, badge.DesiredSize));
        }
        if (bubble.Visibility == Visibility.Visible)
        {
            Rect screen = ScreenInScene;
            bubble.Measure(new Size(screen.Width, SceneHeight));
            double y = bounds.Top - bubble.DesiredSize.Height - PetLayout.ContentGap;
            if (y < screen.Top && screen.Bottom - bounds.Bottom > bounds.Top - screen.Top)
                y = bounds.Bottom + PetLayout.ContentGap;
            Point label = new(PetLayout.FitX(Sprite.Left + Sprite.Width / 2, bubble.DesiredSize.Width, screen), y);
            PlaceElement(bubble, label);
            bounds.Union(new Rect(label, bubble.DesiredSize));
        }
        if (transformationActive)
            bounds.Union(transformationBounds);
        if (portal != Portal.Closed)
            bounds.Union(portalBounds);
        bounds.Union(feedBounds);
        bounds.Inflate(PetLayout.Padding, PetLayout.Padding);
        windowBounds = bounds;
        Canvas.SetLeft(scene, -bounds.Left * scale);
        Canvas.SetTop(scene, -bounds.Top * scale);
        Width = bounds.Width * scale;
        Height = bounds.Height * scale;
        PositionWindow();
    }

    private static void PlaceElement(UIElement element, Point position)
    {
        Canvas.SetLeft(element, position.X);
        Canvas.SetTop(element, position.Y);
    }

    private void PositionWindow()
    {
        if (!placed)
            return;
        Left = origin.X + windowBounds.Left * scale;
        Top = origin.Y + windowBounds.Top * scale;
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

    private static TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(GetDoubleClickTime());

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true)]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
