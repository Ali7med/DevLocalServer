namespace DevServer.Core.Domain;

/// <summary>
/// The search path a program is started with.
/// </summary>
/// <remarks>
/// Windows looks there for a library as well as for a program. A server whose own library was missing
/// therefore took the same one of another version from the user's search path, started, and answered
/// every request with an error.
/// </remarks>
public static class SearchPath
{
    /// <summary>The variable it is in.</summary>
    public const string Variable = "PATH";

    /// <summary>Puts folders before the inherited search path, and leaves folders out of the inherited one.</summary>
    /// <param name="first">Searched before everything else, and never left out.</param>
    /// <param name="inherited">The search path this program was started with.</param>
    /// <param name="isLeftOut">Whether a folder of the inherited one is not searched.</param>
    public static string Compose(IEnumerable<string> first, string? inherited, Func<string, bool> isLeftOut)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(isLeftOut);

        // Joined again as they were, empty and quoted ones too: nothing else is this program's to tidy.
        var kept = (inherited ?? string.Empty)
            .Split(Path.PathSeparator)
            .Where(entry => Folder(entry) is not { } folder || !isLeftOut(folder));

        return string.Join(Path.PathSeparator, first.Append(string.Join(Path.PathSeparator, kept)));
    }

    /// <summary>The same, leaving out these folders and everything in them.</summary>
    public static string Compose(IEnumerable<string> first, string? inherited, IReadOnlyCollection<string> without) =>
        Compose(first, inherited, folder => without.Any(root => IsIn(folder, root)));

    /// <summary>Whether a folder is this one or inside it.</summary>
    public static bool IsIn(string folder, string root)
    {
        if (Folder(folder) is not { } inner || Folder(root) is not { } outer)
        {
            return false;
        }

        return string.Equals(inner, outer, StringComparison.OrdinalIgnoreCase) ||
            inner.StartsWith(outer + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One way of writing it, or null for what is not a whole path.</summary>
    private static string? Folder(string entry)
    {
        var plain = entry.Trim().Trim('"');

        return Path.IsPathFullyQualified(plain) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(plain)) : null;
    }
}
