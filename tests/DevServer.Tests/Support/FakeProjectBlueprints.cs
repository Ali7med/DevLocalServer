using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeProjectBlueprints : IProjectBlueprints
{
    public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WantedPackage>>([]);

    /// <summary>What every folder describes, or null.</summary>
    public ProjectBlueprint? Blueprint { get; set; }

    public bool IsMet { get; set; }

    public int Built { get; private set; }

    public OperationResult<BlueprintOutcome> Result { get; set; } =
        OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome { EnvironmentName = "Runtime 1" });

    public Task<OperationResult<string>> WriteAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        Blueprint = new ProjectBlueprint { Packages = [] };
        IsMet = true;
        return Task.FromResult(OperationResult<string>.Success("devserver.json"));
    }

    public Task<ProjectBlueprint?> ReadAsync(string folder, CancellationToken cancellationToken = default) => Task.FromResult(Blueprint);

    public Task<bool> IsMetAsync(ProjectId projectId, ProjectBlueprint blueprint, CancellationToken cancellationToken = default) => Task.FromResult(IsMet);

    public Task<OperationResult<BlueprintOutcome>> BuildAsync(
        ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Built++;
        IsMet = Result.IsSuccess;
        return Task.FromResult(Result);
    }
}
