namespace DevServer.Core.Modules.HealthManager;

/// <summary>
/// The problem categories Version 1 detects.
/// </summary>
/// <remarks>
/// <para>
/// These are exactly the five `07-DIAGNOSTICS_AND_REPAIR.md` lists, and the enumeration is
/// closed for the same reason the restore-point one is: a category is a promise to the
/// user about what this application looks at, and a sixth added in passing would be a
/// promise nobody reviewed.
/// </para>
/// <para>
/// A category existing here does not mean it can run today. Two of them describe subjects
/// that Phase 3 introduces, and a run reports those as not assessed rather than as clean —
/// see <see cref="DiagnosticReport.NotAssessed"/>. Reporting "no problems" for a subject
/// nothing looked at is the failure `14` §13.1 rule 3 exists to prevent.
/// </para>
/// </remarks>
public enum DiagnosticCategory
{
    /// <summary>A Package a Project or the catalog expects is not installed, or its files are gone.</summary>
    MissingPackage = 1,

    /// <summary>Configuration that exists but cannot be applied.</summary>
    InvalidConfiguration = 2,

    /// <summary>A port a declared service needs is already taken by something else.</summary>
    PortConflict = 3,

    /// <summary>A Project references something it needs and does not have.</summary>
    MissingProjectDependency = 4,

    /// <summary>A service that should be answering is not.</summary>
    UnavailableService = 5,
}
