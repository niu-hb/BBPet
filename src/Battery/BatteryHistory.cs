using System.IO;
using System.Text.Json;

namespace BBPet;

// A stretch of time in which the level stayed the same. Joined means that the change from the previous run was watched.
// Otherwise the device or the computer was off in between.
internal sealed record BatteryRun(DateTimeOffset From, DateTimeOffset To, int Level, bool Joined);

internal sealed record BatteryCharge(DateTimeOffset From, DateTimeOffset To, int FromLevel, int ToLevel);

// Kept apart from the settings, so that it neither grows that file nor puts it at risk.
internal sealed class BatteryHistory
{
    // Some devices bounce by a percent or two while they drain.
    private const int RiseTolerance = 2;
    public static readonly TimeSpan Kept = TimeSpan.FromDays(7);
    private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(5);
    private static readonly string FilePath = Path.Combine(ConfigurationStore.Root, "history.json");
    private static readonly JsonSerializerOptions Json = new(ConfigurationStore.Json) { WriteIndented = false };
    private Dictionary<string, List<BatteryRun>> devices = [];
    private DateTimeOffset savedAt;
    private bool changed;
    private bool readable = true;

    public IReadOnlyList<BatteryRun> Runs(string id) => devices.GetValueOrDefault(id) ?? [];

    public void Load()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            var saved = JsonSerializer.Deserialize<Dictionary<string, List<BatteryRun>>>(stream, Json);
            if (saved is null || saved.Values.Any(runs => runs is null ||
                runs.Any(x => x is null || x.Level is < 0 or > 100 || x.To < x.From)))
                throw new JsonException("电量历史无效。");
            devices = saved;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
        catch (JsonException error)
        {
            // The next save replaces the damaged file. It holds nothing that BBPet cannot collect again.
            ConfigurationStore.Log("电量历史无效，重新开始记录", error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The file may be intact, so do not overwrite it.
            readable = false;
            ConfigurationStore.Log("无法读取电量历史，本次运行不保存", error);
        }
    }

    public void Observe(string id, int level, DateTimeOffset now, TimeSpan longestGap)
    {
        if (!devices.TryGetValue(id, out var runs))
            devices[id] = runs = [];
        // Runs from the future appear when the clock is set back.
        runs.RemoveAll(x => x.To < now - Kept || x.From > now);
        changed = true;
        if (runs.Count == 0)
        {
            runs.Add(new(now, now, level, Joined: false));
            return;
        }

        var last = runs[^1];
        bool joined = now >= last.To && now - last.To <= longestGap;
        bool rising = last.Joined && runs.Count > 1 && last.Level > runs[^2].Level;
        bool bounced = level > last.Level && level <= last.Level + RiseTolerance && !rising;
        if (joined && (level == last.Level || bounced))
            runs[^1] = last with { To = now };
        else
            runs.Add(new(now, now, level, joined));
    }

    public static IReadOnlyList<BatteryCharge> Charges(IReadOnlyList<BatteryRun> runs)
    {
        var charges = new List<BatteryCharge>();
        int start = 0;
        for (int i = 1; i <= runs.Count; i++)
        {
            if (i < runs.Count && runs[i].Level > runs[i - 1].Level)
                continue;
            if (i - 1 > start && runs[i - 1].Level - runs[start].Level > RiseTolerance)
                charges.Add(new(runs[start].To, runs[i - 1].From, runs[start].Level, runs[i - 1].Level));
            start = i;
        }
        return charges;
    }

    public void SaveWhenDue(DateTimeOffset now)
    {
        if (now - savedAt >= SaveInterval || now < savedAt)
            Save();
    }

    public void Save()
    {
        if (!changed || !readable)
            return;
        // Wait for the next interval after a failure too, instead of logging it with every reading.
        savedAt = DateTimeOffset.UtcNow;
        foreach (string id in devices.Where(x => x.Value.All(run => run.To < savedAt - Kept)).Select(x => x.Key).ToArray())
            devices.Remove(id);
        try
        {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(devices, Json));
            File.Move(temp, FilePath, overwrite: true);
            changed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { ConfigurationStore.Log("保存电量历史失败", error); }
    }
}
