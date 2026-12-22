# Shrinkvert

Convert and compress video, audio and images from the Windows right-click menu.

## Install

Download **[Shrinkvert-Setup.exe](https://github.com/Timbergh/Shrinkvert/releases/latest/download/Shrinkvert-Setup.exe)**
and run it. It works on 64-bit Windows 10 and 11, and needs no administrator rights.

The installer isn't code-signed, so Windows may show a SmartScreen warning. Choose **More info > Run anyway** to continue.

On Windows 11, the entries are under **Show more options** (or Shift + right-click).
To uninstall, go to **Settings > Apps > Installed apps**.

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

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test tests/Shrinkvert.Tests
./install.ps1    # build and install from source
./uninstall.ps1  # remove a source install
```

To build the installer and create a draft release, push a version tag and run the workflow on it:

```powershell
git tag v1.2.3
git push origin v1.2.3
gh workflow run release.yml --ref v1.2.3
```

## License

[MIT](LICENSE). Images are handled by [Magick.NET](https://github.com/dlemstra/Magick.NET) (Apache 2.0).
[FFmpeg](https://ffmpeg.org) is a separate program with its own license and is not included in this repository.
