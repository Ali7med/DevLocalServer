using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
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

    public Task<OperationResult<ProjectEnvironmentOutcome>> ChooseAgainAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        ChosenAgain++;
        return SetUpAsync(projectId, cancellationToken);
    }

    /// <summary>How often another one was chosen for a Project that had one.</summary>
    public int ChosenAgain { get; private set; }

    /// <summary>One more, that the Project does not have yet.</summary>
    public ProjectRuntime? Unused { get; set; }

    public Task<IReadOnlyList<ProjectRuntime>> RuntimesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProjectRuntime>>([.. new[] { Runtime, Unused }.OfType<ProjectRuntime>()]);

    public Task<OperationResult<ProjectEnvironmentOutcome>> UseRuntimeAsync(
        ProjectId projectId, PackageId packageId, string version, CancellationToken cancellationToken = default)
    {
        Used.Add($"{packageId.Value} {version}");

        if (RuntimeRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Failure(refusal));
        }

        if (Runtime?.PackageId == packageId)
        {
            Runtime = Runtime with { Version = version };
        }

        return Task.FromResult(OperationResult<ProjectEnvironmentOutcome>.Success(new ProjectEnvironmentOutcome { EnvironmentName = version }));
    }

    /// <summary>The Package asked for by name, with its version.</summary>
    public string? Chosen { get; private set; }

    public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId, SuppliedPackage chosen, CancellationToken cancellationToken = default)
    {
        Chosen = $"{chosen.PackageId.Value} {chosen.Version}";
        return SetUpAsync(projectId, cancellationToken);
    }

    /// <summary>What it is still at. Nothing usually, and then it answers at once.</summary>
    public Task Waits { get; set; } = Task.CompletedTask;

    public async Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Asked.Add(projectId);
        await Waits;
        return OperationResult<ProjectEnvironmentOutcome>.Success(Outcome);
    }
}
