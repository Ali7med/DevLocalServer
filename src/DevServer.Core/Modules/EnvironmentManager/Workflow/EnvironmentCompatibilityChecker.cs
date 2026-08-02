using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;

namespace DevServer.Core.Modules.EnvironmentManager.Workflow;

/// <summary>
/// Answers `05`'s "when compatible": can a Project's requirements be met by this Environment.
/// </summary>
/// <remarks>
/// <para>
/// CR-15: this is `03`'s dependency check aimed at the Environment's package set instead of
/// at the machine — the same <see cref="PackageRequirement"/> with its inclusive bounds, the
/// same <see cref="UnmetReason"/>, and the same rule that any one supplied version inside the
/// range satisfies it. The bound check itself is <see cref="PackageVersion.Satisfies"/>, which
/// is where it moved to so that this and the installed-package check cannot answer differently
/// about one version.
/// </para>
/// <para>
/// Configuration is deliberately not part of the criterion (CR-15). An Environment supplies
/// one configuration per Package because CR-5 puts it inside the versioned root, so two
/// Projects sharing an Environment share its port — and a Project that needs a different port
/// does not have an incompatibility to detect, it has a different Environment. Comparing them
/// would invent a Project requirement `04` does not define.
/// </para>
/// <para>
/// Nothing here reads or reports a Project identifier (CR-24). The requirements arrive as a
/// list because the Environment does not know, and must not need to know, whose they are: an
/// Environment several Projects share cannot hold a reference to one of them.
/// </para>
/// </remarks>
internal static class EnvironmentCompatibilityChecker
{
    /// <summary>Which of <paramref name="requirements"/> the Environment does not meet, and why.</summary>
    public static CompatibilityReport Check(
        DevelopmentEnvironment environment,
        IReadOnlyList<PackageRequirement> requirements)
    {
        var unmet = new List<UnmetRequirement>();

        foreach (var requirement in requirements)
        {
            var supplied = environment.Supplies
                .Where(candidate => candidate.PackageId == requirement.PackageId)
                .Select(candidate => candidate.Version)
                .ToArray();

            if (supplied.Length == 0)
            {
                // NotInstalled, the same value the installed check raises, because CR-15's
                // point is that there is one meaning of "unmet" here. The user's next action
                // is what the value encodes — add this Package to the Environment — and a
                // reason invented for this module would have to be mapped back onto that one
                // by every caller that already handles the other.
                unmet.Add(new UnmetRequirement
                {
                    Requirement = requirement,
                    Reason = UnmetReason.NotInstalled,
                });

                continue;
            }

            if (!supplied.Any(version =>
                    PackageVersion.Satisfies(version, requirement.Minimum, requirement.Maximum)))
            {
                // Reported apart from the above because the fix is elsewhere: this one is a
                // version the Project or the Environment has to move, and telling the user to
                // add a Package that is already supplied would send them round a loop.
                unmet.Add(new UnmetRequirement
                {
                    Requirement = requirement,
                    Reason = UnmetReason.VersionOutOfRange,

                    // What the Environment supplies, in the field the installed check uses
                    // for what the machine has. Same question, different set — the caller
                    // needs the versions it was compared against either way.
                    InstalledVersions = supplied,
                });
            }
        }

        return new CompatibilityReport
        {
            EnvironmentId = environment.Id,
            Unmet = unmet,
        };
    }
}
