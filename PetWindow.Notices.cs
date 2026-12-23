using System.Windows;

namespace BBPet;

// Speech bubbles with an optional animation, and the reaction to being petted.
internal sealed partial class PetWindow
{
    private const double ReminderSeconds = 12;
    private const double PettingSeconds = 2;
    private const double HeadRatio = 0.5;
    private const double MinimumStroke = 10;
    private const double StrokePauseSeconds = 0.8;
    private const int StrokesRequired = 4;
    private const string HeldClip = "drag";
    private static readonly string[] PettingLines = ["呼噜噜～", "再摸摸～", "好舒服呀！", "最喜欢你啦"];

    // Clips lists animations by preference, because a pet may lack some of them.
    // Wakes shows the animation even while the pet is lying down.
    private sealed record Notice(string Text, double Seconds, string[] Clips, bool Wakes = false,
        string? DeviceId = null, int? Threshold = null);

    private readonly Queue<Notice> notices = new();
    private Notice? notice;
    private double noticeStart;
    private double noticeUntil;
    private double strokeX;
    private double lastStroke;
    private int strokeDirection;
    private int strokes;

    public void Notify(BatteryDevice device, int threshold)
    {
        string text = $"{device.Name} 快没电啦";
        if (device.ForecastLabel is { } forecast)
            text += $"\n{forecast}";
        Say(new(text, AlertSeconds, ["alert"], DeviceId: device.Id, Threshold: threshold));
    }

    public void NotifyFull(BatteryDevice device) =>
        Say(new(device.FullText, AlertSeconds, ["happy", "burp"], DeviceId: device.Id));

    public void NotifyConnection(BatteryDevice device)
    {
        string text = $"{device.Name} {(device.Connected ? "已连接" : "已断开")}";
        if (device is { Connected: true, Battery: not null, IsCached: false })
            text += $" · {device.Level}";
        Say(new(text, AlertSeconds, []));
    }

    public void Remind(string text) => Say(new(text, ReminderSeconds, ["remind", "alert"], Wakes: true));

    private void Say(Notice next)
    {
        if (!IsPresent)
            return;
        notices.Enqueue(next);
        UpdateLabels(Now);
    }

    public void RefreshAlertPreferences()
    {
        bool Muted(Notice x) => x.Threshold is not null && config.Devices.MutedAlerts.Contains(x.DeviceId!);
        if (notice is not null && Muted(notice))
            notice = null;
        var pending = notices.Where(x => !Muted(x)).ToArray();
        notices.Clear();
        foreach (var next in pending)
            notices.Enqueue(next);
        UpdateLabels(Now);
    }

    private void AdvanceNotices(double now)
    {
        if (stage is not (Stage.Idle or Stage.Expanded))
            return;
        if (now >= noticeUntil)
            notice = null;
        if (notice is not null || !notices.TryDequeue(out notice))
            return;
        RestartNotice(now);
    }

    // A meal hides the current notice, so it is shown again in full afterwards.
    private void RestartNotice(double now)
    {
        noticeStart = now;
        noticeUntil = now + (notice?.Seconds ?? 0);
        // A reminder wakes the pet, which then stays awake for a while.
        if (pose == Pose.Lying && notice?.Wakes == true)
            RecordInteraction();
    }

    // Rubbing the head back and forth without a button pressed counts as petting.
    private void Rub(Point pointer)
    {
        double now = Now;
        bool onHead = pose == Pose.Lying || pointer.Y < Sprite.Top + Sprite.Height * HeadRatio;
        if (press is not null || pose == Pose.Walking || stage is Stage.Eating or Stage.Burping || !onHead ||
            now - lastStroke > StrokePauseSeconds)
        {
            strokes = strokeDirection = 0;
            strokeX = pointer.X;
            lastStroke = now;
            return;
        }
        double moved = pointer.X - strokeX;
        int direction = Math.Sign(moved);
        if (direction == strokeDirection)
            strokeX = pointer.X;
        if (direction == strokeDirection || Math.Abs(moved) < MinimumStroke)
            return;
        strokeDirection = direction;
        strokeX = pointer.X;
        lastStroke = now;
        if (++strokes < StrokesRequired)
            return;
        strokes = 0;
        RecordInteraction();
        // Do not interrupt or delay messages that carry information.
        if (notice is null && notices.Count == 0)
            Say(new(PettingLines[Random.Shared.Next(PettingLines.Length)], PettingSeconds, ["happy", "burp"], Wakes: true));
    }
}
