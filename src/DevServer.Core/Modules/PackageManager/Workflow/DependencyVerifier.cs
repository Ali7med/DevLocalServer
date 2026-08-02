using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Checks that a Package's requirements are met and that nothing installed conflicts
/// with it.
/// </summary>
/// <remarks>
/// <para>
/// Verification, never resolution. `03` asks whether the requirements are satisfied; it
/// does not ask this application to install something the user did not choose. Doing so
/// would be a capability nothing in `01` requests, added on assumption — Rule 10.
/// </para>
/// <para>
/// Reads installed state through the Version Manager, which is the edge `02` permits
/// (Package Manager → Version Manager). Reaching the store directly would work and
/// would be an edge the specification does not have.
/// </para>
/// </remarks>
internal sealed class DependencyVerifier
{
    private readonly IVersionManager _versions;

    public DependencyVerifier(IVersionManager versions) => _versions = versions;

    public async Task<DependencyReport> VerifyAsync(
        DependencyCheckRequest request,
        CancellationToken cancellationToken)
    {
        var unmet = new List<UnmetRequirement>();

        foreach (var requirement in request.Requires)
        {
            var installed = await _versions
                .InstalledAsync(requirement.PackageId, cancellationToken)
                .ConfigureAwait(false);

            var versions = installed.Select(record => record.Version).ToArray();

            if (versions.Length == 0)
            {
                unmet.Add(new UnmetRequirement
                {
                    Requirement = requirement,
                    Reason = UnmetReason.NotInstalled,
                });

                continue;
            }

            // The range rule lives on PackageVersion because the Environment Manager asks
            // the same question of a different set (CR-15). Keeping a private copy here is
            // how the two would come to disagree about one version.
            if (!versions.Any(version =>
                    PackageVersion.Satisfies(version, requirement.Minimum, requirement.Maximum)))
            {
                // Distinguished from "not installed" because the user's next action
                // differs: this one means installing again will not help, and a report
                // that conflated the two would send them round a loop.
                unmet.Add(new UnmetRequirement
                {
                    Requirement = requirement,
                    Reason = UnmetReason.VersionOutOfRange,
                    InstalledVersions = versions,
                });
            }
        }

        var conflicts = new List<PackageConflict>();

        foreach (var conflict in request.ConflictsWith)
        {
            var installed = await _versions
                .InstalledAsync(conflict.PackageId, cancellationToken)
                .ConfigureAwait(false);

            // A declared incompatibility only matters if the other Package is actually
            // present. Reporting it otherwise would be a warning about a situation the
            // user is not in.
            if (installed.Count > 0)
            {
                conflicts.Add(conflict);
            }
        }

        return new DependencyReport
        {
            PackageId = request.PackageId,
            Unmet = unmet,
            Conflicts = conflicts,
        };
    }
}
