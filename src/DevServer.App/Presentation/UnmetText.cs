using DevServer.App.Resources;
using DevServer.Core.Modules.PackageManager;

namespace DevServer.App.Presentation;

/// <summary>Turns an unmet requirement into a sentence naming the Package and why.</summary>
/// <remarks>
/// The same boundary <see cref="ProblemText"/> occupies (`14` §17.3 rule 5). Used wherever
/// this application reuses <see cref="UnmetRequirement"/> — required-package verification
/// and Environment compatibility both do, by design, so there is one sentence for "unmet"
/// rather than a copy per screen.
/// </remarks>
internal static class UnmetText
{
    public static string Describe(UnmetRequirement unmet)
    {
        ArgumentNullException.ThrowIfNull(unmet);

        var packageId = unmet.Requirement.PackageId.Value;

        return unmet.Reason == UnmetReason.NotInstalled
            ? Strings.Format("Unmet_NotInstalled", packageId)
            : Strings.Format(
                "Unmet_VersionOutOfRange",
                packageId,
                unmet.InstalledVersions.Count == 0
                    ? string.Empty
                    : string.Join(", ", unmet.InstalledVersions));
    }
}
