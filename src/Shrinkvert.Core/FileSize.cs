using System.Globalization;

namespace Shrinkvert.Core;

public static class FileSize
{
    public static string Format(long bytes) => bytes switch
    {
        >= 1_000_000_000 => Scaled(bytes / 1e9, "GB"),
        >= 999_500 => Scaled(bytes / 1e6, "MB"),
        >= 1_000 => $"{Math.Round(bytes / 1e3)} KB",
        _ => $"{bytes} bytes",
    };

    static string Scaled(double value, string unit) =>
        value.ToString(value < 100 ? "0.#" : "0", CultureInfo.CurrentCulture) + " " + unit;
}
