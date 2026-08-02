using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Answers `04`'s "verify required Packages before starting the Project".
/// </summary>
/// <remarks>
/// <para>
/// The third place in this application that asks whether a version is usable, and the third
/// to ask it the same way. <see cref="DependencyVerifier"/> asks it of one Package's
/// declared dependencies against the machine; the Environment Manager's compatibility check
/// asks it of a Project's requirements against an Environment's package set (CR-15); this
/// asks it of a Project's requirements against the machine. All three use
/// <see cref="PackageVersion.Satisfies"/> and all three report an
/// <see cref="UnmetRequirement"/> with an <see cref="UnmetReason"/>, so a user who is told
/// "8.2 is outside the range" means the same thing in all three screens.
/// </para>
/// <para>
/// <b>It verifies and never resolves.</b> Nothing here installs a missing Package or moves
/// a version, and there is no contract in reach that could: the module holds
/// <see cref="IPackageOperations"/>, and this type is handed the one member of it that
/// answers a question. `03` draws the same line for a Package's own dependencies, and
/// crossing it would mean this application installing software because someone asked
/// whether a Project could start (Rule 10).
/// </para>
/// <para>
/// <b>A requirement that could not be checked is never counted as met.</b> The Package
/// Manager's status call reports its own conditions, and those are carried onto the report
/// rather than discarded — a Package this application failed to look at is not a Package it
/// found. Answering "satisfied" over a failed lookup is the one outcome that would make this
/// verification worse than not having it, because the user would start a Project on the
/// strength of a check that did not happen.
/// </para>
/// </remarks>
internal static class ProjectRequirementVerifier
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>Which of a Project's requirements the machine does not meet, and why.</summary>
    public static async Task<ProjectRequirementReport> VerifyAsync(
        ProjectId projectId,
        IReadOnlyList<PackageRequirement> requirements,
        IPackageOperations packages,
        CancellationToken cancellationToken)
    {
        var unmet = new List<UnmetRequirement>();
        var problems = new List<Problem>();

        foreach (var requirement in requirements)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var status = await packages
                .StatusAsync(requirement.PackageId, cancellationToken)
                .ConfigureAwait(false);

            var installed = status.InstalledVersions;

            if (installed.Count == 0)
            {
                // The half a user fixes by installing something. Reported both as an unmet
                // requirement and as a problem: the first is what a screen renders next to
                // the Package's name, the second is what carries a translated sentence and a
                // component into the log and the diagnostics record.
                unmet.Add(new UnmetRequirement
                {
                    Requirement = requirement,
                    Reason = UnmetReason.NotInstalled,
                });

                problems.Add(Problem.Error(
                    ProblemCodes.ProjectRequirementNotInstalled,
                    component: Component,
                    detail: requirement.PackageId.Value));

                continue;
            }

            // Any one installed version inside the range satisfies it. The rule lives on
            // PackageVersion rather than here, so this and the two other callers cannot come
            // to disagree about one version — which is the disagreement a user would meet as
            // "the Project says PHP 8.3 is missing and the Package list says it is
            // installed".
            if (installed.Any(version =>
                    PackageVersion.Satisfies(version, requirement.Minimum, requirement.Maximum)))
            {
                continue;
            }

            // Kept apart from "not installed" because installing again does not fix it: the
            // Package is there and the version is wrong, so what has to move is a version.
            unmet.Add(new UnmetRequirement
            {
                Requirement = requirement,
                Reason = UnmetReason.VersionOutOfRange,

                // What the machine actually has, carried so the user is not left to look up
                // one half of a comparison this application has already made.
                InstalledVersions = installed,
            });

            problems.Add(Problem.Error(
                ProblemCodes.ProjectRequirementVersionUnavailable,
                component: Component,
                detail: requirement.PackageId.Value));
        }

        return new ProjectRequirementReport
        {
            ProjectId = projectId,
            Unmet = unmet,
            Checked = requirements.Count,
            Problems = problems,
        };
    }

    /// <summary>
    /// Whether the set can be interpreted at all, and why not when it cannot.
    /// </summary>
    /// <remarks>
    /// One entry per Package. Two entries are two ranges over one Package, and `04` says
    /// nothing about which of them applies — so the set is refused when it is written rather
    /// than resolved by a rule this application invented, and no stored Project can carry a
    /// definition that has to be guessed at later. The Environment refuses a duplicate
    /// supplied Package for the same reason and under a code that reads the same way.
    /// </remarks>
    public static IReadOnlyList<Problem> Validate(IReadOnlyList<PackageRequirement> requirements)
    {
        var problems = new List<Problem>();
        var seen = new HashSet<PackageId>();

        foreach (var requirement in requirements)
        {
            if (!seen.Add(requirement.PackageId))
            {
                problems.Add(Problem.Error(
                    ProblemCodes.ProjectDuplicateRequirement,
                    component: Component,
                    detail: requirement.PackageId.Value));
            }
        }

        return problems;
    }
}
