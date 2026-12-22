using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>One kind, whose mark is a file called <c>acme.lock</c>.</summary>
internal sealed class FakeProjectTypes : IProjectTypeSource
{
    public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
        [
            new ProjectTypeMarks
            {
                Type = ProjectType.TryCreate("acme", out var type) ? type.Value : default,
                Name = "Acme",
                All = ["acme.lock"],
            },
        ]));
}
