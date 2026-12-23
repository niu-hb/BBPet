using System.Globalization;

namespace BBPet;

public partial class SettingsWindow
{
    private static readonly char[] ThresholdSeparators = [',', '，', '、', ' '];

    private void InitializeLowBattery()
    {
        var saved = config.LowBattery;
        Thresholds.Text = string.Join(", ", saved.Thresholds.OrderDescending());
        Cooldown.Text = saved.CooldownMinutes.ToString(CultureInfo.InvariantCulture);
        LowBatteryHelp.Text = $"电量降到每一档时各提醒一次。最高一档加 {LowBatterySettings.ClearMargin}% 以下显示为低电量，" +
            "回升到该值后重新开始提醒。";
        FullEnabled.IsChecked = config.FullBattery.Enabled;
        FullLevel.Text = config.FullBattery.Level.ToString(CultureInfo.InvariantCulture);
    }

    private LowBatterySettings? ReadLowBattery()
    {
        var thresholds = new List<int>();
        foreach (string part in Thresholds.Text.Split(ThresholdSeparators,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part.TrimEnd('%'), out int value))
                return RejectLowBattery("提醒电量需为整数，多档之间用逗号分隔。");
            thresholds.Add(value);
        }
        if (!int.TryParse(Cooldown.Text, out int cooldown))
            return RejectLowBattery("重复提醒间隔需为整数分钟。");

        var saved = config.LowBattery;
        int[] ordered = thresholds.Distinct().OrderDescending().ToArray();
        bool sameThresholds = ordered.SequenceEqual(saved.Thresholds.Distinct().OrderDescending());
        // Values edited by hand in config.json may exceed these limits. Leave them alone until the user changes them.
        if (!sameThresholds && !LowBatterySettings.AreThresholdsAllowed(ordered))
            return RejectLowBattery($"提醒电量需填写 1–{LowBatterySettings.MaximumTiers} 档，" +
                $"每档为 1–{LowBatterySettings.MaximumThreshold}。");
        if (cooldown != saved.CooldownMinutes && cooldown is < 1 or > LowBatterySettings.MaximumCooldownMinutes)
            return RejectLowBattery($"重复提醒间隔需为 1–{LowBatterySettings.MaximumCooldownMinutes} 分钟。");

        var result = saved with
        {
            CooldownMinutes = cooldown,
            NotificationMode = (BatteryNotificationMode)NotificationMode.SelectedValue
        };
        return sameThresholds ? result : result with
        {
            Thresholds = ordered, ClearThreshold = ordered[0] + LowBatterySettings.ClearMargin
        };
    }

    private FullBatterySettings? ReadFullBattery()
    {
        if (int.TryParse(FullLevel.Text.TrimEnd('%', ' '), out int level) &&
            new FullBatterySettings(FullEnabled.IsChecked == true, level) is var result && result.IsValid())
            return result;
        Reject(DevicesTab, FullLevel, $"充满提醒电量需为 {FullBatterySettings.MinimumLevel}–{FullBatterySettings.MaximumLevel} 的整数。");
        return null;
    }

    private LowBatterySettings? RejectLowBattery(string message)
    {
        DevicesTab.IsSelected = true;
        ErrorMessage.Text = message;
        return null;
    }
}
