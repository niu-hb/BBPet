namespace BBPet;

// Limits the frame rate and lowers it when the computer cannot keep up.
internal sealed class FrameClock
{
    private const double SampleSeconds = 2;
    private const double DownRatio = 0.8;
    private const double UpRatio = 0.95;
    private const int DownSamplesRequired = 2;
    private const int UpSamplesRequired = 5;
    private const double CooldownSeconds = 30;
    private const double RenderJitterSeconds = 0.001;

    private FrameSettings settings = new();
    private int target;
    private double sampleStart;
    private double nextFrame;
    private double cooldownUntil;
    private int rendered;
    private int slowSamples;
    private int fastSamples;

    public void Reset(FrameSettings options, double now)
    {
        settings = options;
        target = options.Mode == FrameMode.Adaptive ? options.AdaptiveCeiling : options.FixedValue;
        sampleStart = nextFrame = now;
        cooldownUntil = 0;
        rendered = slowSamples = fastSamples = 0;
    }

    public bool ShouldRender(double now)
    {
        if (settings.Mode == FrameMode.Adaptive && now - sampleStart >= SampleSeconds)
            Adapt(now);
        // Advance the deadline on an absolute cadence so a 60 Hz display can reach 45 fps.
        double due = now + RenderJitterSeconds;
        if (due < nextFrame)
            return false;
        double period = 1d / target;
        nextFrame += (Math.Floor((due - nextFrame) / period) + 1) * period;
        rendered++;
        return true;
    }

    private void Adapt(double now)
    {
        double actual = rendered / (now - sampleStart);
        sampleStart = now;
        rendered = 0;
        if (now < cooldownUntil)
            return;

        slowSamples = actual < target * DownRatio ? slowSamples + 1 : 0;
        fastSamples = actual > target * UpRatio ? fastSamples + 1 : 0;
        int index = Array.IndexOf(FrameSettings.Rates, target);
        int step = slowSamples >= DownSamplesRequired && target > settings.AdaptiveFloor ? -1 :
            fastSamples >= UpSamplesRequired && target < settings.AdaptiveCeiling ? 1 : 0;
        if (step == 0)
            return;
        target = FrameSettings.Rates[index + step];
        cooldownUntil = now + CooldownSeconds;
        slowSamples = fastSamples = 0;
        nextFrame = now;
    }
}
