using DevServer.App.Resources;
using DevServer.Core.Results;

namespace DevServer.App.Presentation;

/// <summary>Says how work on a database ended.</summary>
internal static class DatabaseText
{
    private const int LongestReason = 300;

    /// <summary>What came of it, and why. A file from somebody else is only mended by who knows what the server said.</summary>
    public static string Describe(OperationResult result, string fallback)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Its own words are all there is to know, such as which right an account does not have.
        if (result.Problems is [{ Code: ProblemCodes.DatabaseCommandFailed, Detail.Length: > 0 } said, ..])
        {
            return $"{fallback} {Reason(said)}";
        }

        var text = OperationText.Describe(result, fallback);

        // These say what became of the database, and what comes after them is the reason.
        return result.Problems is
            [
                {
                    Code: ProblemCodes.DatabaseImportUndone or ProblemCodes.DatabaseImportPutBack or
                        ProblemCodes.DatabaseImportLeft or ProblemCodes.DatabaseImportIncomplete or ProblemCodes.DatabaseNotDeleted or
                        ProblemCodes.DatabaseMayNotCreate,
                },
                var reason, ..
            ]
            ? $"{text} {Reason(reason)}"
            : text;
    }

    /// <summary>Why a server could not be asked. What it said tells a wrong password from everything else.</summary>
    public static string Refused(OperationResult result, string fallback)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Problems is [var first, ..] ? Reason(first) : fallback;
    }

    private static string Reason(Problem problem) =>
        problem is { Code: ProblemCodes.DatabaseCommandFailed, Detail: { Length: > 0 } said }
            ? Strings.Format(nameof(Strings.Databases_ServerSaid), ProblemText.LeftToRight(LineOf(said)))
            : ProblemText.Describe(problem);

    /// <summary>The line that says what is wrong. Some servers repeat the statement around it.</summary>
    private static string LineOf(string said)
    {
        var lines = said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.LastOrDefault(line => line.Contains("ERROR", StringComparison.Ordinal) || line.Contains("Failed:", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? string.Empty;

        return line.Length > LongestReason ? line[..LongestReason] + "…" : line;
    }
}
