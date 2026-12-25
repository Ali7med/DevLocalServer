using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>A problem report that is put together from nothing and saved nowhere.</summary>
internal sealed class FakeProblemReports : IProblemReports
{
    public ProblemReport Report { get; init; } = new(
        DateTimeOffset.UnixEpoch, [new ProblemReportPart("report.txt", "versions"), new ProblemReportPart("logs/web.txt", "a line")]);

    public Problem? Refusal { get; set; }

    public List<(ProblemReport Report, string Folder)> Saved { get; } = [];

    public Task<ProblemReport> CollectAsync(CancellationToken cancellationToken = default) => Task.FromResult(Report);

    public Task<OperationResult<string>> SaveAsync(ProblemReport report, string folder, CancellationToken cancellationToken = default)
    {
        if (Refusal is { } refusal)
        {
            return Task.FromResult(OperationResult<string>.Failure(refusal));
        }

        Saved.Add((report, folder));
        return Task.FromResult(OperationResult<string>.Success(Path.Combine(folder, "report.zip")));
    }
}
