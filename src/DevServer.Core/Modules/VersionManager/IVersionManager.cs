using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.VersionManager;

/// <summary>
/// The Version Manager's published contract: which versions of a Package are installed,
/// which one resolves, and where each one lives.
/// </summary>
/// <remarks>
/// <para>
/// A leaf module (`02`, §6.11): it depends on no other module, and Package Manager
/// depends on it. That direction is checked rather than trusted — an edge out of here
/// would fail the conformance suite.
/// </para>
/// <para>
/// Isolation is the responsibility that is easy to state and easy to lose. `03`
/// requires installing one version not to disturb another, and the only way to hold
/// that is for the layout to make sharing impossible rather than merely unintended.
/// </para>
/// </remarks>
public interface IVersionManager
{
    /// <summary>Every installed version of a Package, newest first.</summary>
    Task<IReadOnlyList<InstallationRecord>> InstalledAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every installed version of every Package, asked once. Those of one Package are newest first.
    /// </summary>
    Task<IReadOnlyList<InstallationRecord>> AllInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The version a consumer resolves to, given an optional explicit choice.
    /// </summary>
    /// <remarks>
    /// An explicit request for a version that is not installed is reported rather than
    /// quietly satisfied with a near neighbour: a Project pinned to one version and
    /// silently given another is the class of surprise Rule 12 exists to prevent.
    /// </remarks>
    Task<OperationResult<InstallationRecord>> ResolveAsync(
        PackageId packageId,
        string? requestedVersion = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets one installed version, after its files have been dealt with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Here rather than on the storage contract because this module owns what is
    /// installed, and the Package Manager reaches it through the one edge `02` permits.
    /// Reaching the store directly would work and would be an edge the specification does
    /// not have.
    /// </para>
    /// <para>
    /// Called after the deletion, never before. A record removed first, followed by a
    /// deletion that fails, leaves files on disk that nothing knows about — unreachable by
    /// removal, unreachable by repair, and invisible to the user until they find the
    /// directory by hand.
    /// </para>
    /// </remarks>
    Task<OperationResult> ForgetAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The directory one version of a Package occupies, derived rather than stored.
    /// </summary>
    /// <remarks>
    /// Derived, so two versions cannot collide by construction. A layout that placed
    /// versions by any rule that could produce the same path twice would make `03`'s
    /// isolation requirement depend on nobody making a mistake.
    /// </remarks>
    string VersionedRoot(string installRoot, PackageId packageId, string version);

    /// <summary>
    /// The installed Packages that require <paramref name="packageId"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-29a. The register described this as a fact "the Version Manager answers" while
    /// no member answered it, so <see cref="Abstractions.RemovalPlanRequest.Dependants"/>
    /// was empty on every removal — a user approving a removal without being told what it
    /// breaks, which is the one thing CR-14 rule 5 exists to guarantee against.
    /// </para>
    /// <para>
    /// This module owns what is installed and may not read a declaration; the declared
    /// half arrives through <see cref="Abstractions.IDeclaredRequirementSource"/>. Here
    /// rather than on the Package Manager because the Package Manager reaches *this*
    /// module (`02`) and the reverse edge does not exist.
    /// </para>
    /// <para>
    /// <b>Named, never used to block</b> (CR-14 rule 5). A dependant is a sentence in an
    /// approval, not a veto — the user decides whether breaking it is acceptable, because
    /// they are the only one who knows what they are about to do next.
    /// </para>
    /// </remarks>
    Task<OperationResult<IReadOnlyList<PackageId>>> DependantsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The directory one Package's data occupies, derived rather than stored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-29b. Keyed by Package and <b>not by version</b>, which is the whole point of it:
    /// CR-23 answered that an update installs into a new versioned root, so data kept
    /// under that root would be abandoned by every update — the developer's databases left
    /// behind in the old folder while the new version starts empty. One directory spanning
    /// versions is what makes an update preserve what it exists to preserve.
    /// </para>
    /// <para>
    /// Outside the versioned root also satisfies CR-14 rule 2: removal derives its
    /// deletions from the installation record and never reaches here, so the data survives
    /// the Package being removed and is reported instead of deleted.
    /// </para>
    /// <para>
    /// Beside <see cref="VersionedRoot"/> for the same reason that member exists — one
    /// derivation, so no two callers can compose the same path differently.
    /// </para>
    /// </remarks>
    string DataRoot(string dataRoot, PackageId packageId);

    /// <summary>
    /// The directory a <see cref="PackagePlacement.Shared"/> Package occupies, derived
    /// rather than stored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-30. <b>No version component, and that is the definition rather than an
    /// omission.</b> A shared tool is the one the developer's shell resolves, so exactly one
    /// of it exists; a path carrying a version would allow two, which is the defect the
    /// placement was introduced to prevent.
    /// </para>
    /// <para>
    /// Beside <see cref="VersionedRoot"/> and <see cref="DataRoot"/> so that all three
    /// derivations sit in one place. That is what stops a caller composing a shared
    /// destination out of the packages root, which would put the tool inside this
    /// application's data and off the user's <c>PATH</c> while looking correct.
    /// </para>
    /// </remarks>
    string SharedRoot(string sharedRoot, PackageId packageId);

    /// <summary>
    /// Makes one installed version the one the user's shell resolves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Here because this module already owns which version resolves
    /// (<see cref="ResolveAsync"/>); making it resolve for the operating system as well is
    /// the same question asked by a different consumer, and answering it anywhere else would
    /// be a second selection rule beside this one.
    /// </para>
    /// <para>
    /// <b>Every other version of the same Package comes off the path first.</b> Adding the
    /// chosen one without removing the others would leave the outcome decided by their order
    /// — the user would set a default and get whichever version happened to be earlier, with
    /// the application reporting that the change succeeded.
    /// </para>
    /// <para>
    /// The user's path only, never the machine's: CR-13 refused elevation and CR-30 records
    /// <c>HKEY_CURRENT_USER</c> as the boundary. That is the path a developer's shell reads
    /// anyway, and it is one they can undo without an administrator.
    /// </para>
    /// <para>
    /// Reports rather than throws when the version is not installed. The list a user chose
    /// from may have been read before a removal, and asking them to make a vanished
    /// installation the default is a stale-screen problem, not an exceptional one.
    /// </para>
    /// </remarks>
    Task<OperationResult> MakeDefaultAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Which installed version, if any, the user's shell currently resolves.
    /// </summary>
    /// <remarks>
    /// Read from the search path rather than remembered, because the user may have edited it
    /// by hand between operations. A remembered answer would show a default this application
    /// set once and the shell stopped honouring.
    /// </remarks>
    Task<string?> DefaultVersionAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);
}
