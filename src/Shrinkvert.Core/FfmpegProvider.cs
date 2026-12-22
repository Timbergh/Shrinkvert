using System.IO.Compression;
using System.Security.Cryptography;

namespace Shrinkvert.Core;

public sealed record FfmpegPaths(string Ffmpeg, string Ffprobe);

public sealed class FfmpegProvider(string toolsDirectory, bool searchPath = true)
{
    const string ArchiveUrl =
        "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip";
    const string ArchiveSha256 = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd";

    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    readonly SemaphoreSlim _lock = new(1, 1);
    FfmpegPaths? _paths;

    public static string DefaultToolsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shrinkvert", "ffmpeg");

    public async Task<FfmpegPaths> GetAsync(IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            return _paths ??= Locate() ?? await DownloadAsync(progress, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    FfmpegPaths? Locate()
    {
        var directories = new List<string> { toolsDirectory };
        if (searchPath)
            directories.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(d => d.Trim('"'))
                .Where(Path.IsPathFullyQualified));
        return directories.Select(PathsIn).FirstOrDefault(p => File.Exists(p.Ffmpeg) && File.Exists(p.Ffprobe));
    }

    static FfmpegPaths PathsIn(string directory) =>
        new(Path.Combine(directory, "ffmpeg.exe"), Path.Combine(directory, "ffprobe.exe"));

    async Task<FfmpegPaths> DownloadAsync(IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        const string status = "Downloading FFmpeg";
        progress?.Report(new(status, 0));
        Directory.CreateDirectory(toolsDirectory);
        var archivePath = Path.Combine(toolsDirectory, "download.zip");
        try
        {
            using var http = new HttpClient();
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(StallTimeout);
            using (var response = await http.GetAsync(ArchiveUrl, HttpCompletionOption.ResponseHeadersRead, stall.Token))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
                await using var file = File.Create(archivePath);
                var buffer = new byte[1 << 17];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, stall.Token)) > 0)
                {
                    stall.CancelAfter(StallTimeout);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    progress?.Report(new(status, total is > 0 ? (double)done / total : null));
                }
            }

            await using (var file = File.OpenRead(archivePath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
                if (!actualHash.Equals(ArchiveSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Checksum mismatch");
            }

            var paths = PathsIn(toolsDirectory);
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                foreach (var path in new[] { paths.Ffmpeg, paths.Ffprobe })
                {
                    var entry = archive.Entries.First(e => e.Name == Path.GetFileName(path));
                    entry.ExtractToFile(path + ".partial", overwrite: true);
                    File.Move(path + ".partial", path, overwrite: true);
                }
            }
            return paths;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
            or InvalidOperationException or UnauthorizedAccessException
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new ConversionException("Couldn't download FFmpeg. Check your connection and try again.", e);
        }
        finally
        {
            try
            {
                File.Delete(archivePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
