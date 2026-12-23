using System.Windows;
using System.Windows.Media.Imaging;

namespace BBPet;

internal sealed record PetRegistration(string Id, string Name, string Path, bool Builtin);

// The content of a pet's config.json.
internal sealed record PetPoint(double X, double Y);
internal sealed record PetAnimation(string[] Frames, bool Loop, int? FrameRate = null);
internal sealed record PetFile(string Id, string Name, int FrameRate, PetPoint Anchor, double ScaleBase,
    Dictionary<string, PetAnimation> Animations, PetPoint? Mouth = null, int? EatArrivalFrame = null,
    double? DragPivotX = null);

// A pet with its loaded images.
internal sealed record PetDefinition(PetFile Config, Dictionary<string, BitmapSource> Images, Rect VisibleBounds,
    Rect WalkVisibleBounds, BitmapSource TrayImage)
{
    public string[] Gestures { get; } = Config.Animations.Keys
        .Where(name => name.StartsWith("gesture-", StringComparison.Ordinal)).ToArray();

    public bool Has(string animation) => Config.Animations.ContainsKey(animation);

    public BitmapSource Frame(string animation, double seconds)
    {
        if (!Config.Animations.TryGetValue(animation, out var sequence))
            sequence = Config.Animations["idle"];
        long index = (long)(Math.Max(0, seconds) * PlaybackRate(sequence));
        return Images[sequence.Frames[sequence.Loop ? (int)(index % sequence.Frames.Length) :
            (int)Math.Min(sequence.Frames.Length - 1, index)]];
    }

    public Vector Offset(BitmapSource frame, double height) =>
        new(Config.Anchor.X * height / frame.PixelHeight, Config.Anchor.Y * height / frame.PixelHeight);

    public double Duration(string animation)
    {
        var sequence = Config.Animations[animation];
        return (double)sequence.Frames.Length / PlaybackRate(sequence);
    }

    public double EatArrivalSeconds(double duration) => Config.EatArrivalFrame is int frame
        ? (double)frame / PlaybackRate(Config.Animations["eat"])
        : duration;

    public int MaximumPlaybackRate => Config.Animations.Values.Max(PlaybackRate);

    private int PlaybackRate(PetAnimation animation) => animation.FrameRate ?? Config.FrameRate;
}
