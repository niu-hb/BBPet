using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BBPet;

internal sealed class PetCatalog
{
    internal const string DefaultPet = "mecha";
    private const int MaximumFrameRate = 120;
    private static readonly PetRegistration[] Builtins =
    [
        new(DefaultPet, "机甲猫", "Assets/Pets/mecha", true),
        new("fox", "机甲狐", "Assets/Pets/fox", true),
        new("crocodile", "机甲鳄鱼", "Assets/Pets/crocodile", true),
        new("rabbit", "机甲兔", "Assets/Pets/rabbit", true),
        new("panda", "机甲熊猫", "Assets/Pets/panda", true),
        new("tiger", "机甲虎", "Assets/Pets/tiger", true)
    ];
    private readonly Dictionary<string, (PetRegistration Registration, PetFile File)> definitions =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PetDefinition> definitionCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> customSignatures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> reportedErrors = new(StringComparer.OrdinalIgnoreCase);
    private PetDefinition? loaded;
    public static readonly string CustomRoot = Path.Combine(ConfigurationStore.Root, "pets");
    public IReadOnlyList<PetRegistration> Available { get; private set; } = [];

    public void Refresh()
    {
        var available = new List<PetRegistration>();
        foreach (var pet in Builtins)
        {
            // Embedded assets are immutable; only custom files can change.
            if (definitions.TryGetValue(pet.Id, out var entry))
                available.Add(pet with { Name = entry.File.Name });
            else
                Register(pet, available);
        }
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            Directory.CreateDirectory(CustomRoot);
            foreach (string folder in Directory.EnumerateDirectories(CustomRoot).Order(StringComparer.OrdinalIgnoreCase))
            {
                found.Add(Path.GetFileName(folder));
                RefreshCustom(folder, available);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { ConfigurationStore.Log("扫描自定义形象失败", error); }
        foreach (string id in definitions.Where(x => !x.Value.Registration.Builtin && !found.Contains(x.Key))
            .Select(x => x.Key).ToArray())
            ForgetCustom(id);
        Available = available;
    }

    // Automatic rotation refreshes every few seconds. Reuse pets whose files did not change,
    // but retry failed ones because a file may only have been locked for a moment.
    private void RefreshCustom(string folder, List<PetRegistration> available)
    {
        string id = Path.GetFileName(folder);
        string? signature = ReadSignature(folder);
        if (signature is not null && customSignatures.GetValueOrDefault(id) == signature)
        {
            var (registration, file) = definitions[id];
            available.Add(registration with { Name = file.Name });
            return;
        }
        ForgetCustom(id);
        if (Register(new(id, "", folder, false), available) && signature is not null)
            customSignatures[id] = signature;
    }

    private void ForgetCustom(string id)
    {
        customSignatures.Remove(id);
        if (!definitions.TryGetValue(id, out var entry) || entry.Registration.Builtin)
            return;
        definitions.Remove(id);
        definitionCache.Remove(id);
        if (string.Equals(loaded?.Config.Id, id, StringComparison.OrdinalIgnoreCase))
            loaded = null;
    }

    private static string? ReadSignature(string folder)
    {
        try
        {
            return string.Join('\n', new DirectoryInfo(folder).EnumerateFiles().OrderBy(x => x.Name, StringComparer.Ordinal)
                .Select(x => $"{x.Name}|{x.Length}|{x.LastWriteTimeUtc.Ticks}"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return null; } // Registration reports why the folder cannot be read.
    }

    // Rotation repeats the same attempt, which would push everything else out of the log.
    private void LogOnce(string id, string message, Exception error)
    {
        string summary = $"{message} {error.Message}";
        if (reportedErrors.GetValueOrDefault(id) == summary)
            return;
        reportedErrors[id] = summary;
        ConfigurationStore.Log(message, error);
    }

    public PetDefinition GetCurrent(Configuration config)
    {
        if (string.Equals(loaded?.Config.Id, config.CurrentPet, StringComparison.OrdinalIgnoreCase))
            return loaded!;
        if (!definitions.ContainsKey(config.CurrentPet))
        {
            ConfigurationStore.Log($"形象 {config.CurrentPet} 无法加载，使用机甲猫");
            config.CurrentPet = DefaultPet;
        }
        try { return loaded = GetDefinition(definitions[config.CurrentPet]); }
        catch (Exception error) when (config.CurrentPet != DefaultPet && IsAssetError(error))
        {
            ConfigurationStore.Log($"形象 {config.CurrentPet} 的帧解码失败，使用机甲猫", error);
            config.CurrentPet = DefaultPet;
            return loaded = GetDefinition(definitions[DefaultPet]);
        }
    }

    public bool TryGet(string id, out PetDefinition? definition)
    {
        definition = null;
        if (!definitions.TryGetValue(id, out var entry))
            return false;
        try
        {
            definition = loaded = GetDefinition(entry);
            return true;
        }
        catch (Exception error) when (IsAssetError(error))
        {
            LogOnce(id, $"形象 {id} 的帧解码失败", error);
            return false;
        }
    }

    private PetDefinition GetDefinition((PetRegistration Registration, PetFile File) entry)
    {
        if (!definitionCache.TryGetValue(entry.Registration.Id, out var definition))
        {
            definition = LoadDefinition(entry);
            definitionCache.Add(entry.Registration.Id, definition);
        }
        return definition;
    }

    private bool Register(PetRegistration registration, List<PetRegistration> available)
    {
        try
        {
            using var stream = Open(registration, "config.json");
            var config = JsonSerializer.Deserialize<PetFile>(stream, ConfigurationStore.Json) ?? throw new JsonException();
            if (!string.Equals(registration.Id, config.Id, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(config.Name) || config.FrameRate is <= 0 or > MaximumFrameRate ||
                config.Anchor is null || config.ScaleBase <= 0 || !double.IsFinite(config.ScaleBase) ||
                config.Animations is null || new[] { "idle", "eat", "burp" }.Any(x => !config.Animations.ContainsKey(x)))
                throw new JsonException("形象字段无效或目录与 id 不匹配。");

            Size first = ReadSize(registration, config.Animations["idle"]?.Frames?.FirstOrDefault() ?? "");
            if (!IsInsideFrame(config.Anchor, first))
                throw new JsonException("形象锚点超出帧边界。");
            if (config.Mouth is { } mouth && !IsInsideFrame(mouth, first))
                throw new JsonException("进食目标点超出帧边界。");
            if (config.DragPivotX is double pivot && (pivot < 0 || pivot > first.Width))
                throw new JsonException("拖动镜像轴超出帧边界。");
            if (config.EatArrivalFrame is int arrival &&
                (arrival <= 0 || arrival >= (config.Animations["eat"]?.Frames?.Length ?? 0)))
                throw new JsonException("进食抵达帧序号无效。");
            if (FrameFiles(config).Any(file => ReadSize(registration, file) != first))
                throw new JsonException("动画帧尺寸不一致。");

            if (!definitions.TryAdd(registration.Id, (registration, config)))
                throw new JsonException("形象 id 已存在。");
            available.Add(registration with { Name = config.Name });
            reportedErrors.Remove(registration.Id);
            return true;
        }
        catch (Exception error) when (IsAssetError(error))
        {
            LogOnce(registration.Id, $"无法加载形象 {registration.Id}", error);
            return false;
        }
    }

    private static bool IsInsideFrame(PetPoint point, Size frame) =>
        point.X >= 0 && point.X <= frame.Width && point.Y >= 0 && point.Y <= frame.Height;

    private static bool IsAssetError(Exception error) => error is IOException or JsonException or FormatException or
        NotSupportedException or ArgumentException or UnauthorizedAccessException or
        OverflowException or COMException; // WIC reports some damaged images with these types.

    private static IEnumerable<string> FrameFiles(PetFile config) => config.Animations.Values
        .SelectMany(animation => animation?.Frames is { Length: > 0 } frames &&
            animation.FrameRate is null or (> 0 and <= MaximumFrameRate)
            ? frames : throw new JsonException("动画帧或帧率无效。"))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    private static PetDefinition LoadDefinition((PetRegistration Registration, PetFile File) entry)
    {
        var images = FrameFiles(entry.File).ToDictionary(file => file,
            file => LoadFrame(entry.Registration, file), StringComparer.OrdinalIgnoreCase);
        var animations = entry.File.Animations;
        var idle = animations["idle"];
        var restingFrames = animations.Where(x => x.Key != "walk")
            .SelectMany(x => x.Value.Frames).Distinct(StringComparer.OrdinalIgnoreCase);
        var walking = animations.GetValueOrDefault("walk", idle);
        return new(entry.File, images, ReadVisibleBounds(restingFrames.Select(file => images[file])),
            ReadVisibleBounds(walking.Frames.Distinct(StringComparer.OrdinalIgnoreCase).Select(file => images[file])),
            LoadTrayImage(entry.Registration, images[idle.Frames[0]]));
    }

    private static BitmapSource LoadTrayImage(PetRegistration registration, BitmapSource idle)
    {
        const string TrayImage = "tray.png";
        if (registration.Builtin || File.Exists(Path.Combine(registration.Path, TrayImage)))
        {
            try { return LoadFrame(registration, TrayImage); }
            catch (Exception error) when (IsAssetError(error))
            { ConfigurationStore.Log($"形象 {registration.Id} 的托盘图标无法加载，使用待机帧", error); }
        }

        Rect visible = ReadVisibleBounds([idle]);
        var cropped = new CroppedBitmap(idle, new Int32Rect((int)visible.X, (int)visible.Y,
            (int)visible.Width, (int)visible.Height));
        cropped.Freeze();
        return cropped;
    }

    private static Rect ReadVisibleBounds(IEnumerable<BitmapSource> frames)
    {
        var first = frames.First();
        int width = first.PixelWidth;
        int height = first.PixelHeight;
        const int BytesPerPixel = 4;
        int stride = checked(width * BytesPerPixel);
        var pixels = new byte[checked(stride * height)];
        int left = width, top = height, right = -1, bottom = -1;
        // Use every frame so the window stays the same size during an animation.
        foreach (var frame in frames)
        {
            BitmapSource bitmap = frame.Format == PixelFormats.Bgra32 ? frame
                : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            bitmap.CopyPixels(pixels, stride, 0);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pixels[y * stride + x * BytesPerPixel + BytesPerPixel - 1] == 0)
                        continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }
        }
        return right < 0 ? new Rect(0, 0, width, height) : new Rect(left, top, right - left + 1, bottom - top + 1);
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
internal sealed record PetAnimation(string[] Frames, bool Loop, int? FrameRate = null);
internal sealed record PetFile(string Id, string Name, int FrameRate, PetPoint Anchor, double ScaleBase,
    Dictionary<string, PetAnimation> Animations, PetPoint? Mouth = null, int? EatArrivalFrame = null,
    double? DragPivotX = null);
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
