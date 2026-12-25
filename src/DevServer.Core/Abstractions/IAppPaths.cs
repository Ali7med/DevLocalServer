using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The locations the application reads from and writes to.
/// </summary>
/// <remarks>
/// <para>
/// Declared here so that no layer builds a path itself, and so that no machine-specific
/// path is ever compiled in. Resolution happens once, in Infrastructure, at startup
/// stage 4 (14-SOLUTION_ARCHITECTURE.md §14.2).
/// </para>
/// <para>
/// 11-NON_FUNCTIONAL_REQUIREMENTS.md requires application data to be protected from
/// unintended modification; nothing is ever written to the installation directory,
/// which is not writable for a standard user.
/// </para>
/// </remarks>
public interface IAppPaths
{
    /// <summary>Roaming user data: human-editable configuration (10-TECHNOLOGY_STACK.md).</summary>
    string ConfigurationDirectory { get; }

    /// <summary>Local user data: the operational store, which grows and is machine-specific.</summary>
    string DataDirectory { get; }

    /// <summary>Rolling log files. Never beside the executable.</summary>
    string LogDirectory { get; }

    /// <summary>Default location for retrieved package artifacts (the Local Cache Repository).</summary>
    string DefaultDownloadDirectory { get; }

    /// <summary>
    /// Where installed Packages live. Every versioned root is derived from this.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Under local user data, not beside the executable and not under Program Files.
    /// `11-NON_FUNCTIONAL_REQUIREMENTS.md` requires application data to be protected from
    /// unintended modification, and the installation directory is not writable for a
    /// standard user — so a packages root there would make every install fail, or force
    /// the elevation `docs/history/13-IMPLEMENTATION_PLAN.md` and CR-13 exist to avoid. The application
    /// runs as a standard user; the one place it can create version-isolated roots without
    /// asking for privilege is its own local data.
    /// </para>
    /// <para>
    /// Local rather than roaming, for the same reason as
    /// <see cref="DataDirectory"/>: an installed tool is machine-specific and large, and
    /// roaming it would copy an entire runtime across the network at every sign-in.
    /// </para>
    /// <para>
    /// The base directory only. Nothing composes a destination from it except the Version
    /// Manager, which derives one root per version — that single derivation is what makes
    /// `03`'s version isolation hold by construction rather than by every caller building
    /// the same path the same way.
    /// </para>
    /// </remarks>
    string PackagesDirectory { get; }

    /// <summary>
    /// Where Packages that host data keep it. Every package-data directory derives from
    /// this.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-29b. A Package may declare <c>{dataDir}</c>, and until this existed no contract
    /// reported such a location and no layer was permitted to compose one — so an install
    /// needing it failed inside step resolution, after approval and after a download.
    /// </para>
    /// <para>
    /// <b>Outside <see cref="PackagesDirectory"/>, not beneath it.</b> An update installs
    /// into a new versioned root (CR-23); data kept inside a versioned root would be left
    /// behind by every update, which is the operation destroying what it exists to
    /// preserve. It is also what lets removal delete an installation without taking the
    /// user's databases with it (CR-14 rule 2).
    /// </para>
    /// <para>
    /// The base directory only, as with <see cref="PackagesDirectory"/>: the per-Package
    /// derivation belongs to the Version Manager, so no two callers can compose it
    /// differently.
    /// </para>
    /// </remarks>
    string PackageDataDirectory { get; }

    /// <summary>
    /// Where Packages that declare <see cref="Domain.PackagePlacement.Shared"/> are
    /// installed. Every shared root derives from this.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-30. Under the user's local application data like everything else this application
    /// writes, because CR-13 refused elevation and a standard user cannot write to a
    /// machine-wide program directory. The tools land somewhere the user owns and the user's
    /// own <c>PATH</c> points at them, which is what a developer's shell reads anyway.
    /// </para>
    /// <para>
    /// <b>Separate from <see cref="PackagesDirectory"/> rather than a folder inside it.</b>
    /// These are the directories a developer will put on their <c>PATH</c> and open by hand;
    /// mixing them into the versioned store would make this application's internal layout
    /// part of a path the user types, and it could then never be reorganized.
    /// </para>
    /// </remarks>
    string SharedProgramsDirectory { get; }

    /// <summary>The Application Configuration file.</summary>
    string ApplicationSettingsFile { get; }

    /// <summary>The operational database file.</summary>
    string OperationalStoreFile { get; }

    /// <summary>Read-only content shipped with the application (declarations and defaults).</summary>
    string InstallationContentDirectory { get; }

    /// <summary>
    /// Creates the writable directories if they are absent and confirms they can be
    /// written to. Startup stage 4; failure is fatal, because an application that cannot
    /// write cannot record what went wrong.
    /// </summary>
    OperationResult EnsureDirectories();
}
