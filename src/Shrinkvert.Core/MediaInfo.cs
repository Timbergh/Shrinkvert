using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Shrinkvert.Core;

sealed record VideoStream(string Codec, int Width, int Height, double FrameRate, bool IsHdr, bool IsInterlaced);
sealed record AudioStream(string Codec, int Channels, int BitDepth);
sealed record SubtitleStream(int Index, string Codec)
{
    public bool IsText => Codec is "subrip" or "ass" or "ssa" or "mov_text" or "webvtt" or "text";
}

sealed record MediaInfo(
    TimeSpan? Duration, VideoStream? Video, bool HasCoverArt,
    IReadOnlyList<AudioStream> Audio, IReadOnlyList<SubtitleStream> Subtitles)
{
    public static async Task<MediaInfo> ReadAsync(string ffprobe, string path, CancellationToken ct)
    {
        var json = new StringBuilder();
        var (exitCode, error) = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path],
            line => json.AppendLine(line), ct);
        if (exitCode != 0)
            throw new ConversionException("This file is damaged or can't be read", new InvalidDataException(error));

        using var document = JsonDocument.Parse(json.ToString());
        var root = document.RootElement;
        VideoStream? video = null;
        var hasCoverArt = false;
        var audio = new List<AudioStream>();
        var subtitles = new List<SubtitleStream>();

        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var codec = Text(stream, "codec_name") ?? "";
            switch (Text(stream, "codec_type"))
            {
                case "video" when IsAttachedPicture(stream):
                    hasCoverArt |= codec is "mjpeg" or "png";
                    break;
                case "video":
                    video ??= new(codec, Int(stream, "width"), Int(stream, "height"),
                        Rate(Text(stream, "avg_frame_rate")),
                        Text(stream, "color_transfer") is "smpte2084" or "arib-std-b67",
                        Text(stream, "field_order") is "tt" or "bb" or "tb" or "bt");
                    break;
                case "audio":
                    audio.Add(new(codec, Int(stream, "channels"),
                        Math.Max(Int(stream, "bits_per_raw_sample"), Int(stream, "bits_per_sample"))));
                    break;
                case "subtitle":
                    subtitles.Add(new(Int(stream, "index"), codec));
                    break;
            }
        }

        var seconds = Number(Text(root.GetProperty("format"), "duration"));
        return new(seconds > 0 ? TimeSpan.FromSeconds(seconds) : null, video, hasCoverArt, audio, subtitles);
    }

    static bool IsAttachedPicture(JsonElement stream) =>
        stream.TryGetProperty("disposition", out var disposition) && Int(disposition, "attached_pic") == 1;

    static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : null;

    static int Int(JsonElement element, string name) => (int)Number(Text(element, name));

    static double Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

    static double Rate(string? text)
    {
        var parts = (text ?? "").Split('/');
        return parts.Length == 2 && Number(parts[1]) > 0 ? Number(parts[0]) / Number(parts[1]) : 0;
    }
}
