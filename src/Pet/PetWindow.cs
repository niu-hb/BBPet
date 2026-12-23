using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BBPet;

internal sealed partial class PetWindow : Window
{
    private enum Stage { Idle, Expanded, Eating, Burping }

    // From back to front. The image of the pet itself is at 0.
    private static class Layer
    {
        public const int BehindPet = -1;
        public const int InFrontOfPet = 1;
        public const int Orb = 2;
        public const int Raised = 3;
        public const int Bubble = 4;
    }

    private const double SceneWidth = 424;
    private const double SceneHeight = 400;
    private const double BodyHeight = 154;
    private const double BurpSeconds = 1.5;
    private const double BurpFadeSeconds = 0.35;
    private const double AlertSeconds = 3;
    private const double PulseFrameSeconds = 1d / 30;
    private const double MinimumEatSeconds = 0.55;
    private const double SmallScale = 0.8;
    private const double LargeScale = 1.2;
    private const int CriticalAlertThreshold = 5;
    private const int VisibleLimit = PetLayout.VisibleDeviceLimit;
    private static readonly Point Feet = new(212, 315);
    private static readonly Point DefaultMouth = new(212, 260);

    private readonly Configuration config;
    private readonly Action save;
    private readonly Action refresh;
    private readonly Action hide;
    private readonly Func<bool> canHide;
    private readonly BatteryDetails details;
    private readonly Canvas viewport = new() { ClipToBounds = true };
    private readonly Canvas scene = new() { Width = SceneWidth, Height = SceneHeight };
    private readonly Image image = new() { Cursor = Cursors.Hand, Stretch = Stretch.Fill };
    private readonly TextBlock speech = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Plate bubble;
    private readonly TextBlock badge = new() { FontSize = 24, FontWeight = FontWeights.Bold, IsHitTestVisible = false };
    private readonly FrameClock clock = new();
    private readonly DispatcherTimer restTimer = new(DispatcherPriority.Render);
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly Dictionary<string, (BatteryOrb Orb, Point Position)> orbs = [];
    private readonly Popup overflow = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Right };
    private BatteryOrb? aggregate;
    private BatteryOrb? moving;
    private PetDefinition pet;
    private IReadOnlyList<BatteryDevice> allDevices = [];
    private BatteryDevice[] visible = [];
    private BluetoothState bluetooth = BluetoothState.Checking;
    private Stage stage;
    private double stageStart;
    private int eatingIndex;
    private Point movingOrigin;
    private double movingStart;
    private double movingStartOpacity;
    private Point aggregatePosition;
    private (Point Start, bool Repeated)? press;
    private readonly DispatcherTimer holdTimer = new() { Interval = HoldDuration };
    private Point dragOrigin;
    private Point origin;
    private Point? home;
    private Point? displacedFrom;
    private Point leftMouth = DefaultMouth;
    private Rect normalSprite;
    private Rect rightFacingSprite;
    private Rect walkSprite;
    private Rect windowBounds;
    private double scale;
    private bool dragging;
    private bool smooth;
    private bool rendering;
    private bool applyingSettings;
    private bool updatingViewport;
    private bool placed;
    private bool fullscreenSuppressed;
    private double lastInteraction;
    private TimeSpan? lastRendering;

    private double Now => time.Elapsed.TotalSeconds;
    private bool FacingRight => ReferenceEquals(image.RenderTransform, FaceRight);
    private Point Mouth => FacingRight ? new Point(2 * Feet.X - leftMouth.X, leftMouth.Y) : leftMouth;
    private Rect Sprite => pose switch
    {
        Pose.Walking => walkSprite,
        _ when FacingRight => rightFacingSprite,
        _ => normalSprite
    };

    public PetWindow(Configuration config, PetDefinition pet, Action save, Action refresh,
        Action hide, Func<bool> canHide, BatteryDetails details)
    {
        this.config = config;
        this.pet = pet;
        this.save = save;
        this.refresh = refresh;
        this.hide = hide;
        this.canHide = canHide;
        this.details = details;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
#if DEBUG
        Background = new SolidColorBrush(Color.FromArgb(96, 48, 123, 211));
#else
        Background = Brushes.Transparent;
#endif
        Topmost = true;
        ShowInTaskbar = false;
        // Appearing must not take focus from the application in use. ShowPet activates the window when the user asks for it.
        ShowActivated = false;
        Title = "蓝电兽 BBPet";
        WindowStartupLocation = WindowStartupLocation.Manual;
        restTimer.Tick += Render;
        holdTimer.Tick += (_, _) => OpenHole();
        overflowTimer.Tick += (_, _) => ReleaseOverflow();
        viewport.Children.Add(scene);
        Content = viewport;

        bubble = new Plate
        {
            BorderThickness = new Thickness(3, 1, 1, 1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 8, 14, 8), Child = speech, MaxWidth = 305,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        bubble.SetResourceReference(Border.BackgroundProperty, "HudFill");
        bubble.SetResourceReference(Plate.CutProperty, "ControlCut");
        speech.SetResourceReference(TextBlock.ForegroundProperty, "HudText");
        scene.Children.Add(image);
        InitializePortal();
        InitializeTransformation();
        scene.Children.Add(bubble);
        scene.Children.Add(badge);
        Panel.SetZIndex(bubble, Layer.Bubble);
        Panel.SetZIndex(badge, Layer.Raised);

        image.MouseLeftButtonDown += OnPress;
        image.MouseMove += OnDrag;
        image.MouseMove += (_, e) => Rub(e.GetPosition(scene));
        image.MouseLeftButtonUp += OnRelease;
        image.LostMouseCapture += (_, _) =>
        {
            EndDrag();
            CloseHole();
        };
        PreviewMouseDown += (_, _) =>
        {
            RecordInteraction();
            RememberDetails();
        };
        IsVisibleChanged += (_, _) => OnVisibilityChanged();
        Loaded += (_, _) =>
        {
            if (!placed)
                Place();
        };
        ApplySettings(pet);
    }

    public bool IsExpanded => stage == Stage.Expanded;
    public bool IsBeingDragged => press is not null || orbPress is not null;

    public void RecordInteraction() => lastInteraction = Now;

    private void RestWhenIdle(double now)
    {
        int minutes = config.Window.IdleLieMinutes;
        if (minutes == 0 || pose != Pose.Sitting || press is not null ||
            stage is Stage.Eating or Stage.Burping || notice is not null || ContextMenu?.IsOpen == true ||
            now - lastInteraction < TimeSpan.FromMinutes(minutes).TotalSeconds)
            return;
        if (IsExpanded)
            Collapse();
        SetPose(Pose.Lying);
    }

    // Lying down counts as an interaction, so the wait starts when the pet lies down or is disturbed there.
    private bool IsAsleep(double now) => config.Window.SleepMinutes is > 0 and var minutes && pet.Has("sleep") &&
        now - lastInteraction >= TimeSpan.FromMinutes(minutes).TotalSeconds;

    public void SetFullscreenSuppressed(bool suppressed)
    {
        fullscreenSuppressed = suppressed;
        if (suppressed)
        {
            if (transformationActive)
            {
                EndTransformation();
                UpdateViewport();
            }
            overflow.IsOpen = false;
            if (ContextMenu is { } menu)
                menu.IsOpen = false;
        }
        else if (config.Window.Hidden && pose == Pose.Walking)
            EndHiddenWalk();
    }

    public void ApplySettings(PetDefinition definition, bool recordInteraction = true)
    {
        applyingSettings = true;
        try
        {
            ApplyAppearance(definition, recordInteraction);
        }
        finally
        {
            applyingSettings = false;
        }
    }

    private void ApplyAppearance(PetDefinition definition, bool recordInteraction)
    {
        if (recordInteraction)
            RecordInteraction();
        PetDefinition previousDefinition = pet;
        bool definitionChanged = !ReferenceEquals(previousDefinition, definition);
        bool startTransformation = IsVisible && portal == Portal.Closed &&
            !string.Equals(pet.Config.Id, definition.Config.Id, StringComparison.OrdinalIgnoreCase);
        if (startTransformation)
            BeginTransformation();
        else if (!IsVisible)
            EndTransformation();
        double previousScale = scale;
        Point previousOrigin = origin;
        pet = definition;
        if (definitionChanged)
            ResetPetMotion();
        scale = config.Window.ScaleLevel switch { ScaleLevel.Small => SmallScale, ScaleLevel.Large => LargeScale, _ => 1 };
        var work = SystemParameters.WorkArea;
        scale = Math.Min(scale, Math.Min(work.Width / SceneWidth, work.Height / SceneHeight));
        scene.RenderTransform = new ScaleTransform(scale, scale);
        var frame = pet.Frame("idle", 0);
        double factor = BodyHeight * pet.Config.ScaleBase / frame.PixelHeight;
        dragMirrorOffset = pet.Has(HeldClip) && pet.Has("swingLeft") && !pet.Has("swingRight")
            ? (pet.Config.DragPivotX - pet.Config.Anchor.X) * factor * scale
            : null;
        if (definitionChanged && pose == Pose.Sitting && !dragMirrorOffset.HasValue)
            image.RenderTransform = Transform.Identity;
        Point imageOrigin = Feet - pet.Offset(frame, BodyHeight * pet.Config.ScaleBase);
        leftMouth = pet.Config.Mouth is { } point
            ? imageOrigin + new Vector(point.X, point.Y) * factor
            : DefaultMouth;
        normalSprite = new Rect(imageOrigin + (Vector)pet.VisibleBounds.TopLeft * factor,
            new Size(pet.VisibleBounds.Width * factor, pet.VisibleBounds.Height * factor));
        rightFacingSprite = MirrorSprite(normalSprite);
        walkSprite = new Rect(imageOrigin + (Vector)pet.WalkVisibleBounds.TopLeft * factor,
            new Size(pet.WalkVisibleBounds.Width * factor, pet.WalkVisibleBounds.Height * factor));
        walkSprite.Union(MirrorSprite(walkSprite));
        // Keep the stationary poses on-screen when the pet stops at an edge.
        walkSprite.Union(normalSprite);
        walkSprite.Union(rightFacingSprite);
        if (placed)
        {
            if (origin == home && pose != Pose.Walking)
            {
                origin = HomeOrigin();
                home = origin;
                MoveOnScreen(origin);
            }
            else
                origin = PetLayout.ClampPet(origin, Sprite, scale, NearestMonitor(origin));
        }
        if (definitionChanged && stage is Stage.Idle or Stage.Expanded)
            poseStart = Now;
        if (pose == Pose.Walking && (definitionChanged || scale != previousScale))
        {
            if (definitionChanged)
                walkAnimationSeconds = 0;
            walkSpeed = 0;
            lastWalkFrame = Now;
            ChooseWalkTarget();
        }
        if (definitionChanged || previousOrigin != origin || previousScale != scale)
            RebaseBite(previousDefinition, previousOrigin, previousScale, Now);
        RebasePreviousAppearance(previousOrigin, previousScale);
        clock.Reset(config.FrameRate, Now);
        RenderPet(Now);
        UpdateTransformationBounds();
        UpdateDevices(allDevices, bluetooth);
        ArrangeOrbits();
        if (startTransformation)
            transformationStart = Now;
    }

    // Orbs draw with the brushes they were created with, so build them again.
    public void RefreshTheme() => ArrangeOrbits();

    public void UpdateDevices(IReadOnlyList<BatteryDevice> devices, BluetoothState state)
    {
        allDevices = devices;
        bluetooth = state;
        // A held orb must not be replaced. Its release applies the readings.
        if (stage is Stage.Eating or Stage.Burping || orbPress is not null)
            return;

        var next = devices.Where(x => x.ShouldShow(config.Visibility)).ToArray();
        bool rebuild = IsExpanded && (next.Length != visible.Length ||
            next.Zip(visible).Any(pair => !SameOrb(pair.First, pair.Second)));
        visible = next;
        if (rebuild)
            BuildOrbits();
        else if (IsExpanded)
        {
            foreach (var device in visible.Take(VisibleLimit))
                if (orbs.TryGetValue(device.Id, out var item))
                    item.Orb.UpdateReading(device);
        }
        UpdateLabels(Now);
    }

    private static bool SameOrb(BatteryDevice first, BatteryDevice second) =>
        first.Id == second.Id && first.Name == second.Name &&
        first.Connected == second.Connected && first.Battery == second.Battery && first.IsCached == second.IsCached;

    public void Collapse()
    {
        stage = Stage.Idle;
        stageStart = Now;
        eaten.Clear();
        notice = null;
        notices.Clear();
        ClearOrbits();
        UpdateDevices(allDevices, bluetooth);
        UpdateViewport();
    }

    private void Advance()
    {
        if (stage == Stage.Idle)
        {
            if (allDevices.Count == 0)
            {
                refresh();
                return;
            }
            stage = Stage.Expanded;
            stageStart = Now;
            BuildOrbits();
            refresh();
        }
        else if (stage == Stage.Expanded && UneatenDevices() is { Length: > 0 } remaining)
            StartMeal(remaining, selected: false);
        else if (stage == Stage.Expanded)
            Collapse();
        else
            EndMeal(Now);
    }

    private void Render(object? sender, EventArgs e)
    {
        if (rendering || applyingSettings || updatingViewport)
            return;
        rendering = true;
        try
        {
            RenderFrame(e);
            SelectFrameSource();
        }
        finally
        {
            rendering = false;
        }
    }

    private void RenderFrame(EventArgs e)
    {
        if (e is RenderingEventArgs frame)
        {
            if (frame.RenderingTime == lastRendering)
                return;
            lastRendering = frame.RenderingTime;
        }
        double now = Now;
        if (smooth && !clock.ShouldRender(now))
        {
            TickTransformation(now);
            TickPortal(now);
            return;
        }
        AdvanceAnimation(now);
        RestWhenIdle(now);
        if (pose == Pose.Walking && portal == Portal.Closed)
            AdvanceWalk(now);
        RenderPet(now);
        TickTransformation(now);
        foreach (var (orb, _) in orbs.Values)
            orb.Tick(now);
        if (notice is not null || notices.Count != 0 || stage == Stage.Burping)
            UpdateLabels(now);
        TickPortal(now);
    }

    private void AdvanceAnimation(double now)
    {
        if (stage == Stage.Burping && now - stageStart >= BurpSeconds)
            EndMeal(now);

        double duration = EatDuration(pet);
        while (stage == Stage.Eating && now - stageStart >= duration)
        {
            scene.Children.Remove(moving);
            moving = null;
            FinishBite(stageStart + duration);
        }
        if (moving is not null)
        {
            double remaining = stageStart + pet.EatArrivalSeconds(duration) - movingStart;
            double progress = remaining > 0 ? Math.Clamp((now - movingStart) / remaining, 0, 1) : 1;
            Position(moving, movingOrigin + (Mouth - movingOrigin) * progress);
            moving.Opacity = movingStartOpacity * (1 - progress);
        }
    }

    private void RenderPet(double now)
    {
        string? noticeClip = notice?.Clips.FirstOrDefault(pet.Config.Animations.ContainsKey);
        string clip = stage switch
        {
            Stage.Eating => "eat",
            Stage.Burping => "burp",
            _ when pose == Pose.Walking => "walk",
            _ when dragging && pet.Config.Animations.ContainsKey(HeldClip) => HeldClip,
            _ when noticeClip is not null && notice!.Wakes => noticeClip,
            Stage.Idle when pose == Pose.Lying => pet.Has("lie") && !IsAsleep(now) ? "lie" : "sleep",
            _ when noticeClip is not null => noticeClip,
            _ when bluetooth == BluetoothState.NoAdapter => "sleep",
            _ when bluetooth == BluetoothState.RadioOff => "look",
            _ => "idle"
        };
        double animationTime = stage is Stage.Eating or Stage.Burping ? now - stageStart : pose switch
        {
            Pose.Walking => walkAnimationSeconds,
            _ when clip == noticeClip => now - noticeStart,
            Pose.Lying => now - poseStart,
            _ => now - Math.Max(stageStart, poseStart)
        };
        (clip, animationTime) = MotionFrame(clip, animationTime, now);
        var frame = pet.Frame(clip, animationTime);
        if (ReferenceEquals(image.Source, frame))
            return;
        double height = BodyHeight * pet.Config.ScaleBase;
        var offset = pet.Offset(frame, height);
        image.Source = frame;
        image.Height = height;
        image.Width = height * frame.PixelWidth / frame.PixelHeight;
        image.RenderTransformOrigin = new Point(pet.Config.Anchor.X / frame.PixelWidth, 0);
        Canvas.SetLeft(image, Feet.X - offset.X);
        Canvas.SetTop(image, Feet.Y - offset.Y);
    }

    private void UpdateLabels(double now)
    {
        if (portal is Portal.Leaving or Portal.Arriving)
            return;
        AdvanceNotices(now);
        bool low = notice?.Threshold is not null || visible.Any(x => x.NeedsCharging(config.LowBattery.ClearThreshold));
        string marker = low ? "!" : bluetooth == BluetoothState.Ready && allDevices.Count == 0 ? "?" : "";
        bool markerChanged = badge.Text != marker;
        badge.Text = marker;
        badge.SetResourceReference(TextBlock.ForegroundProperty, low ? "HudAlert" : "HudMarker");
        string? text = stage switch
        {
            Stage.Burping => "嗝～吃饱了！",
            Stage.Eating => $"{meal[eatingIndex].Name} · {meal[eatingIndex].Status}",
            _ => notice?.Text ?? StatusMessage()
        };
        bubble.SetResourceReference(Border.BorderBrushProperty,
            notice?.Threshold is int threshold && stage is Stage.Idle or Stage.Expanded
                ? threshold <= CriticalAlertThreshold ? "HudAlert" : "HudWarning" : "HudEdge");

        double opacity = stage == Stage.Burping ? Math.Clamp((BurpSeconds - now + stageStart) / BurpFadeSeconds, 0, 1) : 1;
        bubble.Opacity = opacity;
        bool showBubble = text is not null;
        if (markerChanged || (text ?? "") != speech.Text || showBubble != (bubble.Visibility == Visibility.Visible))
        {
            speech.Text = text ?? "";
            bubble.Visibility = showBubble ? Visibility.Visible : Visibility.Collapsed;
            UpdateViewport();
        }
    }

    private string? StatusMessage() => bluetooth switch
    {
        BluetoothState.NoAdapter => "这台电脑没有蓝牙哦",
        BluetoothState.RadioOff => "蓝牙关着呢，打开试试？",
        BluetoothState.Unavailable => "暂时无法读取蓝牙状态",
        BluetoothState.Ready when allDevices.Count == 0 => "还没配对过设备呢",
        BluetoothState.Ready when stage == Stage.Expanded && visible.Length == 0 => "没有符合设置的设备",
        _ => null
    };

    private void OnVisibilityChanged()
    {
        if (IsVisible)
            RecordInteraction();
        else
        {
            ClosePortal();
            if (transformationActive)
            {
                EndTransformation();
                UpdateViewport();
            }
            if (pose == Pose.Walking && !fullscreenSuppressed)
                EndHiddenWalk();
        }
        SelectFrameSource();
    }

    // A rendering subscription makes WPF compose at the display rate even when nothing changes.
    // Resting poses change only a few frames per second and orbs pulse slowly, so a timer drives them instead.
    private void SelectFrameSource()
    {
        bool next = IsVisible && (pose == Pose.Walking || stage is Stage.Eating or Stage.Burping ||
            transformationActive || portal != Portal.Closed);
        if (next && !smooth)
        {
            lastWalkFrame = Now;
            clock.Reset(config.FrameRate, lastWalkFrame);
            lastRendering = null;
            CompositionTarget.Rendering += Render;
        }
        else if (!next && smooth)
            CompositionTarget.Rendering -= Render;
        smooth = next;
        // Sample twice per animation frame so that no frame is skipped.
        double seconds = 0.5 / pet.MaximumPlaybackRate;
        if (orbs.Values.Any(x => x.Orb.Animated))
            seconds = Math.Min(seconds, PulseFrameSeconds);
        var interval = TimeSpan.FromSeconds(seconds);
        if (restTimer.Interval != interval)
            restTimer.Interval = interval;
        restTimer.IsEnabled = IsVisible && !smooth;
    }
}
