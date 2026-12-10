using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BBPet;

internal sealed class PetWindow : Window
{
    private enum Stage { Idle, Expanded, Eating, Burping }
    private const double SceneWidth = 424;
    private const double SceneHeight = 400;
    private const double BodyHeight = 154;
    private const double BurpSeconds = 1.5;
    private const double BurpFadeSeconds = 0.35;
    private const double AlertSeconds = 3;
    private const double MinimumEatSeconds = 0.55;
    private const double InnerRadius = 82;
    private const double OuterRadius = 137;
    private const int PerRing = 6;
    private const int VisibleLimit = 2 * PerRing;
    private static readonly Point Orbit = new(212, 190);
    private static readonly Point Feet = new(212, 315);
    private static readonly Point Mouth = new(212, 260);

    private readonly Configuration config;
    private readonly Action save;
    private readonly Action refresh;
    private readonly Canvas scene = new() { Width = SceneWidth, Height = SceneHeight };
    private readonly Image image = new() { Cursor = Cursors.Hand, Stretch = Stretch.Fill };
    private readonly TextBlock speech = new() { FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly Border bubble;
    private readonly TextBlock badge = new() { FontSize = 24, FontWeight = FontWeights.Bold, IsHitTestVisible = false };
    private readonly FrameClock clock = new();
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly Dictionary<string, (BatteryOrb Orb, Point Position)> orbs = [];
    private readonly Queue<(string Text, int Threshold)> alerts = new();
    private readonly Popup overflow = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Right };
    private BatteryOrb? aggregate;
    private BatteryOrb? moving;
    private PetDefinition pet;
    private IReadOnlyList<BatteryDevice> allDevices = [];
    private BatteryDevice[] visible = [];
    private BluetoothState bluetooth = BluetoothState.Checking;
    private Stage stage;
    private double stageStart;
    private double alertUntil;
    private string? alertText;
    private int alertThreshold;
    private int eatingIndex;
    private Point movingOrigin;
    private Point? press;
    private bool subscribed;
    private bool placed;
    private TimeSpan? lastRendering;

    public PetWindow(Configuration config, PetDefinition pet, Action save, Action refresh)
    {
        this.config = config;
        this.pet = pet;
        this.save = save;
        this.refresh = refresh;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        Title = "蓝电兽 BBPet";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = new Viewbox { Child = scene, Stretch = Stretch.Uniform };

        bubble = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(28, 39, 59)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(77, 97, 123)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 8, 14, 8), Child = speech, MaxWidth = 305,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        scene.Children.Add(image);
        scene.Children.Add(bubble);
        scene.Children.Add(badge);
        Panel.SetZIndex(bubble, 4);
        Panel.SetZIndex(badge, 3);
        Canvas.SetTop(bubble, 8);
        Canvas.SetTop(badge, 166);
        Canvas.SetLeft(badge, 204);

        image.MouseLeftButtonDown += OnPress;
        image.MouseMove += OnDrag;
        image.MouseLeftButtonUp += OnRelease;
        image.LostMouseCapture += (_, _) => press = null;
        IsVisibleChanged += (_, _) => SubscribeRendering();
        Loaded += (_, _) => Place();
        Closed += (_, _) => UnsubscribeRendering();
        ApplySettings(pet);
    }

    public bool IsExpanded => stage == Stage.Expanded;

    public void ApplySettings(PetDefinition definition)
    {
        pet = definition;
        double scale = config.Window.ScaleLevel switch { ScaleLevel.Small => 0.8, ScaleLevel.Large => 1.2, _ => 1 };
        var work = SystemParameters.WorkArea;
        scale = Math.Min(scale, Math.Min(work.Width / SceneWidth, work.Height / SceneHeight));
        Width = SceneWidth * scale;
        Height = SceneHeight * scale;
        if (placed)
            ClampPosition();
        clock.Reset(config.FrameRate, Now);
        RenderPet(Now);
        UpdateDevices(allDevices, bluetooth);
    }

    private double Now => time.Elapsed.TotalSeconds;

    public void UpdateDevices(IReadOnlyList<BatteryDevice> devices, BluetoothState state)
    {
        allDevices = devices;
        bluetooth = state;
        if (stage is Stage.Eating or Stage.Burping)
            return;

        var next = devices.Where(x => BatteryDevice.ShouldShow(x, config.Visibility.ConnectionScope,
            config.Visibility.UnknownHandling)).ToArray();
        if (IsExpanded && !next.SequenceEqual(visible))
        {
            visible = next;
            BuildOrbits();
        }
        else
            visible = next;
        UpdateLabels(Now);
    }

    public void Notify(BatteryDevice device, int threshold)
    {
        if (!IsVisible)
            return;
        alerts.Enqueue(($"{device.Name} 快没电啦", threshold));
        UpdateLabels(Now);
    }

    public void Collapse()
    {
        stage = Stage.Idle;
        stageStart = Now;
        alertText = null;
        alerts.Clear();
        ClearOrbits();
        UpdateDevices(allDevices, bluetooth);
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
        else if (stage == Stage.Expanded && visible.Length > 0)
        {
            overflow.IsOpen = false;
            stage = Stage.Eating;
            if (alertText is not null)
                alertUntil = double.PositiveInfinity;
            eatingIndex = 0;
            BeginBite(Now);
        }
        else if (stage == Stage.Expanded)
            Collapse();
    }

    private void BuildOrbits()
    {
        bool reopen = overflow.IsOpen;
        ClearOrbits();
        int inner = Math.Min(visible.Length, PerRing);
        for (int i = 0; i < Math.Min(visible.Length, VisibleLimit); i++)
        {
            var position = i < PerRing ? OrbitPoint(i, inner, InnerRadius, 0) :
                OrbitPoint(i - PerRing, PerRing, OuterRadius, Math.PI / PerRing);
            var orb = new BatteryOrb(visible[i]);
            orbs.Add(visible[i].Id, (orb, position));
            Attach(orb, position);
        }
        UpdateAggregate(visible.Length - VisibleLimit);
        if (reopen && aggregate is not null)
            ShowOverflow();
    }

    private void UpdateAggregate(int remaining)
    {
        if (aggregate is not null)
            scene.Children.Remove(aggregate);
        aggregate = null;
        if (remaining <= 0)
            return;
        aggregate = new BatteryOrb(remaining);
        aggregate.MouseLeftButtonUp += (_, e) =>
        {
            if (IsExpanded)
                ShowOverflow();
            e.Handled = true;
        };
        Attach(aggregate, AggregatePosition());
    }

    private static Point OrbitPoint(int index, int count, double radius, double offset)
    {
        double angle = Math.Tau * index / count + offset;
        return new(Orbit.X + Math.Sin(angle) * radius, Orbit.Y - Math.Cos(angle) * radius);
    }

    private static Point AggregatePosition() => OrbitPoint(0, PerRing, OuterRadius, 0);

    private void Attach(BatteryOrb orb, Point position)
    {
        Position(orb, position);
        Panel.SetZIndex(orb, 2);
        scene.Children.Add(orb);
    }

    private static void Position(BatteryOrb orb, Point position)
    {
        Canvas.SetLeft(orb, position.X - BatteryOrb.Diameter / 2);
        Canvas.SetTop(orb, position.Y - BatteryOrb.Diameter / 2);
    }

    private void ClearOrbits()
    {
        overflow.IsOpen = false;
        overflow.Child = null;
        foreach (var (orb, _) in orbs.Values)
            scene.Children.Remove(orb);
        orbs.Clear();
        if (aggregate is not null)
            scene.Children.Remove(aggregate);
        if (moving is not null)
            scene.Children.Remove(moving);
        aggregate = moving = null;
    }

    private void ShowOverflow()
    {
        if (aggregate is null)
            return;
        var list = new StackPanel();
        foreach (var device in visible.Skip(VisibleLimit))
            list.Children.Add(new TextBlock
            {
                Text = $"{device.Name}   {device.Status}", Foreground = Brushes.White,
                Margin = new Thickness(4, 5, 4, 5), TextWrapping = TextWrapping.Wrap
            });
        overflow.PlacementTarget = aggregate;
        overflow.Child = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12),
            Background = new SolidColorBrush(Color.FromRgb(28, 39, 59)),
            Child = new ScrollViewer { Content = list, MaxWidth = 320, MaxHeight = 260 }
        };
        overflow.IsOpen = true;
    }

    private void BeginBite(double start)
    {
        stageStart = start;
        var current = visible[eatingIndex];
        if (orbs.Remove(current.Id, out var item))
        {
            moving = item.Orb;
            movingOrigin = item.Position;
        }
        else
        {
            moving = new BatteryOrb(current);
            movingOrigin = AggregatePosition();
            UpdateAggregate(visible.Length - eatingIndex - 1);
            Attach(moving, movingOrigin);
        }
        Panel.SetZIndex(moving, 3);
        UpdateLabels(start);
    }

    private void Render(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs frame)
        {
            if (frame.RenderingTime == lastRendering)
                return;
            lastRendering = frame.RenderingTime;
        }
        double now = Now;
        if (!clock.ShouldRender(now))
            return;
        AdvanceAnimation(now);
        RenderPet(now);
        foreach (var (orb, _) in orbs.Values)
            orb.Tick(now);
        if (alertText is not null || alerts.Count != 0 || stage == Stage.Burping)
            UpdateLabels(now);
    }

    private void AdvanceAnimation(double now)
    {
        if (stage == Stage.Burping && now - stageStart >= BurpSeconds)
        {
            stage = Stage.Idle;
            stageStart = now;
            if (alertText is not null)
                alertUntil = now + AlertSeconds;
            UpdateDevices(allDevices, bluetooth);
        }

        double duration = Math.Max(MinimumEatSeconds, pet.Duration("eat"));
        while (stage == Stage.Eating && now - stageStart >= duration)
        {
            scene.Children.Remove(moving);
            moving = null;
            double next = stageStart + duration;
            eatingIndex++;
            if (eatingIndex == visible.Length)
            {
                stage = Stage.Burping;
                stageStart = next;
                ClearOrbits();
            }
            else
                BeginBite(next);
        }
        if (moving is not null)
        {
            double progress = Math.Clamp((now - stageStart) / duration, 0, 1);
            Position(moving, movingOrigin + (Mouth - movingOrigin) * progress);
            moving.Opacity = 1 - progress;
        }
    }

    private void RenderPet(double now)
    {
        string clip = stage switch
        {
            Stage.Eating => "eat",
            Stage.Burping => "burp",
            _ when bluetooth == BluetoothState.NoAdapter => "sleep",
            _ when bluetooth == BluetoothState.RadioOff => "look",
            _ => "idle"
        };
        var frame = pet.Frame(clip, now - stageStart);
        if (ReferenceEquals(image.Source, frame))
            return;
        double height = BodyHeight * pet.Config.ScaleBase;
        var offset = pet.Offset(frame, height);
        image.Source = frame;
        image.Height = height;
        image.Width = height * frame.PixelWidth / frame.PixelHeight;
        Canvas.SetLeft(image, Feet.X - offset.X);
        Canvas.SetTop(image, Feet.Y - offset.Y);
    }

    private void UpdateLabels(double now)
    {
        if (stage is Stage.Idle or Stage.Expanded)
        {
            if (alertText is not null && now >= alertUntil)
                alertText = null;
            if (alertText is null && alerts.TryDequeue(out var next))
            {
                (alertText, alertThreshold) = next;
                alertUntil = now + AlertSeconds;
            }
        }

        bool low = alertText is not null || visible.Any(x => x.Connected && x.Battery is < 20);
        badge.Text = low ? "!" : bluetooth == BluetoothState.Ready && allDevices.Count == 0 ? "?" : "";
        badge.Foreground = low ? Brushes.OrangeRed : Brushes.SlateGray;
        string? text = stage switch
        {
            Stage.Burping => "嗝～吃饱了！",
            Stage.Eating => $"{visible[eatingIndex].Name} · {visible[eatingIndex].Status}",
            _ => alertText ?? StatusMessage()
        };
        bubble.BorderBrush = alertText is not null && stage is Stage.Idle or Stage.Expanded
            ? alertThreshold <= 5 ? Brushes.OrangeRed : Brushes.Salmon : Brushes.SlateGray;

        double opacity = stage == Stage.Burping ? Math.Clamp((BurpSeconds - now + stageStart) / BurpFadeSeconds, 0, 1) : 1;
        bubble.Opacity = opacity;
        if (text == speech.Text && bubble.Visibility == Visibility.Visible)
            return;
        speech.Text = text ?? "";
        bubble.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is null)
            return;
        bubble.Measure(new Size(SceneWidth, SceneHeight));
        Canvas.SetLeft(bubble, (SceneWidth - bubble.DesiredSize.Width) / 2);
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

    private void SubscribeRendering()
    {
        if (!IsVisible)
        {
            UnsubscribeRendering();
            return;
        }
        if (subscribed)
            return;
        clock.Reset(config.FrameRate, Now);
        lastRendering = null;
        CompositionTarget.Rendering += Render;
        subscribed = true;
    }

    private void UnsubscribeRendering()
    {
        if (!subscribed)
            return;
        CompositionTarget.Rendering -= Render;
        subscribed = false;
    }

    private void Place()
    {
        var work = SystemParameters.WorkArea;
        const double Margin = 12;
        Left = config.Window.X ?? work.Right - Width - Margin;
        Top = config.Window.Y ?? work.Bottom - Height - Margin;
        placed = true;
        ClampPosition();
    }

    private void ClampPosition()
    {
        var work = SystemParameters.WorkArea;
        Left = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width));
        Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        press = e.GetPosition(this);
        image.CaptureMouse();
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (press is not Point start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        image.ReleaseMouseCapture();
        DragMove();
        ClampPosition();
        config.Window = config.Window with { X = Left, Y = Top };
        save();
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (press is null)
            return;
        image.ReleaseMouseCapture();
        Advance();
        e.Handled = true;
    }
}
