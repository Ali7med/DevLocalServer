using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Suggests nothing unless told to, which is what a kind the user typed gets.</summary>
internal sealed class FakeProjectEnvironmentSetup : IProjectEnvironmentSetup
{
    public ProjectEnvironmentOutcome Outcome { get; set; } = new();

    public List<ProjectId> Asked { get; } = [];

    public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Asked.Add(projectId);
        return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Success(Outcome));
    }
}
