using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace BBPet;

internal sealed partial class PetWindow
{
    private readonly List<BatteryDevice> meal = [];
    // Eaten devices keep their empty place until the pet collapses, so refreshes do not move or restore orbs.
    private readonly HashSet<string> eaten = [];
    private bool eatingSelected;
    private readonly DispatcherTimer orbClickTimer = new();
    private string? clickedOrb;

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

    // One click shows the details, two clicks feed the orb to the pet.
    private void HandleClicks(BatteryOrb orb, string id)
    {
        orb.Cursor = Cursors.Hand;
        orb.MouseLeftButtonUp += (_, e) =>
        {
            bool second = orbClickTimer.IsEnabled && clickedOrb == id;
            orbClickTimer.Stop();
            if (second)
                EatSelected(id);
            else
            {
                // Wait for a possible second click. Otherwise the details would flash up before every meal.
                clickedOrb = id;
                orbClickTimer.Interval = DoubleClickTime;
                orbClickTimer.Start();
            }
            e.Handled = true;
        };
    }

    private void ShowClickedOrb()
    {
        orbClickTimer.Stop();
        // A refresh may have replaced the orb, and the pet may have eaten or hidden it.
        if (IsVisible && clickedOrb is { } id && orbs.TryGetValue(id, out var item))
            showDetails(id, ScreenBounds(item.Orb));
    }

    private static Rect ScreenBounds(BatteryOrb orb) =>
        new(orb.PointToScreen(new Point(0, 0)), orb.PointToScreen(new Point(BatteryOrb.Diameter, BatteryOrb.Diameter)));

    private void EatSelected(string id)
    {
        if (!orbs.ContainsKey(id) || visible.FirstOrDefault(x => x.Id == id) is not { } device)
            return;
        if (stage == Stage.Expanded)
            StartMeal([device], selected: true);
        else if (stage == Stage.Eating && eatingSelected && meal.All(x => x.Id != id))
            meal.Add(device);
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
