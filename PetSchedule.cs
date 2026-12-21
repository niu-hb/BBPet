using System.Globalization;

namespace BBPet;

// Minutes since midnight. A slot that ends before it starts runs past midnight.
internal readonly record struct TimeSlot(int Start, int End)
{
    public const int MinutesPerDay = 24 * 60;
    public bool Contains(int minute) => Start < End
        ? minute >= Start && minute < End : minute >= Start || minute < End;
}

internal sealed record PetScheduleEntry(string Id, bool Enabled, string Slots = "");
internal sealed record PetScheduleSettings
{
    private const int MinutesPerHour = 60;
    private static readonly char[] SlotSeparators = [',', '，', '、', ';', '；'];
    private static readonly char[] RangeSeparators = ['-', '–', '—', '~', '～', '至'];
    public bool Enabled { get; init; }
    public string DefaultPet { get; init; } = PetCatalog.DefaultPet;
    public PetScheduleEntry[] Entries { get; init; } = [];

    // Text of entries that take no part may be unfinished. It is checked once they are enabled.
    public bool IsValid() => !string.IsNullOrWhiteSpace(DefaultPet) &&
        Entries is not null && Entries.All(x => x is not null && !string.IsNullOrWhiteSpace(x.Id) && x.Slots is not null) &&
        Entries.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Entries.Length &&
        (!Enabled || (Entries.Any(x => x.Enabled) && Entries.Where(x => x.Enabled).All(x => ParseSlots(x.Slots) is not null)));

    // Time that no slot covers shows the default pet.
    public string Resolve(DateTime now)
    {
        int minute = now.Hour * MinutesPerHour + now.Minute;
        return Entries.FirstOrDefault(x => x.Enabled &&
            ParseSlots(x.Slots)?.Any(slot => slot.Contains(minute)) == true)?.Id ?? DefaultPet;
    }

    // Returns null when the text is empty or contains an invalid slot.
    public static TimeSlot[]? ParseSlots(string text)
    {
        var slots = new List<TimeSlot>();
        foreach (string part in text.Split(SlotSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] range = part.Split(RangeSeparators, StringSplitOptions.TrimEntries);
            if (range.Length != 2 || ParseTime(range[0]) is not int start || ParseTime(range[1]) is not int end ||
                start == end || start == TimeSlot.MinutesPerDay)
                return null;
            slots.Add(new(start, end));
        }
        return slots.Count == 0 ? null : slots.ToArray();
    }

    // Minutes since midnight. 24:00 is allowed as the end of a slot.
    internal static int? ParseTime(string text)
    {
        const string EndOfDay = "24:00";
        text = text.Replace('：', ':');
        if (text == EndOfDay)
            return TimeSlot.MinutesPerDay;
        return TimeOnly.TryParseExact(text, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.Hour * MinutesPerHour + time.Minute : null;
    }
}
