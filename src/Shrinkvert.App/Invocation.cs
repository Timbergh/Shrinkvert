using System.Globalization;
using System.IO;
using Shrinkvert.Core;

namespace Shrinkvert.App;

abstract record Invocation(IReadOnlyList<string> Paths)
{
    public sealed record Run(Format? Target, long? MaxBytes, IReadOnlyList<string> Paths) : Invocation(Paths);
    public sealed record PickFormat(IReadOnlyList<string> Paths) : Invocation(Paths);
    public sealed record PickSize(IReadOnlyList<string> Paths) : Invocation(Paths);

    public static Invocation? Parse(string[] args) => args switch
    {
        ["convert", var id, _, ..] when Formats.Find(id) is { } format => new Run(format, null, Full(args[2..])),
        ["compress", var size, _, ..] when long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            => new Run(null, bytes, Full(args[2..])),
        ["pick-format", _, ..] => new PickFormat(Full(args[1..])),
        ["pick-size", _, ..] => new PickSize(Full(args[1..])),
        _ => null,
    };

    static string[] Full(string[] paths) => [.. paths.Select(Path.GetFullPath)];
}
