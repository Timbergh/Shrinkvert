namespace Shrinkvert.Core;

public enum FileKind { Video, Audio, Image }

public sealed record Format(string Id, string Name, FileKind Kind)
{
    public string Extension => "." + Id;
}

public static class Formats
{
    public static readonly Format Mp4 = new("mp4", "MP4", FileKind.Video);
    public static readonly Format WebM = new("webm", "WebM", FileKind.Video);
    public static readonly Format Mkv = new("mkv", "MKV", FileKind.Video);
    public static readonly Format Mov = new("mov", "MOV", FileKind.Video);
    public static readonly Format Avi = new("avi", "AVI", FileKind.Video);

    public static readonly Format Mp3 = new("mp3", "MP3", FileKind.Audio);
    public static readonly Format Wav = new("wav", "WAV", FileKind.Audio);
    public static readonly Format Flac = new("flac", "FLAC", FileKind.Audio);
    public static readonly Format M4a = new("m4a", "M4A", FileKind.Audio);
    public static readonly Format Ogg = new("ogg", "OGG", FileKind.Audio);
    public static readonly Format Opus = new("opus", "Opus", FileKind.Audio);

    public static readonly Format Jpg = new("jpg", "JPG", FileKind.Image);
    public static readonly Format Png = new("png", "PNG", FileKind.Image);
    public static readonly Format WebP = new("webp", "WebP", FileKind.Image);
    public static readonly Format Avif = new("avif", "AVIF", FileKind.Image);
    public static readonly Format Gif = new("gif", "GIF", FileKind.Image);
    public static readonly Format Bmp = new("bmp", "BMP", FileKind.Image);
    public static readonly Format Tiff = new("tiff", "TIFF", FileKind.Image);
    public static readonly Format Ico = new("ico", "ICO", FileKind.Image);

    static readonly Dictionary<FileKind, (Format[] Common, Format[] More)> Targets = new()
    {
        [FileKind.Video] = ([Mp4, WebM, Mkv, Mov, Gif, Mp3, Wav], [Avi, M4a, Flac, Ogg, Opus]),
        [FileKind.Audio] = ([Mp3, Wav, Flac, M4a, Ogg], [Opus]),
        [FileKind.Image] = ([Jpg, Png, WebP, Avif, Gif], [Bmp, Tiff, Ico]),
    };

    static readonly Dictionary<string, FileKind> Inputs = new(StringComparer.OrdinalIgnoreCase);

    static readonly Dictionary<string, Format> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpeg"] = Jpg,
        [".tif"] = Tiff,
    };

    static readonly Dictionary<string, Format> ById;

    static Formats()
    {
        // .ts is left out because it is far more often TypeScript than MPEG transport stream.
        Add(FileKind.Video, "mp4 m4v mkv mov avi webm wmv flv mpg mpeg mts m2ts 3gp");
        Add(FileKind.Audio, "mp3 wav flac m4a aac ogg opus wma aiff aif");
        Add(FileKind.Image, "jpg jpeg png webp avif gif bmp tif tiff heic heif ico jxl");
        ById = Targets.Values.SelectMany(t => t.Common.Concat(t.More)).Distinct().ToDictionary(f => f.Id);

        static void Add(FileKind kind, string extensions)
        {
            foreach (var extension in extensions.Split(' ')) Inputs["." + extension] = kind;
        }
    }

    public static IReadOnlyCollection<string> InputExtensions => Inputs.Keys;

    public static FileKind? KindOf(string path) =>
        Inputs.TryGetValue(Path.GetExtension(path), out var kind) ? kind : null;

    public static Format? Find(string id) => ById.GetValueOrDefault(id.ToLowerInvariant());

    public static Format? FormatOf(string path)
    {
        var extension = Path.GetExtension(path);
        return Aliases.GetValueOrDefault(extension) ?? Find(extension.TrimStart('.'));
    }

    public static IReadOnlyList<Format> CommonTargets(string path) => TargetsFor(path, includeMore: false);

    public static IReadOnlyList<Format> AllTargets(string path) => TargetsFor(path, includeMore: true);

    static List<Format> TargetsFor(string path, bool includeMore)
    {
        if (KindOf(path) is not { } kind) return [];
        var (common, more) = Targets[kind];
        var own = FormatOf(path);
        return (includeMore ? common.Concat(more) : common).Where(f => f != own).ToList();
    }

    public static IReadOnlyList<long> SizePresets(FileKind kind) => kind switch
    {
        FileKind.Video => [10_000_000, 20_000_000, 25_000_000, 50_000_000],
        FileKind.Audio => [5_000_000, 10_000_000, 20_000_000],
        _ => [500_000, 1_000_000, 2_000_000],
    };
}
