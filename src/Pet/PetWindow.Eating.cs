using System.Windows;
using System.Windows.Controls;

namespace BBPet;

// Eating the orbs one after another, or a single orb that was dragged to the mouth.
internal sealed partial class PetWindow
{
    private readonly List<BatteryDevice> meal = [];
    // Eaten devices keep their empty place until the pet collapses, so refreshes do not move or restore orbs.
    private readonly HashSet<string> eaten = [];
    private bool eatingSelected;

    private static double EatDuration(PetDefinition definition) =>
        Math.Max(MinimumEatSeconds, definition.Duration("eat"));

    private void RebaseBite(PetDefinition previous, Point previousOrigin, double previousScale, double now)
    {
        if (stage != Stage.Eating || moving is null)
            return;
        double previousDuration = EatDuration(previous);
        double currentDuration = EatDuration(pet);
        double previousArrival = previous.EatArrivalSeconds(previousDuration);
        double currentArrival = pet.EatArrivalSeconds(currentDuration);
        double elapsed = Math.Clamp(now - stageStart, 0, previousDuration);
        // Preserve the approach or chewing phase when switching to a form with different timing.
        double adjusted = elapsed <= previousArrival
            ? elapsed / previousArrival * currentArrival
            : currentArrival + (elapsed - previousArrival) / (previousDuration - previousArrival) *
                (currentDuration - currentArrival);

        // Keep the moving orb in its visible screen position and continue toward the new mouth.
        double ratio = previousScale / scale;
        Vector offset = (previousOrigin - origin) / scale;
        Point center = new(Canvas.GetLeft(moving) + BatteryOrb.Diameter / 2,
            Canvas.GetTop(moving) + BatteryOrb.Diameter / 2);
        movingOrigin = new Point(center.X * ratio, center.Y * ratio) + offset;
        movingStartOpacity = moving.Opacity;
        movingStart = now;
        stageStart = now - adjusted;
        Position(moving, movingOrigin);
    }

    private BatteryDevice[] UneatenDevices() => visible.Where(x => !eaten.Contains(x.Id)).ToArray();

    private void StartMeal(IEnumerable<BatteryDevice> devices, bool selected)
    {
        overflow.IsOpen = false;
        meal.Clear();
        meal.AddRange(devices);
        eatingSelected = selected;
        stage = Stage.Eating;
        eatingIndex = 0;
        BeginBite(Now);
    }

    private bool CanFeed(string id) => stage == Stage.Expanded ||
        (stage == Stage.Eating && eatingSelected && meal.All(x => x.Id != id));

    private void EatSelected(string id)
    {
        if (!CanFeed(id) || !orbs.ContainsKey(id) || visible.FirstOrDefault(x => x.Id == id) is not { } device)
            return;
        if (stage == Stage.Expanded)
            StartMeal([device], selected: true);
        else
            meal.Add(device);
    }

    private void BeginBite(double start)
    {
        stageStart = movingStart = start;
        movingStartOpacity = 1;
        var current = meal[eatingIndex];
        if (orbs.Remove(current.Id, out var item))
        {
            moving = item.Orb;
            movingOrigin = item.Position;
        }
        else
        {
            moving = new BatteryOrb(current, config.LowBattery.ClearThreshold);
            movingOrigin = aggregatePosition;
            UpdateAggregate(meal.Count - eatingIndex - 1);
            Attach(moving, movingOrigin);
        }
        moving.IsHitTestVisible = false;
        Panel.SetZIndex(moving, Layer.Raised);
        UpdateLabels(start);
        UpdateViewport();
    }

    private void FinishBite(double next)
    {
        eaten.Add(meal[eatingIndex].Id);
        eatingIndex++;
        if (eatingIndex < meal.Count)
        {
            BeginBite(next);
            return;
        }

        stageStart = next;
        if (eatingSelected && UneatenDevices().Length > 0)
        {
            RecordInteraction();
            stage = Stage.Expanded;
            RestartNotice(next);
            // Apply readings that arrived while the pet was eating.
            UpdateDevices(allDevices, bluetooth);
        }
        else
        {
            stage = Stage.Burping;
            ClearOrbits();
        }
        UpdateViewport();
    }

    // Unlike Collapse, this keeps notices that arrived during the meal.
    private void EndMeal(double now)
    {
        RecordInteraction();
        stage = Stage.Idle;
        stageStart = now;
        eaten.Clear();
        ClearOrbits();
        RestartNotice(now);
        UpdateDevices(allDevices, bluetooth);
        UpdateViewport();
    }
}
