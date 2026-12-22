using System.Diagnostics;
using Shrinkvert.Core;
using ImageMagick;

namespace Shrinkvert.Tests;

public sealed class ConversionTests : IDisposable
{
    static readonly FfmpegProvider Provider = new(FfmpegProvider.DefaultToolsDirectory);
    readonly ConversionService _service = new(Provider);
    readonly string _dir = Directory.CreateTempSubdirectory("fc tést ").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    async Task<string> Ffmpeg(string name, params string[] args)
    {
        var path = Path.Combine(_dir, name);
        var tools = await Provider.GetAsync(null, default);
        using var p = Process.Start(new ProcessStartInfo(tools.Ffmpeg, ["-v", "error", "-y", .. args, path]) { CreateNoWindow = true })!;
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        return path;
    }

    Task<string> Video(string name, int seconds = 3, string size = "641x361", params string[] extra) => Ffmpeg(name,
        ["-f", "lavfi", "-i", $"testsrc2=s={size}:r=60:d={seconds}", "-f", "lavfi", "-i", $"anoisesrc=d={seconds}:a=0.1", .. extra]);

    async Task<MediaInfo> Probe(string path) =>
        await MediaInfo.ReadAsync((await Provider.GetAsync(null, default)).Ffprobe, path, default);

    string Photo(string name, uint size = 1600, bool alpha = false)
    {
        var path = Path.Combine(_dir, name);
        using var image = new MagickImage("plasma:fractal", new MagickReadSettings { Width = size, Height = size / 2 });
        image.AddNoise(NoiseType.Gaussian);
        if (alpha) { image.Alpha(AlphaAction.Set); image.Evaluate(Channels.Alpha, EvaluateOperator.Set, new Percentage(50)); }
        image.Write(path);
        return path;
    }

    void AssertNoLeftovers() => Assert.Empty(Directory.GetFiles(_dir, "~*"));

    [Theory]
    [InlineData("mp4"), InlineData("webm"), InlineData("mov"), InlineData("avi"), InlineData("gif")]
    [InlineData("mp3"), InlineData("wav"), InlineData("m4a"), InlineData("flac"), InlineData("ogg"), InlineData("opus")]
    public async Task Converts_mkv_to(string target)
    {
        var source = await Video("clip.mkv", extra: ["-c:v", "ffv1", "-c:a", "flac"]);
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.Find(target)!));
        Assert.Equal(Path.Combine(_dir, "clip." + target), result.OutputPath);
        if (target != "gif") Assert.InRange((await Probe(result.OutputPath!)).Duration!.Value.TotalSeconds, 2.8, 3.3);
        AssertNoLeftovers();
    }

    [Theory]
    [InlineData("wmv"), InlineData("flv"), InlineData("mpg"), InlineData("3gp"), InlineData("m2ts"), InlineData("webm"), InlineData("avi")]
    public async Task Converts_to_mp4_from(string extension)
    {
        string[] extra = extension switch
        {
            "3gp" => ["-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"],
            "mpg" => ["-r", "30"],
            "avi" => ["-c:v", "libx264", "-c:a", "mp3"],
            _ => [],
        };
        var source = await Video("clip." + extension, size: "640x360", extra: extra);
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.Mp4));
        var info = await Probe(result.OutputPath!);
        Assert.NotNull(info.Video);
        Assert.Single(info.Audio);
        Assert.InRange(info.Duration!.Value.TotalSeconds, 2.7, 3.4);
    }

    [Fact]
    public async Task Remuxes_compatible_streams_and_keeps_text_subtitles()
    {
        var srt = Path.Combine(_dir, "s.srt");
        File.WriteAllText(srt, "1\n00:00:00,000 --> 00:00:02,000\nHello\n");
        var source = await Video("clip.mkv", size: "640x360",
            extra: ["-i", srt, "-map", "0", "-map", "1", "-map", "2", "-c:v", "libx265", "-c:a", "aac", "-c:s", "srt"]);
        var mp4 = await _service.RunAsync(new ConversionRequest(source, Formats.Mp4));
        var info = await Probe(mp4.OutputPath!);
        Assert.Equal("hevc", info.Video!.Codec);
        Assert.Equal("mov_text", Assert.Single(info.Subtitles).Codec);
        var mkv = await _service.RunAsync(new ConversionRequest(mp4.OutputPath!, Formats.Mkv));
        Assert.EndsWith("clip (1).mkv", mkv.OutputPath);
        Assert.Equal("subrip", Assert.Single((await Probe(mkv.OutputPath!)).Subtitles).Codec);
    }

    [Fact]
    public async Task Tone_maps_hdr_and_handles_surround_audio()
    {
        var source = await Video("hdr.mkv", 1, "640x360",
            "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc",
            "-c:v", "libx265", "-af", "aformat=channel_layouts=5.1(side)", "-c:a", "ac3");
        Assert.True((await Probe(source)).Video!.IsHdr);
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.WebM));
        var info = await Probe(result.OutputPath!);
        Assert.False(info.Video!.IsHdr);
        Assert.Equal(6, info.Audio[0].Channels);
    }

    [Theory]
    [InlineData(2_000_000), InlineData(400_000)]
    public async Task Compresses_video_under_limit(long limit)
    {
        var source = await Video("big.mov", 10, "1920x1080", "-c:v", "libx264", "-crf", "12", "-c:a", "aac");
        var result = await _service.RunAsync(new ConversionRequest(source, MaxBytes: limit));
        Assert.EndsWith("big (compressed).mp4", result.OutputPath);
        Assert.InRange(result.OutputBytes, limit / 2, limit);
        Assert.InRange((await Probe(result.OutputPath!)).Duration!.Value.TotalSeconds, 9.8, 10.3);
        AssertNoLeftovers();
    }

    [Theory]
    [InlineData("webm", 1_000_000), InlineData("mkv", 1_000_000), InlineData("avi", 1_500_000), InlineData("gif", 1_000_000)]
    [InlineData("mp3", 100_000), InlineData("m4a", 100_000), InlineData("ogg", 100_000), InlineData("opus", 100_000)]
    public async Task Combines_video_format_and_limit(string to, long limit)
    {
        var source = await Video("big.mov", 8, "1280x720", "-c:v", "libx264", "-preset", "veryfast", "-crf", "12", "-c:a", "aac");
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.Find(to), limit));
        Assert.EndsWith("big." + to, result.OutputPath);
        Assert.InRange(result.OutputBytes, limit / 4, limit);
        Assert.InRange((await Probe(result.OutputPath!)).Duration!.Value.TotalSeconds, 7.8, 8.3);
        AssertNoLeftovers();
    }

    [Theory]
    [InlineData("jpg"), InlineData("webp"), InlineData("avif"), InlineData("gif"), InlineData("tiff"), InlineData("bmp"), InlineData("ico")]
    public async Task Combines_image_format_and_limit(string to)
    {
        var result = await _service.RunAsync(new ConversionRequest(Photo("pic.png", 800), Formats.Find(to), 60_000));
        Assert.EndsWith("pic." + to, result.OutputPath);
        Assert.InRange(result.OutputBytes, 10_000, 60_000);
    }

    [Fact]
    public async Task Compresses_when_conversion_outgrows_a_limit_the_source_met()
    {
        var source = await Ffmpeg("song.opus", "-f", "lavfi", "-i", "anoisesrc=d=60:a=0.3", "-ac", "1", "-b:a", "24k");
        var limit = new FileInfo(source).Length * 2;
        var mp3 = await _service.RunAsync(new ConversionRequest(source, Formats.Mp3, limit));
        Assert.InRange(mp3.OutputBytes, 1, limit);
        var error = await Assert.ThrowsAsync<ConversionException>(
            () => _service.RunAsync(new ConversionRequest(source, Formats.Flac, limit)));
        Assert.StartsWith("FLAC can't get this small", error.Message);
        AssertNoLeftovers();
    }

    [Fact]
    public async Task Compresses_video_without_duration_header()
    {
        var source = await Video("live.webm", 5, "640x360", "-c:v", "libvpx", "-b:v", "4M", "-live", "1");
        Assert.Null((await Probe(source)).Duration);
        var result = await _service.RunAsync(new ConversionRequest(source, MaxBytes: 500_000));
        Assert.InRange(result.OutputBytes, 1, 500_000);
    }

    [Theory]
    [InlineData("wav", "mp3"), InlineData("mp3", "mp3"), InlineData("m4a", "m4a"), InlineData("ogg", "opus"), InlineData("flac", "mp3")]
    public async Task Compresses_audio_under_limit(string from, string to)
    {
        var source = await Ffmpeg("song." + from, "-f", "lavfi", "-i", "anoisesrc=d=60:a=0.3:r=44100", "-ac", "2", "-b:a", "192k");
        var result = await _service.RunAsync(new ConversionRequest(source, MaxBytes: 400_000));
        Assert.EndsWith("." + to, result.OutputPath);
        Assert.InRange(result.OutputBytes, 200_000, 400_000);
    }

    [Fact]
    public async Task Keeps_tags_and_cover_art()
    {
        var cover = Photo("cover.jpg", 200);
        var flac = await Ffmpeg("song.flac", "-f", "lavfi", "-i", "sine=d=2", "-i", cover, "-map", "0", "-map", "1",
            "-c:v", "copy", "-disposition:v", "attached_pic", "-metadata", "title=Tune");
        foreach (var format in new[] { Formats.Mp3, Formats.M4a })
        {
            var result = await _service.RunAsync(new ConversionRequest(flac, format));
            var info = await Probe(result.OutputPath!);
            Assert.True(info.HasCoverArt);
            Assert.Null(info.Video);
        }
        var ogg = await _service.RunAsync(new ConversionRequest(flac, Formats.Ogg));
        File.Delete(Path.Combine(_dir, "song.mp3"));
        var mp3 = await _service.RunAsync(new ConversionRequest(ogg.OutputPath!, Formats.Mp3));
        Assert.Contains("Tune", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(mp3.OutputPath!)).Replace("\0", ""));
    }

    public static TheoryData<string, string> ImagePairs()
    {
        var data = new TheoryData<string, string>();
        foreach (var from in new[] { "png", "jpg", "webp", "avif", "bmp", "tiff", "gif", "ico", "jxl" })
            foreach (var to in Formats.AllTargets("a." + from)) data.Add(from, to.Id);
        return data;
    }

    [Theory, MemberData(nameof(ImagePairs))]
    public async Task Converts_images(string from, string to)
    {
        var source = Photo("pic." + from, 200);
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.Find(to)!));
        using var image = new MagickImage(result.OutputPath!);
        Assert.Equal((200u, 100u), (image.Width, image.Height));
        Assert.Equal(Formats.Find(to), Formats.FormatOf("x." + image.Format.ToString().ToLowerInvariant()));
    }

    [Theory]
    [InlineData("png", "webp"), InlineData("jpg", "jpg"), InlineData("webp", "webp"), InlineData("bmp", "webp"), InlineData("avif", "avif")]
    public async Task Compresses_images_under_limit(string from, string to)
    {
        var source = Photo("pic." + from);
        var limit = Math.Min(100_000, new FileInfo(source).Length / 2);
        var result = await _service.RunAsync(new ConversionRequest(source, MaxBytes: limit));
        Assert.EndsWith("." + to, result.OutputPath);
        Assert.InRange(result.OutputBytes, limit / 3, limit);
    }

    [Fact]
    public async Task Transparent_png_becomes_opaque_jpg()
    {
        var result = await _service.RunAsync(new ConversionRequest(Photo("t.png", 200, alpha: true), Formats.Jpg));
        using var image = new MagickImage(result.OutputPath!);
        Assert.False(image.HasAlpha);
    }

    [Fact]
    public async Task Applies_exif_rotation()
    {
        var source = Path.Combine(_dir, "r.jpg");
        using (var image = new MagickImage(MagickColors.Red, 200, 100) { Orientation = Orientation.RightTop })
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.SetProfile(exif);
            image.Write(source);
        }
        using (var written = new MagickImage(source)) Assert.Equal(Orientation.RightTop, written.Orientation);
        var result = await _service.RunAsync(new ConversionRequest(source, Formats.Png));
        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal((100u, 200u), (output.Width, output.Height));
    }

    [Fact]
    public async Task Animated_gif_stays_animated()
    {
        var gif = await Ffmpeg("a.gif", "-f", "lavfi", "-i", "testsrc2=s=480x270:r=10:d=2");
        var webp = await _service.RunAsync(new ConversionRequest(gif, Formats.WebP));
        Assert.Equal(20, new MagickImageCollection(webp.OutputPath!).Count);
        var limit = new FileInfo(gif).Length / 2;
        var small = await _service.RunAsync(new ConversionRequest(gif, MaxBytes: limit));
        Assert.InRange(small.OutputBytes, 1, limit);
        Assert.Equal(20, new MagickImageCollection(small.OutputPath!).Count);
    }

    [Fact]
    public async Task Reports_problems_without_leaving_files()
    {
        var garbage = Path.Combine(_dir, "bad.mp4");
        File.WriteAllText(garbage, "nope");
        await Assert.ThrowsAsync<ConversionException>(() => _service.RunAsync(new ConversionRequest(garbage, Formats.Mkv)));
        var badImage = Path.Combine(_dir, "bad.png");
        File.WriteAllText(badImage, "nope");
        await Assert.ThrowsAsync<ConversionException>(() => _service.RunAsync(new ConversionRequest(badImage, Formats.Jpg)));
        var silent = await Ffmpeg("silent.mp4", "-f", "lavfi", "-i", "testsrc2=d=1");
        Assert.Equal("This file has no audio",
            (await Assert.ThrowsAsync<ConversionException>(() => _service.RunAsync(new ConversionRequest(silent, Formats.Mp3)))).Message);
        var video = await Video("v.mp4", 20, "640x360");
        Assert.StartsWith("Can't get this small. Try ",
            (await Assert.ThrowsAsync<ConversionException>(() => _service.RunAsync(new ConversionRequest(video, MaxBytes: 100_000)))).Message);
        Assert.Null((await _service.RunAsync(new ConversionRequest(silent, MaxBytes: 50_000_000))).OutputPath);
        Assert.Equal(4, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public async Task Cancelling_stops_and_cleans_up()
    {
        var source = await Video("long.mkv", 20, "1920x1080", "-c:v", "libx264", "-preset", "ultrafast");
        using var cts = new CancellationTokenSource();
        var progress = new Trigger(p => { if (p.Fraction > 0) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.RunAsync(new ConversionRequest(source, Formats.WebM), progress, cts.Token));
        Assert.Single(Directory.GetFiles(_dir));
    }

    sealed class Trigger(Action<ConversionProgress> action) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value) => action(value);
    }

    [Fact]
    public async Task Downloads_ffmpeg_when_missing()
    {
        if (Environment.GetEnvironmentVariable("SHRINKVERT_TEST_DOWNLOAD") != "1") return;
        var paths = await new FfmpegProvider(Path.Combine(_dir, "tools"), searchPath: false).GetAsync(null, default);
        Assert.True(File.Exists(paths.Ffmpeg) && File.Exists(paths.Ffprobe));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_dir, "tools")).Length);
    }
}
