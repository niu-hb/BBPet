using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace BBPet;

internal sealed class PetCatalog
{
    private const string DefaultPet = "cat";
    private static readonly PetRegistration[] Builtins =
    [
        new(DefaultPet, "橘猫", "Assets/Pets/cat", true),
        new("mouse", "仓鼠", "Assets/Pets/mouse", true)
    ];
    private readonly Dictionary<string, (PetRegistration Registration, PetFile File)> definitions =
        new(StringComparer.OrdinalIgnoreCase);
    private PetDefinition? loaded;
    public static readonly string CustomRoot = Path.Combine(ConfigurationStore.Root, "pets");
    public IReadOnlyList<PetRegistration> Available { get; private set; } = [];

    public void Refresh(Configuration config)
    {
        if (!Builtins.Any(x => x.Id == loaded?.Config.Id))
            loaded = null;
        definitions.Clear();
        var available = new List<PetRegistration>();
        foreach (var pet in Builtins)
            Register(pet, available);
        try
        {
            Directory.CreateDirectory(CustomRoot);
            foreach (string folder in Directory.EnumerateDirectories(CustomRoot).Order(StringComparer.OrdinalIgnoreCase))
                Register(new(Path.GetFileName(folder), "", folder, false), available);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { ConfigurationStore.Log("扫描自定义形象失败", error); }
        Available = available;
        config.Pets = [.. available];
        if (!definitions.ContainsKey(config.CurrentPet))
        {
            ConfigurationStore.Log("当前形象无法加载，使用橘猫");
            config.CurrentPet = DefaultPet;
        }
    }

    public PetDefinition GetCurrent(Configuration config)
    {
        if (string.Equals(loaded?.Config.Id, config.CurrentPet, StringComparison.OrdinalIgnoreCase))
            return loaded!;
        try { return loaded = LoadDefinition(definitions[config.CurrentPet]); }
        catch (Exception error) when (config.CurrentPet != DefaultPet && IsAssetError(error))
        {
            ConfigurationStore.Log($"形象 {config.CurrentPet} 的帧解码失败，使用橘猫", error);
            config.CurrentPet = DefaultPet;
            return loaded = LoadDefinition(definitions[DefaultPet]);
        }
    }

    private void Register(PetRegistration registration, List<PetRegistration> available)
    {
        try
        {
            using var stream = Open(registration, "config.json");
            var config = JsonSerializer.Deserialize<PetFile>(stream, ConfigurationStore.Json) ?? throw new JsonException();
            if (!string.Equals(registration.Id, config.Id, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(config.Name) || config.FrameRate is <= 0 or > 120 ||
                config.Anchor is null || config.ScaleBase <= 0 || !double.IsFinite(config.ScaleBase) ||
                config.Animations is null || new[] { "idle", "eat", "burp" }.Any(x => !config.Animations.ContainsKey(x)))
                throw new JsonException("形象字段无效或目录与 id 不匹配。");

            Size first = ReadSize(registration, config.Animations["idle"]?.Frames?.FirstOrDefault() ?? "");
            if (config.Anchor.X < 0 || config.Anchor.Y < 0 ||
                config.Anchor.X > first.Width || config.Anchor.Y > first.Height ||
                FrameFiles(config).Any(file => ReadSize(registration, file) != first))
                throw new JsonException("帧尺寸或锚点无效。");

            if (!definitions.TryAdd(registration.Id, (registration, config)))
                throw new JsonException("形象 id 已存在。");
            available.Add(registration with { Name = config.Name });
        }
        catch (Exception error) when (IsAssetError(error))
        { ConfigurationStore.Log($"无法加载形象 {registration.Id}", error); }
    }

    private static bool IsAssetError(Exception error) => error is IOException or JsonException or FormatException or
        NotSupportedException or ArgumentException or UnauthorizedAccessException;

    private static IEnumerable<string> FrameFiles(PetFile config) => config.Animations.Values
        .SelectMany(animation => animation?.Frames is { Length: > 0 } frames
            ? frames : throw new JsonException("动画无帧。"))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private static PetDefinition LoadDefinition((PetRegistration Registration, PetFile File) entry)
    {
        var images = FrameFiles(entry.File).ToDictionary(file => file,
            file => LoadFrame(entry.Registration, file), StringComparer.OrdinalIgnoreCase);
        return new(entry.File, images);
    }

    private static Size ReadSize(PetRegistration registration, string file)
    {
        using var stream = OpenPng(registration, file);
        var frame = Decode(stream, BitmapCacheOption.None);
        return new Size(frame.PixelWidth, frame.PixelHeight);
    }

    private static BitmapSource LoadFrame(PetRegistration registration, string file)
    {
        using var stream = OpenPng(registration, file);
        var frame = Decode(stream, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private static BitmapFrame Decode(Stream stream, BitmapCacheOption cache) =>
        new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, cache).Frames[0];

    private static Stream OpenPng(PetRegistration registration, string file)
    {
        if (string.IsNullOrWhiteSpace(file) || Path.GetFileName(file) != file ||
            !Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new JsonException("帧必须是形象目录中的 PNG 文件。");
        return Open(registration, file);
    }

    private static Stream Open(PetRegistration pet, string file) => pet.Builtin
        ? Assembly.GetExecutingAssembly().GetManifestResourceStream($"BBPet.{pet.Path.Replace('/', '.')}.{file}")
            ?? throw new FileNotFoundException($"内置形象资源缺失 {pet.Id}/{file}")
        : File.OpenRead(Path.Combine(pet.Path, file));
}

internal sealed record PetPoint(double X, double Y);
internal sealed record PetAnimation(string[] Frames, bool Loop);
internal sealed record PetFile(string Id, string Name, int FrameRate, PetPoint Anchor, double ScaleBase,
    Dictionary<string, PetAnimation> Animations);
internal sealed record PetDefinition(PetFile Config, Dictionary<string, BitmapSource> Images)
{
    public BitmapSource Frame(string animation, double seconds)
    {
        if (!Config.Animations.TryGetValue(animation, out var sequence))
            sequence = Config.Animations["idle"];
        long index = (long)(Math.Max(0, seconds) * Config.FrameRate);
        return Images[sequence.Frames[sequence.Loop ? (int)(index % sequence.Frames.Length) :
            (int)Math.Min(sequence.Frames.Length - 1, index)]];
    }

    public Vector Offset(BitmapSource frame, double height) =>
        new(Config.Anchor.X * height / frame.PixelHeight, Config.Anchor.Y * height / frame.PixelHeight);

    public double Duration(string animation) => (double)Config.Animations[animation].Frames.Length / Config.FrameRate;
}
