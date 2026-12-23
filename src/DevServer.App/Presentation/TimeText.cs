using DevServer.App.Resources;

namespace DevServer.App.Presentation;

/// <summary>A length of time as people say it, in at most two units.</summary>
internal static class TimeText
{
    public static string Of(TimeSpan time) =>
        time.TotalHours >= 1 ? Strings.Format(nameof(Strings.Downloads_Hours), (int)time.TotalHours, time.Minutes)
        : time is { TotalMinutes: >= 1, Seconds: 0 } ? Strings.Format(nameof(Strings.Downloads_WholeMinutes), time.Minutes)
        : time.TotalMinutes >= 1 ? Strings.Format(nameof(Strings.Downloads_Minutes), time.Minutes, time.Seconds)
        : Strings.Format(nameof(Strings.Downloads_Seconds), Math.Max(1, (int)Math.Round(time.TotalSeconds)));
}
