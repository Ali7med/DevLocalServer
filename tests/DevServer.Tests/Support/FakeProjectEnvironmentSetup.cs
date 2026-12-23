using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Suggests nothing unless told to, which is what a kind the user typed gets.</summary>
internal sealed class FakeProjectEnvironmentSetup : IProjectEnvironmentSetup
{
    public ProjectEnvironmentOutcome Outcome { get; set; } = new();

    public List<ProjectId> Asked { get; } = [];

    public ProjectRuntime? Runtime { get; set; }

    public Problem? RuntimeRefusal { get; set; }

    public List<string> Used { get; } = [];

    public Task<ProjectRuntime?> RuntimeAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Runtime);

    public Task<OperationResult<ProjectEnvironmentOutcome>> UseRuntimeAsync(
        ProjectId projectId, string version, CancellationToken cancellationToken = default)
    {
        Used.Add(version);

        if (RuntimeRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Failure(refusal));
        }

        Runtime = Runtime! with { Version = version };
        return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Success(new ProjectEnvironmentOutcome { EnvironmentName = version }));
    }

    public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Asked.Add(projectId);
        return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Success(Outcome));
    }
}
