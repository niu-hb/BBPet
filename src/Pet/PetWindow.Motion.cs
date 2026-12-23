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
        // Turn only after a longer movement, so that a trembling hand does not flip the whole image back and forth.
        bool turn = dragMirrorOffset.HasValue && (delta < 0) != FacingRight;
        if (Math.Abs(delta) < (turn ? DragTurnDistance : DragSwingThreshold))
            return false;
        lastDragX = x;
        dragSwing = dragMirrorOffset.HasValue || delta > 0 ? "swingLeft" : "swingRight";
        dragSwingUntil = Now + DragSwingSeconds;
        if (!turn || dragMirrorOffset is not double offset || stage is Stage.Eating or Stage.Burping)
            return false;

        // WPF mirrors around the feet. Compensate twice the offset of the head to keep it under the pointer.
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
        // Meals and notices have their own timeline. Do not resume an interrupted motion afterwards.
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
        // Pets without separate blinks and gestures usually blink in their idle frames, so keep their rhythm.
        if (!pet.Has("blink") && pet.Gestures.Length == 0)
            return elapsed;
        if (nextBlink == 0 || now >= nextBlink)
        {
            if (nextBlink != 0 && petMotion != "land" && pet.Has("blink"))
                PlayPetMotion("blink", now);
            blinkCycleStart = now;
            // Leave room for the next timer sample, so that a blink is not a frame late at the upper limit.
            nextBlink = now + BlinkMinSeconds +
                Random.Shared.NextDouble() * (BlinkMaxSeconds - BlinkMinSeconds - BlinkRestSeconds);
        }
        if (nextGesture == 0 && pet.Gestures.Length > 0)
        {
            pendingGesture = pet.Gestures[Random.Shared.Next(pet.Gestures.Length)];
            nextGesture = NextGestureTime(now);
        }
        // If the gap is too short, keep the chosen gesture for after the next blink. Choosing again would favor short ones.
        if (stage == Stage.Idle && pendingGesture is not null && now >= nextGesture && petMotion is null &&
            now - blinkCycleStart >= GestureGapSeconds &&
            now + pet.Duration(pendingGesture) + GestureGapSeconds <= nextBlink)
        {
            PlayPetMotion(pendingGesture, now);
            nextGesture = 0;
        }

        // The blink is drawn on the first idle frame. Return to that frame before a blink, or the whole body would jump.
        double progress = (now - blinkCycleStart) / (nextBlink - blinkCycleStart);
        double idle = pet.Duration("idle");
        int cycles = Math.Max(1, (int)((BlinkMinSeconds + BlinkMaxSeconds) / 2 / idle));
        return progress * cycles * idle + BlinkRestSeconds;
    }

    private static double NextGestureTime(double now) =>
        now + GestureMinSeconds + Random.Shared.NextDouble() * (GestureMaxSeconds - GestureMinSeconds);
}
