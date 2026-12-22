# Shrinkvert

Convert and compress video, audio and images from the Windows right-click menu.

## Install

Requires Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
./install.ps1
```

On Windows 11, the entries are under **Show more options** (or Shift + right-click). No administrator rights are needed.
Run `./uninstall.ps1` to remove everything.

FFmpeg is used from `PATH` when available. Otherwise it is downloaded the first time you convert video or audio.

## Formats

| Type | From | To |
|---|---|---|
| Video | MP4, M4V, MKV, MOV, AVI, WebM, WMV, FLV, MPG, MTS, M2TS, 3GP | MP4, WebM, MKV, MOV, AVI, GIF, or any audio format |
| Audio | MP3, WAV, FLAC, M4A, AAC, OGG, Opus, WMA, AIFF | MP3, WAV, FLAC, M4A, OGG, Opus |
| Images | JPG, PNG, WebP, AVIF, GIF, BMP, TIFF, HEIC, ICO, JXL | JPG, PNG, WebP, AVIF, GIF, BMP, TIFF, ICO |

Results are saved next to the original, which is never changed.

To convert and limit the size in one step, choose **Convert to > More…** or **Compress to > Custom…**.

When compressing without choosing a format, video becomes MP4, uncompressed audio becomes MP3, OGG becomes Opus, HEIC becomes JPG,
and PNG, BMP, TIFF, ICO and JXL become WebP.

## Development

```powershell
dotnet test tests/Shrinkvert.Tests
```

## License

[MIT](LICENSE). Images are handled by [Magick.NET](https://github.com/dlemstra/Magick.NET) (Apache 2.0).
[FFmpeg](https://ffmpeg.org) is a separate program with its own license and is not included in this repository.
