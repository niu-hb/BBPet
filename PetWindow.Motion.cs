using System.Windows.Media;

namespace BBPet;

// Optional animations between and on top of the basic ones. A pet plays those that its configuration contains.
internal sealed partial class PetWindow
{
    private const double DragSwingSeconds = 0.18;
    private const double DragSwingThreshold = 2;
    private const double DragTurnDistance = 10;
    private const double BlinkMinSeconds = 5;
    private const double BlinkMaxSeconds = 8;
    private const double BlinkRestSeconds = 0.1;
    private const double GestureMinSeconds = 20;
    private const double GestureMaxSeconds = 40;
    private const double GestureGapSeconds = 1;
    private string[] poseTransition = [];
    private double poseTransitionEnd;
    private string? petMotion;
    private double petMotionStart;
    private double blinkCycleStart;
    private double nextBlink;
    private double nextGesture;
    private string? pendingGesture;
    private string dragSwing = "drag";
    private double dragSwingUntil;
    private double lastDragX;
    private double? dragMirrorOffset;

    private void ResetPetMotion()
    {
        poseTransition = [];
        poseTransitionEnd = dragSwingUntil = nextBlink = nextGesture = 0;
        pendingGesture = null;
        petMotion = null;
    }

    private void BeginPoseTransition(Pose from, Pose to)
    {
        ResetPetMotion();
        string[] parts = (from, to) switch
        {
            (Pose.Sitting, Pose.Walking) => ["rise"],
            (Pose.Walking, Pose.Sitting) => ["sit"],
            (Pose.Walking, Pose.Lying) => ["lower"],
            (Pose.Lying, Pose.Walking) => ["stand"],
            (Pose.Sitting, Pose.Lying) => ["rise", "lower"],
            (Pose.Lying, Pose.Sitting) => ["stand", "sit"],
            _ => []
        };
        poseTransition = parts.Where(pet.Has).ToArray();
        poseTransitionEnd = poseStart + poseTransition.Sum(pet.Duration);
    }

    private bool TrackDragSwing(double x)
    {
        poseTransitionEnd = nextBlink = nextGesture = 0;
        petMotion = null;
        double delta = x - lastDragX;
        // 反向移动累计到阈值才翻转，避免微小手抖反复切换整张图。
        bool turn = dragMirrorOffset.HasValue && (delta < 0) != FacingRight;
        if (Math.Abs(delta) < (turn ? DragTurnDistance : DragSwingThreshold))
            return false;
        lastDragX = x;
        dragSwing = dragMirrorOffset.HasValue || delta > 0 ? "swingLeft" : "swingRight";
        dragSwingUntil = Now + DragSwingSeconds;
        if (!turn || dragMirrorOffset is not double offset || stage is Stage.Eating or Stage.Burping)
            return false;

        // WPF 围绕脚底锚点翻转，补偿两倍的头部偏移，让抓取位置留在指针下。
        dragOrigin.X += FacingRight ? -2 * offset : 2 * offset;
        image.RenderTransform = FacingRight ? Transform.Identity : FaceRight;
        return true;
    }

    private void PlayPetMotion(string clip, double now)
    {
        petMotion = clip;
        petMotionStart = now;
    }

    private (string, double) MotionFrame(string clip, double elapsed, double now)
    {
        if (clip == HeldClip)
            return (now < dragSwingUntil && pet.Has(dragSwing) ? dragSwing : HeldClip, elapsed);
        // 进食和通知有自己的时间轴，中断后不再续播旧姿势。
        if (stage is Stage.Eating or Stage.Burping || notice?.Clips.Contains(clip) == true)
        {
            ResetPetMotion();
            return (clip, elapsed);
        }
        if (now < poseTransitionEnd)
        {
            double offset = now - poseStart;
            foreach (string part in poseTransition)
            {
                double length = pet.Duration(part);
                if (offset < length)
                    return (part, offset);
                offset -= length;
            }
        }
        if (clip == "idle")
            elapsed = IdleTime(elapsed, now);
        else if (petMotion != "land")
        {
            nextBlink = nextGesture = 0;
            petMotion = null;
        }

        if (petMotion is not null && now - petMotionStart < pet.Duration(petMotion))
            return (petMotion, now - petMotionStart);
        petMotion = null;
        return (clip, elapsed);
    }

    private double IdleTime(double elapsed, double now)
    {
        // 没有独立眨眼和个性动作的形象按原有节奏播放待机，眨眼通常已画在待机帧里。
        if (!pet.Has("blink") && pet.Gestures.Length == 0)
            return elapsed;
        if (nextBlink == 0 || now >= nextBlink)
        {
            if (nextBlink != 0 && petMotion != "land" && pet.Has("blink"))
                PlayPetMotion("blink", now);
            blinkCycleStart = now;
            // 为计时器下次采样留出余量，避免到达上限后再等一帧。
            nextBlink = now + BlinkMinSeconds +
                Random.Shared.NextDouble() * (BlinkMaxSeconds - BlinkMinSeconds - BlinkRestSeconds);
        }
        if (nextGesture == 0 && pet.Gestures.Length > 0)
        {
            pendingGesture = pet.Gestures[Random.Shared.Next(pet.Gestures.Length)];
            nextGesture = NextGestureTime(now);
        }
        // 空档不足就等下次眨眼后再播，保留选好的动作，避免偏向短动作。
        if (stage == Stage.Idle && pendingGesture is not null && now >= nextGesture && petMotion is null &&
            now - blinkCycleStart >= GestureGapSeconds &&
            now + pet.Duration(pendingGesture) + GestureGapSeconds <= nextBlink)
        {
            PlayPetMotion(pendingGesture, now);
            nextGesture = 0;
        }

        // 眼皮帧以待机首帧为底。让呼吸或灯效在眨眼前回到首帧，避免切换时全身跳动。
        double progress = (now - blinkCycleStart) / (nextBlink - blinkCycleStart);
        double idle = pet.Duration("idle");
        int cycles = Math.Max(1, (int)((BlinkMinSeconds + BlinkMaxSeconds) / 2 / idle));
        return progress * cycles * idle + BlinkRestSeconds;
    }

    private static double NextGestureTime(double now) =>
        now + GestureMinSeconds + Random.Shared.NextDouble() * (GestureMaxSeconds - GestureMinSeconds);
}
