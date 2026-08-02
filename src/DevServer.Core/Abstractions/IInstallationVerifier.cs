using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Checks that an installation is still what its record says it is.
/// </summary>
/// <remarks>
/// <para>
/// This exists so that repair can be <em>verified</em> rather than merely run. `13`
/// slice 2.13 requires the check, and the reason is the failure it prevents: a repair
/// that reports success without looking tells the user to stop investigating a problem
/// that is still there, and costs this application the next report they would have made.
/// </para>
/// <para>
/// The record is the reference, not the current declaration (§10.4). A declaration is
/// shipped content that changes with every application update, so checking against it
/// would report a layout change as damage — and would report real damage as fine
/// whenever the two happened to differ in the same place.
/// </para>
/// </remarks>
public interface IInstallationVerifier
{
    /// <summary>
    /// The paths the record claims that are not present, relative to the versioned root.
    /// </summary>
    /// <remarks>
    /// Relative, because the result is read at the presentation boundary and `11` forbids
    /// surfacing machine internals. An empty list means the installation matches its
    /// record — which is a weaker statement than "it works", and deliberately so: this
    /// contract asserts presence, never behaviour.
    /// </remarks>
    Task<IReadOnlyList<string>> MissingPathsAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default);
}
