namespace Shrinkvert.Core;

public sealed class ConversionException(string message, Exception? inner = null) : Exception(message, inner);

/// <param name="Target">Null to let the compressor pick a format.</param>
public sealed record ConversionRequest(string Path, Format? Target = null, long? MaxBytes = null);

public sealed record ConversionProgress(string Status, double? Fraction = null);

/// <param name="OutputPath">Null when the source already fits the requested size.</param>
public sealed record ConversionResult(string? OutputPath, long OriginalBytes, long OutputBytes);

public sealed class ConversionService(FfmpegProvider ffmpegProvider)
{
    readonly MediaConverter _media = new(ffmpegProvider);

    public async Task<ConversionResult> RunAsync(
        ConversionRequest request, IProgress<ConversionProgress>? progress = null, CancellationToken ct = default)
    {
        var source = Path.GetFullPath(request.Path);
        if (!File.Exists(source)) throw new ConversionException("File not found");
        if (Formats.KindOf(source) is not { } kind) throw new ConversionException("File type not supported");
        var originalBytes = new FileInfo(source).Length;

        if (request.MaxBytes <= 0) throw new ConversionException("Enter a size greater than 0");
        if (request.Target is { } requested && !Formats.AllTargets(source).Contains(requested))
            throw new ConversionException(Formats.FormatOf(source) == requested
                ? $"Already {requested.Name}"
                : $"Can't convert this file to {requested.Name}");

        var fits = request.MaxBytes is not { } limit || originalBytes <= limit;
        if (request.Target is null && fits) return new(null, originalBytes, originalBytes);
        var target = request.Target ?? CompressionFormat(source, kind);

        using var output = new PendingOutput(source, target.Extension, request.Target is null ? " (compressed)" : "");
        var isLosslessAudio = target == Formats.Wav || target == Formats.Flac;
        if (fits || isLosslessAudio)
        {
            await ConvertAsync(source, output.TempPath, kind, target, progress, ct);
            fits = request.MaxBytes is not { } max || new FileInfo(output.TempPath).Length <= max;
            if (!fits && isLosslessAudio)
                throw new ConversionException($"{target.Name} can't get this small. Try MP3, M4A or Opus.");
        }
        if (!fits) await CompressAsync(source, output.TempPath, kind, target, request.MaxBytes!.Value, progress, ct);

        ct.ThrowIfCancellationRequested();
        var finalPath = output.Commit();
        return new(finalPath, originalBytes, new FileInfo(finalPath).Length);
    }

    Task ConvertAsync(string source, string output, FileKind kind, Format target,
        IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new("Converting"));
        return kind == FileKind.Image
            ? Task.Run(() => ImageConverter.Convert(source, output, target, ct), ct)
            : _media.ConvertAsync(source, output, target, progress, ct);
    }

    Task CompressAsync(string source, string output, FileKind kind, Format target, long maxBytes,
        IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new("Compressing"));
        return kind == FileKind.Image ? Task.Run(() => ImageConverter.Compress(source, output, target, maxBytes, ct), ct)
            : target == Formats.Gif ? _media.CompressGifAsync(source, output, maxBytes, progress, ct)
            : target.Kind == FileKind.Audio ? _media.CompressAudioAsync(source, output, target, maxBytes, progress, ct)
            : _media.CompressVideoAsync(source, output, target, maxBytes, progress, ct);
    }

    static Format CompressionFormat(string source, FileKind kind)
    {
        var own = Formats.FormatOf(source);
        return kind switch
        {
            FileKind.Video => Formats.Mp4,
            FileKind.Audio when own == Formats.Mp3 || own == Formats.M4a || own == Formats.Opus => own!,
            FileKind.Audio => own == Formats.Ogg ? Formats.Opus : Formats.Mp3,
            _ when own == Formats.Jpg || own == Formats.WebP || own == Formats.Avif || own == Formats.Gif => own!,
            _ => Path.GetExtension(source).ToLowerInvariant() is ".heic" or ".heif" ? Formats.Jpg : Formats.WebP,
        };
    }
}
