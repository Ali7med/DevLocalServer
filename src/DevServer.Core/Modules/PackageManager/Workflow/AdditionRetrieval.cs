using DevServer.Core.Abstractions;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>Fetches the modules a plan adds, the way every other file is fetched (CR-62).</summary>
internal static class AdditionRetrieval
{
    /// <summary>Where each one is, by its integrity reference. All of them, or a failure.</summary>
    public static async Task<OperationResult<IReadOnlyDictionary<string, string>>> RetrieveAsync(
        IRepositoryOperations repository,
        StepPlan plan,
        CancellationToken cancellationToken)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var addition in plan.Additions)
        {
            var retrieved = await repository.RetrieveAsync(
                new ArtifactRequest
                {
                    PackageId = addition.PackageId,
                    Version = addition.Version,
                    Location = addition.Artifact.Location,
                    AlternativeLocations = addition.Artifact.AlternativeLocations,
                    IntegrityReference = addition.Artifact.IntegrityReference,
                },
                progress: null,
                cancellationToken).ConfigureAwait(false);

            if (!retrieved.IsSuccess || retrieved.Value is null)
            {
                return retrieved.IsCancelled ? OperationResult<IReadOnlyDictionary<string, string>>.Cancelled() : OperationResult<IReadOnlyDictionary<string, string>>.Failure([.. retrieved.Problems]);
            }

            paths[addition.Artifact.IntegrityReference] = retrieved.Value.LocalPath;
        }

        return OperationResult<IReadOnlyDictionary<string, string>>.Success(paths);
    }

    public static IEnumerable<ApprovalEffect> Effects(StepPlan? plan) =>
        (plan?.Additions ?? []).Select(addition => new ApprovalEffect
        {
            Kind = ApprovalEffectKind.Retrieve,
            Target = addition.Artifact.Location,
            PackageId = addition.PackageId,
        });
}
