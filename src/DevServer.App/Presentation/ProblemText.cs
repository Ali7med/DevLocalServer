using System.Globalization;
using System.Text;
using DevServer.App.Resources;
using DevServer.Core.Results;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns a reported <see cref="Problem"/> into text a user can read.
/// </summary>
/// <remarks>
/// <para>
/// This is the boundary described in 14-SOLUTION_ARCHITECTURE.md §17.3 rule 5: the
/// layers below report stable codes and never choose wording, and the wording is chosen
/// here — which is what allows the same reported condition to be shown in Arabic or in
/// English without either layer knowing about the other.
/// </para>
/// <para>
/// <see cref="Problem.Detail"/> is deliberately never used here. It is developer context
/// for the log; showing it would put paths and exception text in front of the user, which
/// 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids.
/// </para>
/// </remarks>
internal static class ProblemText
{
    /// <summary>
    /// Resolves the localized description of a problem, falling back to a generic message
    /// when a code has no text yet.
    /// </summary>
    public static string Describe(Problem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        var key = "Problem_" + ToPascalCase(problem.Code);
        var text = Strings.Get(key);

        // Strings.Get returns the key when the lookup misses. A code without text is a
        // gap to be filled, not something to show the user.
        if (string.Equals(text, key, StringComparison.Ordinal))
        {
            return Strings.Get("Problem_Unknown");
        }

        // Written around the name: with two web servers installed, "the web server" is not advice, and neither is
        // "the database" where the file and the user mean two of them.
        if (problem is
            {
                Code: ProblemCodes.WebToolServerOutdated or ProblemCodes.DatabaseFileSeveral or ProblemCodes.DatabaseFileTied or
                    ProblemCodes.DatabaseFileFromAnother or ProblemCodes.DatabaseImportUndone or ProblemCodes.DatabaseImportPutBack or
                    ProblemCodes.DatabaseImportLeft or ProblemCodes.DatabaseImportIncomplete or ProblemCodes.DatabaseNotDeleted or
                    ProblemCodes.ProjectDatabaseKept or ProblemCodes.DatabaseFileAccounts or ProblemCodes.DatabaseMayNotCreate,
                Component: { } component,
            })
        {
            return Strings.Format(key, component);
        }

        if (problem is { Code: ProblemCodes.DatabaseServerUnreachable or ProblemCodes.DatabaseFolderMissing, Component: { } address })
        {
            return Strings.Format(key, LeftToRight(address));
        }

        // The statement itself: whoever knows the file has to find it there.
        if (problem is { Code: ProblemCodes.DatabaseFileBeyond, Detail: { } statement })
        {
            return Strings.Format(key, LeftToRight(statement));
        }

        if (problem is { Code: ProblemCodes.DatabaseNameTwin, Component: { } one, Detail: { } other })
        {
            return Strings.Format(key, LeftToRight(one), LeftToRight(other));
        }

        // Which services and for whom, or a Stop that left some running looks like one that failed.
        if (problem is { Code: ProblemCodes.ProjectServicesKept, Component: { } projects, Detail: { } services })
        {
            return Strings.Format(key, projects, LeftToRight(services));
        }

        // Its own last word is the reason, whatever program it is.
        if (problem is { Code: ProblemCodes.ProjectProcessFailed, Component: { } process })
        {
            return Strings.Format(key, ProcessText.Name(process), problem.Detail is { Length: > 0 } said ? LeftToRight(said) : string.Empty).TrimEnd();
        }

        // Which port and which program: the one detail that is about the user's own computer
        // and that they need in order to do anything about it.
        return problem is { Code: ProblemCodes.ServicePortInUse or ProblemCodes.SitesSecurePortInUse, Detail: { } detail }
            ? $"{text} {LeftToRight($"({detail})")}"
            : text;
    }

    /// <summary>
    /// Keeps a detail in its own reading order. A port and a program's name are left-to-right, and
    /// inside an Arabic sentence their numbers and brackets would otherwise change places.
    /// </summary>
    /// <remarks>A mark on each side. WPF does not lay out the embedding and isolate characters.</remarks>
    internal static string LeftToRight(string detail) => $"\u200E{detail}\u200E";

    /// <summary>
    /// Converts a problem code such as <c>configuration.file_corrupt</c> into the
    /// resource-key fragment <c>ConfigurationFileCorrupt</c>.
    /// </summary>
    private static string ToPascalCase(string code)
    {
        var builder = new StringBuilder(code.Length);
        var capitalizeNext = true;

        foreach (var character in code)
        {
            if (character is '.' or '_' or '-')
            {
                capitalizeNext = true;
                continue;
            }

            builder.Append(capitalizeNext
                ? char.ToUpper(character, CultureInfo.InvariantCulture)
                : character);

            capitalizeNext = false;
        }

        return builder.ToString();
    }
}
