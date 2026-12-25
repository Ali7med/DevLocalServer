using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Puts together what somebody who helps needs to see, for a user to hand over.
/// </summary>
/// <remarks>
/// Nothing is sent. What is saved is exactly what <see cref="CollectAsync"/> answered, so the user can be
/// shown all of it before a file exists.
/// </remarks>
public interface IProblemReports
{
    /// <summary>
    /// Reads the versions, what is installed, the last operations, what diagnostics last found and the end of
    /// each log. Secrets and the user's name are taken out before this returns.
    /// </summary>
    Task<ProblemReport> CollectAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves it as one zip file in a folder, and answers where.</summary>
    Task<OperationResult<string>> SaveAsync(ProblemReport report, string folder, CancellationToken cancellationToken = default);
}

/// <param name="At">When it was put together.</param>
/// <param name="Parts">The files in the zip, the summary first.</param>
public sealed record ProblemReport(DateTimeOffset At, IReadOnlyList<ProblemReportPart> Parts);

public sealed record ProblemReportPart(string Name, string Text);
