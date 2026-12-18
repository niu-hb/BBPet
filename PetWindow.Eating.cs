using System.Windows.Input;

namespace BBPet;

internal sealed partial class PetWindow
{
    private readonly List<BatteryDevice> meal = [];
    // Eaten devices keep their empty place until the pet collapses, so refreshes do not move or restore orbs.
    private readonly HashSet<string> eaten = [];
    private bool eatingSelected;

    private BatteryDevice[] UneatenDevices() => visible.Where(x => !eaten.Contains(x.Id)).ToArray();

    private void StartMeal(IEnumerable<BatteryDevice> devices, bool selected)
    {
        overflow.IsOpen = false;
        meal.Clear();
        meal.AddRange(devices);
        eatingSelected = selected;
        stage = Stage.Eating;
        if (alertText is not null)
            alertUntil = double.PositiveInfinity;
        eatingIndex = 0;
        BeginBite(Now);
    }

    private void EatOnClick(BatteryOrb orb, string id)
    {
        orb.Cursor = Cursors.Hand;
        orb.MouseLeftButtonUp += (_, e) =>
        {
            EatSelected(id);
            e.Handled = true;
        };
    }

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
            if (alertText is not null)
                alertUntil = next + AlertSeconds;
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

    // Unlike Collapse, this keeps low battery alerts that arrived during the meal.
    private void EndMeal(double now)
    {
        RecordInteraction();
        stage = Stage.Idle;
        stageStart = now;
        eaten.Clear();
        ClearOrbits();
        if (alertText is not null)
            alertUntil = now + AlertSeconds;
        UpdateDevices(allDevices, bluetooth);
        UpdateViewport();
    }
}
