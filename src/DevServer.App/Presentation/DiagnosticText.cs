using DevServer.App.Resources;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns a diagnostic category, finding or unassessed reason into text a user can read.
/// </summary>
/// <remarks>
/// The same boundary <see cref="ProblemText"/> occupies (`14` §17.3 rule 5). A
/// <see cref="DiagnosticFinding.Code"/> and an <see cref="UnassessedCategory.ReasonCode"/>
/// are both stable keys from the same vocabulary <see cref="ProblemText"/> already
/// resolves — this type wraps them as a <see cref="Problem"/> rather than duplicating the
/// lookup, so there is one place a diagnostic sentence can be read or changed.
/// </remarks>
internal static class DiagnosticText
{
    public static string Category(DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.MissingPackage => Strings.Diagnostics_Category_MissingPackage,
        DiagnosticCategory.InvalidConfiguration => Strings.Diagnostics_Category_InvalidConfiguration,
        DiagnosticCategory.PortConflict => Strings.Diagnostics_Category_PortConflict,
        DiagnosticCategory.MissingProjectDependency => Strings.Diagnostics_Category_MissingProjectDependency,
        DiagnosticCategory.UnavailableService => Strings.Diagnostics_Category_UnavailableService,
        _ => Strings.Diagnostics_Category_MissingPackage,
    };

    /// <summary>What a finding says, by way of the same boundary every other problem uses.</summary>
    public static string Describe(DiagnosticFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        return ProblemText.Describe(Problem.Warning(finding.Code, component: finding.Component));
    }

    /// <summary>Why a category was not assessed.</summary>
    public static string Describe(UnassessedCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);

        return ProblemText.Describe(Problem.Warning(category.ReasonCode));
    }
}
