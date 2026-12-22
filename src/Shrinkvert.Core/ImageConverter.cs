using ImageMagick;

namespace Shrinkvert.Core;

static class ImageConverter
{
    const uint MinQuality = 40;
    const uint MaxQuality = 92;
    const uint MaxIconSize = 256;

    static readonly double[] Scales = [1, 0.85, 0.7, 0.55, 0.45, 0.35, 0.25, 0.18, 0.12];

    public static void Convert(string source, string output, Format target, CancellationToken ct) => Guard(() =>
    {
        using var frames = Load(source, target);
        ct.ThrowIfCancellationRequested();
        var quality = target == Formats.Avif ? 75u : target == Formats.WebP ? 90u : MaxQuality;
        File.WriteAllBytes(output, Encode(frames, target, quality));
    });

    public static void Compress(string source, string output, Format target, long maxBytes, CancellationToken ct) => Guard(() =>
    {
        using var original = Load(source, target);
        var smallest = long.MaxValue;
        foreach (var scale in Scales)
        {
            using var frames = Resized(original, scale);
            var best = TryEncode(MinQuality);
            if (best is null) continue;

            if (target == Formats.Jpg || target == Formats.WebP || target == Formats.Avif)
            {
                uint low = MinQuality + 1, high = MaxQuality;
                while (low <= high)
                {
                    var middle = (low + high) / 2;
                    if (TryEncode(middle) is { } better)
                    {
                        best = better;
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle - 1;
                    }
                }
            }
            File.WriteAllBytes(output, best);
            return;

            byte[]? TryEncode(uint quality)
            {
                ct.ThrowIfCancellationRequested();
                var bytes = Encode(frames, target, quality);
                smallest = Math.Min(smallest, bytes.LongLength);
                return bytes.LongLength <= maxBytes ? bytes : null;
            }
        }
        throw new ConversionException($"Can't get this small. Try {FileSize.Format(smallest + smallest / 20)} or more.");
    });

    static MagickImageCollection Load(string source, Format target)
    {
        var frames = new MagickImageCollection(source);
        var keepAnimation = frames.Count > 1
            && Formats.FormatOf(source) is { } own && (own == Formats.Gif || own == Formats.WebP)
            && (target == Formats.Gif || target == Formats.WebP);
        if (keepAnimation)
        {
            frames.Coalesce();
        }
        else
        {
            var main = Path.GetExtension(source).Equals(".ico", StringComparison.OrdinalIgnoreCase)
                ? frames.MaxBy(f => f.Width * f.Height)!
                : frames[0];
            foreach (var extra in frames.Where(f => f != main).ToList())
            {
                frames.Remove(extra);
                extra.Dispose();
            }
        }

        foreach (var frame in frames)
        {
            frame.AutoOrient();
            if (target == Formats.Ico && (frame.Width > MaxIconSize || frame.Height > MaxIconSize))
                frame.Resize(MaxIconSize, MaxIconSize);
            if (frame.ColorSpace == ColorSpace.CMYK && !frame.TransformColorSpace(ColorProfiles.USWebCoatedSWOP, ColorProfiles.SRGB))
                frame.ColorSpace = ColorSpace.sRGB;
            if (target == Formats.Jpg && frame.HasAlpha)
            {
                frame.BackgroundColor = MagickColors.White;
                frame.Alpha(AlphaAction.Remove);
            }
        }
        return frames;
    }

    static MagickImageCollection Resized(MagickImageCollection original, double scale)
    {
        var frames = new MagickImageCollection(original.Select(f => f.Clone()));
        if (scale < 1)
            foreach (var frame in frames)
            {
                frame.Resize(Math.Max(1, (uint)(frame.Width * scale)), Math.Max(1, (uint)(frame.Height * scale)));
                frame.ResetPage();
            }
        return frames;
    }

    static byte[] Encode(MagickImageCollection frames, Format target, uint quality)
    {
        var format = target.Id switch
        {
            "jpg" => MagickFormat.Jpeg,
            "png" => MagickFormat.Png,
            "webp" => MagickFormat.WebP,
            "avif" => MagickFormat.Avif,
            "gif" => MagickFormat.Gif,
            "bmp" => MagickFormat.Bmp,
            "tiff" => MagickFormat.Tiff,
            "ico" => MagickFormat.Ico,
            _ => throw new ConversionException($"Can't convert this file to {target.Name}"),
        };

        if (frames.Count == 1)
        {
            using var image = frames[0].Clone();
            // PNG reads this value as a compression level and filter, not as visual quality.
            if (format != MagickFormat.Png) image.Quality = quality;
            if (format == MagickFormat.Tiff) image.Settings.Compression = CompressionMethod.LZW;
            return image.ToByteArray(format);
        }

        using var copy = new MagickImageCollection(frames.Select(f => f.Clone()));
        foreach (var frame in copy) frame.Quality = quality;
        if (format == MagickFormat.Gif) copy.OptimizePlus();
        return copy.ToByteArray(format);
    }

    static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (MagickException e)
        {
            throw new ConversionException("This file couldn't be converted", e);
        }
        catch (IOException e)
        {
            throw new ConversionException("Couldn't read or save the file", e);
        }
    }
}
