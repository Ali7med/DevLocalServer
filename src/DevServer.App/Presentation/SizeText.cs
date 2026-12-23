using DevServer.App.Resources;

namespace DevServer.App.Presentation;

/// <summary>A number of bytes as people say it.</summary>
/// <remarks>
/// The unit is in the resource with the number, so the two never end up on opposite sides of a
/// line that runs from right to left.
/// </remarks>
internal static class SizeText
{
    private const double Kilobyte = 1024;
    private const double Megabyte = Kilobyte * 1024;
    private const double Gigabyte = Megabyte * 1024;

    public static string Of(long bytes) =>
        bytes >= Gigabyte ? Strings.Format(nameof(Strings.Home_Storage_Gigabytes), Math.Round(bytes / Gigabyte, 1))
        : bytes >= Megabyte ? Strings.Format(nameof(Strings.Home_Storage_Megabytes), Math.Round(bytes / Megabyte, 1))
        : bytes >= Kilobyte ? Strings.Format(nameof(Strings.Home_Storage_Kilobytes), Math.Round(bytes / Kilobyte, 1))
        : Strings.Format(nameof(Strings.Home_Storage_Bytes), bytes);
}
