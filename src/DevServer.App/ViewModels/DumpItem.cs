using System.Globalization;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One call of dump() or dd(), as a row (CR-72).</summary>
public sealed class DumpItem(CaughtDump dump)
{
    public string File { get; } = dump.File;

    /// <summary>The last two folders say which file it is; the tooltip has all of it.</summary>
    public string Place { get; } = Short(dump.File) + (dump.Line > 0 ? $":{dump.Line.ToString(CultureInfo.InvariantCulture)}" : string.Empty);

    public string Address { get; } = dump.Address;

    public string Time { get; } = dump.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public bool Ended { get; } = dump.Ended;

    public IReadOnlyList<DumpValueItem> Values { get; } = [.. dump.Values.Select(value => new DumpValueItem(value))];

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => $"{Place}, {Time}";

    private static string Short(string file)
    {
        var parts = file.Split('\\', '/');

        return parts.Length <= 3 ? file : string.Join('/', parts[^3..]);
    }
}

public sealed class DumpValueItem(CaughtValue value)
{
    /// <summary>A text box with a whole table in it makes the page slow, and nobody reads that far.</summary>
    internal const int MostShown = 20_000;

    public string Label { get; } = value.Label;

    public bool HasLabel { get; } = value.Label.Length > 0;

    public string All { get; } = value.Text;

    public string Text { get; } = value.Text.Length > MostShown ? value.Text[..MostShown] : value.Text;

    public bool IsShortened { get; } = value.Text.Length > MostShown;
}

/// <summary>An installation that cannot send yet, with the button that changes it.</summary>
public sealed record DumpRepairItem(string Note, FixItem Fix);
