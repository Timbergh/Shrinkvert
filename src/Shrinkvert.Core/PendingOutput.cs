namespace Shrinkvert.Core;

sealed class PendingOutput : IDisposable
{
    readonly string _directory;
    readonly string _baseName;
    readonly string _extension;

    public string TempPath { get; }

    public PendingOutput(string source, string extension, string suffix)
    {
        _directory = Path.GetDirectoryName(source)!;
        _baseName = Path.GetFileNameWithoutExtension(source) + suffix;
        _extension = extension;
        TempPath = Path.Combine(_directory, $"~{Guid.NewGuid():N}{extension}");
        try
        {
            File.Create(TempPath).Dispose();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new ConversionException("Can't save files in this folder", e);
        }
    }

    public string Commit()
    {
        for (var n = 0; ; n++)
        {
            var name = n == 0 ? _baseName : $"{_baseName} ({n})";
            var candidate = Path.Combine(_directory, name + _extension);
            try
            {
                File.Move(TempPath, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (Path.Exists(candidate)) { }
        }
    }

    public void Dispose()
    {
        try
        {
            File.Delete(TempPath);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
    }
}
