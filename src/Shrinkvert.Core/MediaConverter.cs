using System.Globalization;

namespace Shrinkvert.Core;

sealed class MediaConverter(FfmpegProvider provider)
{
    const int MinVideoBitrate = 80_000;
    const int MinAudioBitrate = 32_000;
    const double MinBitsPerPixel = 0.05;
    const double ContainerMargin = 0.97;
    const int MaxAttempts = 4;
    const int MaxGifWidth = 640;

    static readonly int[] Mp3Bitrates =
        [32_000, 40_000, 48_000, 56_000, 64_000, 80_000, 96_000, 112_000, 128_000, 160_000, 192_000, 224_000, 256_000, 320_000];

    sealed class FfmpegException(string error) : Exception(error);

    public async Task ConvertAsync(
        string source, string output, Format target, IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        var tools = await provider.GetAsync(progress, ct);
        progress?.Report(new("Converting", 0));
        var info = await MediaInfo.ReadAsync(tools.Ffprobe, source, ct);
        RequireStream(info, target.Kind);

        var report = Reporter(progress, "Converting", 0, 1);
        try
        {
            await RunAsync(tools, Arguments(copyStreams: true), info.Duration, report, ct);
        }
        catch (FfmpegException)
        {
            // Some streams can be decoded but not remuxed, e.g. when timestamps are missing.
            await RunOrFailAsync(tools, Arguments(copyStreams: false), info.Duration, report, ct);
        }

        IEnumerable<string> Arguments(bool copyStreams)
        {
            string[] encoding =
                target == Formats.Gif ? GifArguments(info, MaxGifWidth)
                : target.Kind == FileKind.Audio ? AudioArguments(source, info, target, copyStreams)
                : VideoArguments(info, target, copyStreams);
            return ["-i", source, .. encoding, output];
        }
    }

    public async Task CompressVideoAsync(
        string source, string output, Format target, long maxBytes, IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        var tools = await provider.GetAsync(progress, ct);
        progress?.Report(new("Compressing", 0));
        var info = await MediaInfo.ReadAsync(tools.Ffprobe, source, ct);
        RequireStream(info, FileKind.Video);
        var video = info.Video!;
        var hasAudio = info.Audio.Count > 0;
        var duration = await DurationAsync(tools, source, info, ct);

        var minBitrate = MinVideoBitrate + (hasAudio ? MinAudioBitrate : 0);
        string[] codec =
            target == Formats.WebM ? ["-c:v", "libvpx-vp9", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4"]
            : target == Formats.Avi ? ["-c:v", "mpeg4", "-vtag", "xvid"]
            : ["-c:v", "libx264", "-preset", "medium"];
        var audioCodec = target == Formats.WebM ? "libopus" : target == Formats.Avi ? "libmp3lame" : "aac";
        string[] container = target == Formats.Mp4 || target == Formats.Mov ? ["-movflags", "+faststart"] : [];
        var logDirectory = Directory.CreateTempSubdirectory("Shrinkvert-");
        try
        {
            var bitrate = maxBytes * 8 * ContainerMargin / duration.TotalSeconds;
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                if (bitrate < minBitrate) break;
                var audioBitrate = hasAudio ? (int)Math.Clamp(bitrate * 0.12, MinAudioBitrate, 128_000) : 0;
                if (hasAudio && target == Formats.Avi) audioBitrate = Mp3Bitrates.Last(b => b <= audioBitrate);
                var videoBitrate = (int)Math.Min(bitrate - audioBitrate, 100_000_000);

                var frameRate = video.FrameRate is > 0 and < 1000 ? video.FrameRate : 30;
                var limitFrameRate = frameRate > 31 && Scale(video, videoBitrate, frameRate) < 1;
                if (limitFrameRate) frameRate = 30;
                var scale = Scale(video, videoBitrate, frameRate);

                string[] encoding =
                [
                    "-i", source, "-map", "0:V:0", "-vf", VideoFilter(video, scale, limitFrameRate ? 30 : null),
                    .. codec, "-b:v", Text(videoBitrate),
                    "-passlogfile", Path.Combine(logDirectory.FullName, "pass" + attempt),
                ];
                await RunOrFailAsync(tools, [.. encoding, "-pass", "1", "-an", "-f", "null", "NUL"],
                    duration, Reporter(progress, "Compressing", 0, 0.4), ct);
                string[] audio = hasAudio
                    ? ["-map", "0:a:0", "-c:a", audioCodec, "-b:a", Text(audioBitrate), "-ac", audioBitrate < 48_000 ? "1" : "2"]
                    : [];
                await RunOrFailAsync(tools, [.. encoding, "-pass", "2", .. audio, .. container, output],
                    duration, Reporter(progress, "Compressing", 0.4, 0.6), ct);

                var size = new FileInfo(output).Length;
                if (size <= maxBytes) return;
                bitrate *= (double)maxBytes / size * ContainerMargin;
            }
        }
        finally
        {
            try
            {
                logDirectory.Delete(recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        throw TooSmall(minBitrate, duration);
    }

    public async Task CompressGifAsync(
        string source, string output, long maxBytes, IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        const double minWidth = 120;
        var tools = await provider.GetAsync(progress, ct);
        progress?.Report(new("Compressing", 0));
        var info = await MediaInfo.ReadAsync(tools.Ffprobe, source, ct);
        RequireStream(info, FileKind.Image);

        // A rotated video is shown with its stored width and height swapped.
        double width = Math.Clamp(Math.Max(info.Video!.Width, info.Video.Height), 2, MaxGifWidth);
        long size = 0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            await RunOrFailAsync(tools, ["-i", source, .. GifArguments(info, (int)width), output],
                info.Duration, Reporter(progress, "Compressing", 0, 1), ct);
            size = new FileInfo(output).Length;
            if (size <= maxBytes) return;
            if (width <= minWidth) break;
            width = Math.Max(minWidth, width * Math.Min(0.9, Math.Sqrt((double)maxBytes / size) * 0.95));
        }
        throw new ConversionException($"Can't get this small. Try {FileSize.Format(size + size / 20)} or more.");
    }

    public async Task CompressAudioAsync(
        string source, string output, Format target, long maxBytes, IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        var tools = await provider.GetAsync(progress, ct);
        progress?.Report(new("Compressing", 0));
        var info = await MediaInfo.ReadAsync(tools.Ffprobe, source, ct);
        RequireStream(info, FileKind.Audio);
        var duration = await DurationAsync(tools, source, info, ct);

        var bitrate = Math.Min(maxBytes * 8 * ContainerMargin / duration.TotalSeconds,
            info.Audio[0].Channels == 1 ? 192_000 : 320_000);
        for (var attempt = 0; attempt < MaxAttempts && bitrate >= MinAudioBitrate; attempt++)
        {
            var actual = target == Formats.Mp3 ? Mp3Bitrates.Last(b => b <= bitrate) : (int)bitrate;
            string[] codec =
                target == Formats.Mp3 ? ["-c:a", "libmp3lame", "-ar", "44100"]
                : target == Formats.M4a ? ["-c:a", "aac", "-movflags", "+faststart"]
                : target == Formats.Ogg ? ["-c:a", "libvorbis", "-ar", "44100"]
                : ["-c:a", "libopus"];
            await RunOrFailAsync(tools,
                ["-i", source, .. AudioMetadata(source), "-map", "0:a:0", .. codec, "-b:a", Text(actual),
                    "-ac", actual < 64_000 || info.Audio[0].Channels == 1 ? "1" : "2", output],
                duration, Reporter(progress, "Compressing", 0, 1), ct);

            var size = new FileInfo(output).Length;
            if (size <= maxBytes) return;
            bitrate = Math.Min(bitrate, actual) * maxBytes / size * ContainerMargin;
        }
        throw TooSmall(MinAudioBitrate, duration);
    }

    static ConversionException TooSmall(int minBitrate, TimeSpan duration)
    {
        var smallest = (long)(minBitrate * duration.TotalSeconds / 8 / ContainerMargin * 1.05);
        return new($"Can't get this small. Try {FileSize.Format(smallest)} or more.");
    }

    static void RequireStream(MediaInfo info, FileKind targetKind)
    {
        if (targetKind == FileKind.Audio && info.Audio.Count == 0) throw new ConversionException("This file has no audio");
        if (targetKind != FileKind.Audio && info.Video is null) throw new ConversionException("This file has no video");
    }

    static double Scale(VideoStream video, int bitrate, double frameRate)
    {
        var shortSide = Math.Min(video.Width, video.Height);
        if (shortSide <= 0) return 1;
        var scale = Math.Sqrt(bitrate / (video.Width * (double)video.Height * frameRate * MinBitsPerPixel));
        return Math.Clamp(scale, Math.Min(1, 240.0 / shortSide), 1);
    }

    static string VideoFilter(VideoStream video, double scale, int? frameRate)
    {
        var filters = new List<string>();
        if (video.IsInterlaced) filters.Add("bwdif=mode=send_frame");
        if (frameRate is { } rate) filters.Add($"fps={rate}");
        var factor = scale.ToString("0.#####", CultureInfo.InvariantCulture);
        filters.Add($"scale=max(2\\,trunc(iw*{factor}/2)*2):max(2\\,trunc(ih*{factor}/2)*2)");
        AddToneMapping(filters, video);
        filters.Add("format=yuv420p");
        return string.Join(',', filters);
    }

    static void AddToneMapping(List<string> filters, VideoStream video)
    {
        if (!video.IsHdr) return;
        filters.Add("zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv");
    }

    static string[] GifArguments(MediaInfo info, int maxWidth)
    {
        var filters = new List<string> { "fps=15", $"scale=min({maxWidth}\\,iw):-1:flags=lanczos" };
        AddToneMapping(filters, info.Video!);
        filters.Add("split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle");
        return ["-map", "0:V:0", "-vf", string.Join(',', filters), "-loop", "0"];
    }

    static string[] VideoArguments(MediaInfo info, Format target, bool copyStreams)
    {
        var video = info.Video!;
        var arguments = new List<string> { "-map", "0:V:0" };

        if (copyStreams && CanCopyVideo(video.Codec, target))
        {
            arguments.AddRange(["-c:v", "copy"]);
            // Apple players only accept HEVC in MP4/MOV under this tag.
            if (video.Codec == "hevc" && target != Formats.Mkv) arguments.AddRange(["-tag:v", "hvc1"]);
        }
        else
        {
            arguments.AddRange(["-vf", VideoFilter(video, 1, null)]);
            arguments.AddRange(
                target == Formats.WebM
                    ? ["-c:v", "libvpx-vp9", "-crf", "31", "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4"]
                : target == Formats.Avi ? ["-c:v", "mpeg4", "-vtag", "xvid", "-q:v", "3"]
                : ["-c:v", "libx264", "-preset", "medium", "-crf", "20"]);
        }

        for (var i = 0; i < info.Audio.Count; i++)
        {
            arguments.AddRange(["-map", $"0:a:{i}"]);
            if (copyStreams && CanCopyAudio(info.Audio[i].Codec, target))
                arguments.AddRange([$"-c:a:{i}", "copy"]);
            else if (target == Formats.WebM)
                arguments.AddRange([$"-c:a:{i}", "libopus", $"-b:a:{i}", "160k", $"-filter:a:{i}", OpusLayouts]);
            else
                arguments.AddRange([$"-c:a:{i}", target == Formats.Avi ? "libmp3lame" : "aac", $"-b:a:{i}", "192k"]);
        }

        if (target != Formats.Avi)
        {
            foreach (var subtitle in info.Subtitles.Where(s => s.IsText || target == Formats.Mkv))
                arguments.AddRange(["-map", $"0:{subtitle.Index}"]);
            arguments.AddRange(["-c:s",
                target == Formats.WebM ? "webvtt"
                : target != Formats.Mkv ? "mov_text"
                : info.Subtitles.Any(s => s.Codec == "mov_text") ? "srt" : "copy"]);
        }

        if (target == Formats.Mp4 || target == Formats.Mov) arguments.AddRange(["-movflags", "+faststart"]);
        return [.. arguments];
    }

    // libopus rejects side-channel layouts such as 5.1(side), which AC-3 tracks use.
    const string OpusLayouts = "aformat=channel_layouts=7.1|5.1|stereo|mono";

    static bool CanCopyVideo(string codec, Format target) =>
        target == Formats.Mp4 ? codec is "h264" or "hevc" or "av1"
        : target == Formats.Mov ? codec is "h264" or "hevc" or "prores"
        : target == Formats.WebM ? codec is "vp8" or "vp9" or "av1"
        : target == Formats.Mkv;

    static bool CanCopyAudio(string codec, Format target) =>
        target == Formats.Mp4 ? codec is "aac" or "mp3" or "ac3" or "eac3"
        : target == Formats.Mov ? codec is "aac" or "mp3" or "alac" or "pcm_s16le" or "pcm_s24le"
        : target == Formats.WebM ? codec is "opus" or "vorbis"
        : target == Formats.Avi ? codec is "mp3"
        : target == Formats.M4a ? codec is "aac" or "alac"
        : target == Formats.Mp3 ? codec is "mp3"
        : target == Formats.Flac ? codec is "flac"
        : target == Formats.Ogg ? codec is "vorbis"
        : target == Formats.Opus ? codec is "opus"
        : target == Formats.Mkv;

    static string[] AudioArguments(string source, MediaInfo info, Format target, bool copyStreams)
    {
        var audio = info.Audio[0];
        var arguments = new List<string>(AudioMetadata(source)) { "-map", "0:a:0" };

        if (info.HasCoverArt && info.Video is null
            && (target == Formats.Mp3 || target == Formats.M4a || target == Formats.Flac))
            arguments.AddRange(["-map", "0:v:0", "-c:v", "copy", "-disposition:v:0", "attached_pic"]);

        arguments.AddRange(
            copyStreams && CanCopyAudio(audio.Codec, target) ? ["-c:a", "copy"]
            : target == Formats.Mp3 ? ["-c:a", "libmp3lame", "-q:a", "2"]
            : target == Formats.M4a ? ["-c:a", "aac", "-b:a", "256k"]
            : target == Formats.Ogg ? ["-c:a", "libvorbis", "-q:a", "6"]
            : target == Formats.Opus ? ["-c:a", "libopus", "-b:a", "160k", "-af", OpusLayouts]
            : target == Formats.Flac ? ["-c:a", "flac"]
            : ["-c:a", audio.BitDepth > 16 ? "pcm_s24le" : "pcm_s16le", "-rf64", "auto"]);
        if (target == Formats.Mp3) arguments.AddRange(["-id3v2_version", "3"]);
        return [.. arguments];
    }

    // Ogg stores tags on the stream, where FFmpeg does not look when writing other containers.
    static string[] AudioMetadata(string source) =>
        Path.GetExtension(source).ToLowerInvariant() is ".ogg" or ".opus" ? ["-map_metadata", "0:s:a:0"] : [];

    static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    static Action<double> Reporter(IProgress<ConversionProgress>? progress, string status, double start, double share) =>
        fraction => progress?.Report(new(status, start + Math.Clamp(fraction, 0, 1) * share));

    static async Task<TimeSpan> DurationAsync(FfmpegPaths tools, string source, MediaInfo info, CancellationToken ct)
    {
        if (info.Duration is { } known) return known;
        var measured = await RunOrFailAsync(tools, ["-i", source, "-c", "copy", "-f", "null", "NUL"], null, null, ct);
        return measured > TimeSpan.Zero ? measured : throw new ConversionException("Can't read the length of this file");
    }

    static async Task<TimeSpan> RunOrFailAsync(
        FfmpegPaths tools, IEnumerable<string> arguments, TimeSpan? duration, Action<double>? report, CancellationToken ct)
    {
        try
        {
            return await RunAsync(tools, arguments, duration, report, ct);
        }
        catch (FfmpegException e)
        {
            throw new ConversionException(
                e.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase)
                    ? "Not enough disk space"
                    : "This file couldn't be converted", e);
        }
    }

    static async Task<TimeSpan> RunAsync(
        FfmpegPaths tools, IEnumerable<string> arguments, TimeSpan? duration, Action<double>? report, CancellationToken ct)
    {
        const string key = "out_time_us=";
        var position = TimeSpan.Zero;
        var (exitCode, error) = await ProcessRunner.RunAsync(tools.Ffmpeg,
            ["-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1", .. arguments],
            line =>
            {
                if (!line.StartsWith(key) || !long.TryParse(line.AsSpan(key.Length), out var microseconds)) return;
                position = TimeSpan.FromMicroseconds(microseconds);
                if (duration is { } total) report?.Invoke(position / total);
            }, ct);
        return exitCode == 0 ? position : throw new FfmpegException(error);
    }
}
