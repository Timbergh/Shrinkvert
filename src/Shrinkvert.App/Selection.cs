using System.IO;
using Shrinkvert.Core;

namespace Shrinkvert.App;

static class Selection
{
    public static string Describe(IReadOnlyList<string> paths)
    {
        var bytes = paths.Select(p => new FileInfo(p)).Where(f => f.Exists).Sum(f => f.Length);
        var name = paths.Count == 1 ? Path.GetFileName(paths[0]) : $"{paths.Count} files";
        return $"{name} ({FileSize.Format(bytes)})";
    }
}
