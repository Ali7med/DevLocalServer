using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DevServer.Elevation;

/// <summary>Writes the Projects' <c>.test</c> names into the Windows hosts file (CR-70).</summary>
/// <remarks>
/// Whoever can write that file can send any address on the internet somewhere else. So this accepts
/// only names that end in <c>.test</c>, which belong to nobody, and sends them only to this computer.
/// </remarks>
internal static class HostNames
{
    internal const string None = "-";

    private const string Suffix = ".test";

    private const string Start = "# DevServer: start. These lines are written by DevServer.";

    private const string End = "# DevServer: end";

    private const int MostNames = 500;

    private const int LongestLabel = 63;

    internal static int Set(string[] names)
    {
        var wanted = names is [None] ? [] : names;

        if (wanted.Length > MostNames || !wanted.All(IsAllowed))
        {
            return Program.BadArguments;
        }

        var file = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

        // Every byte of what others wrote there comes back as it was, whatever they wrote it with.
        var text = File.Exists(file) ? File.ReadAllText(file, Encoding.Latin1) : string.Empty;
        var merged = Merge(text, wanted);

        if (merged != text)
        {
            var attributes = File.Exists(file) ? File.GetAttributes(file) : FileAttributes.Normal;

            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }

            File.WriteAllText(file, merged, Encoding.Latin1);
            File.SetAttributes(file, attributes);
        }

        return Program.Ok;
    }

    /// <summary>The same text with this application's block replaced, or without one for no names.</summary>
    internal static string Merge(string text, IReadOnlyCollection<string> names)
    {
        var kept = new List<string>();
        var inside = false;

        foreach (var line in text.Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (line.StartsWith("# DevServer: start", StringComparison.Ordinal))
            {
                inside = true;
            }
            else if (inside && line == End)
            {
                inside = false;
            }
            else if (!inside)
            {
                kept.Add(line);
            }
        }

        // One that never ended would take everything after it. Then nothing is certain to be ours.
        if (inside)
        {
            kept = [.. text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !line.StartsWith("# DevServer: ", StringComparison.Ordinal))];
        }

        while (kept.Count > 0 && kept[^1].Length == 0)
        {
            kept.RemoveAt(kept.Count - 1);
        }

        if (names.Count > 0)
        {
            kept.Add(string.Empty);
            kept.Add(Start);
            kept.AddRange(names.Order(StringComparer.Ordinal).Distinct().Select(name => $"127.0.0.1 {name}"));
            kept.Add(End);
        }

        return kept.Count == 0 ? string.Empty : string.Join("\r\n", kept) + "\r\n";
    }

    internal static bool IsAllowed(string name)
    {
        if (name is null || !name.EndsWith(Suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var label = name[..^Suffix.Length];

        return label.Length is > 0 and <= LongestLabel && label[0] != '-' && label[^1] != '-' &&
            label.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    }
}
