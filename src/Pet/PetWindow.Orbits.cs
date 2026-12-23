using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace BBPet;

// Arranging the battery orbs around the pet, and the list of devices behind the "+N" orb.
internal sealed partial class PetWindow
{
    private void BuildOrbits()
    {
        bool reopen = overflow.IsOpen;
        ClearOrbits();
        int total = Math.Min(visible.Length, VisibleLimit + 1);
        var positions = PetLayout.DevicePositions(Sprite, ScreenInScene, total);
        for (int i = 0; i < Math.Min(visible.Length, VisibleLimit); i++)
        {
            if (eaten.Contains(visible[i].Id))
                continue;
            var position = positions[i];
            var orb = new BatteryOrb(visible[i], config.LowBattery.ClearThreshold);
            orbs.Add(visible[i].Id, (orb, position));
            HandleOrb(orb, visible[i].Id);
            Attach(orb, position);
        }
        if (total > VisibleLimit)
            aggregatePosition = positions[VisibleLimit];
        UpdateAggregate(visible.Length - VisibleLimit);
        UpdateViewport();
        if (reopen && aggregate is not null)
            ShowOverflow();
    }

    // Call after the pet's outline or position changed.
    private void ArrangeOrbits()
    {
        if (IsExpanded)
            BuildOrbits();
        else if (stage == Stage.Eating)
            RepositionOrbits();
        UpdateViewport();
    }

    // The meal holds references to its orbs, so move them instead of building new ones.
    private void RepositionOrbits()
    {
        int total = Math.Min(visible.Length, VisibleLimit + 1);
        var positions = PetLayout.DevicePositions(Sprite, ScreenInScene, total);
        for (int i = 0; i < Math.Min(visible.Length, VisibleLimit); i++)
        {
            if (!orbs.TryGetValue(visible[i].Id, out var item))
                continue;
            orbs[visible[i].Id] = (item.Orb, positions[i]);
            Position(item.Orb, positions[i]);
        }
        if (total <= VisibleLimit)
            return;
        aggregatePosition = positions[VisibleLimit];
        if (aggregate is not null)
            Position(aggregate, aggregatePosition);
    }

    private void UpdateAggregate(int remaining)
    {
        if (aggregate is not null)
            scene.Children.Remove(aggregate);
        aggregate = null;
        if (remaining <= 0)
            return;
        aggregate = new BatteryOrb(remaining);
        HandleOverflow(aggregate);
        Attach(aggregate, aggregatePosition);
    }

    private void Attach(BatteryOrb orb, Point position)
    {
        Position(orb, position);
        Panel.SetZIndex(orb, Layer.Orb);
        scene.Children.Add(orb);
    }

    private static void Position(BatteryOrb orb, Point position)
    {
        Canvas.SetLeft(orb, position.X - BatteryOrb.Diameter / 2);
        Canvas.SetTop(orb, position.Y - BatteryOrb.Diameter / 2);
    }

    private void ClearOrbits()
    {
        orbPress = null;
        overflowPress = null;
        feeding = false;
        feedBounds = Rect.Empty;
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
        {
            var tip = new ToolTip { Content = BatteryOrb.DetailText(device) };
            var item = new TextBlock
            {
                Foreground = Theme.Brush("HudText"),
                Margin = new Thickness(4, 5, 4, 5), TextWrapping = TextWrapping.Wrap,
                ToolTip = tip, Cursor = Cursors.Hand
            };
            item.Inlines.Add(new Run(DeviceIcon.Glyph(device.Type)) { FontFamily = DeviceIcon.Font });
            item.Inlines.Add($"  {device.Name}   {device.Status}");
            // These devices have no orb of their own, so a single click is all they need.
            item.MouseLeftButtonUp += (_, _) =>
            {
                overflow.IsOpen = false;
                if (aggregate is not null)
                    details.Show(device.Id, DetailsAnchor());
            };
            item.ToolTipOpening += (_, _) => tip.Content =
                BatteryOrb.DetailText(visible.FirstOrDefault(x => x.Id == device.Id) ?? device);
            list.Children.Add(item);
        }
        overflow.PlacementTarget = aggregate;
        overflow.Child = new Plate
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Cut = Theme.PanelCut,
            Background = Theme.Brush("HudFill"), BorderBrush = Theme.Brush("HudEdge"), BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                Content = list, MaxWidth = 320, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        };
        KeepOverflowOpen();
        overflow.IsOpen = true;
    }
}
