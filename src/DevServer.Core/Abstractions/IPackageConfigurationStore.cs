using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes a Package's configuration values (CR-5).
/// </summary>
/// <remarks>
/// <para>
/// JSON, one file <b>inside the versioned root</b>. `10` requires exactly one
/// authoritative location per datum and forbids human-editable configuration in SQLite;
/// this is that location, and SQLite holds the installation record only.
/// </para>
/// <para>
/// Inside the root rather than beside it, because three properties then hold without
/// anyone arranging them: two installed versions carry different ports without
/// interfering (`03` isolation, by construction); a failed update restores the file,
/// because the restore point already captures the configuration under that root (CR-23);
/// and removing the version removes its settings, which is what CR-14 rule 1 already says
/// happens to configuration inside the root.
/// </para>
/// <para>
/// These are the <em>values</em>. The rendered technology file — <c>php.ini</c>,
/// <c>server.ini</c> — is derived from them by <c>renderTemplate</c> and is authoritative
/// nowhere. Treating the rendered file as the authority instead would require this
/// application to parse a format it deliberately does not know (Rule 3), and would leave
/// repair unable to repair the file most likely to be broken.
/// </para>
/// </remarks>
public interface IPackageConfigurationStore
{
    /// <summary>
    /// The configuration for one installed version, or a reported problem when absent.
    /// </summary>
    /// <remarks>
    /// Absent is a reported condition rather than an empty configuration. An installation
    /// whose configuration file has gone is damaged — `07`'s business — and answering with
    /// defaults would repair it silently, discarding whatever the user had set and leaving
    /// no trace that anything was wrong.
    /// </remarks>
    Task<OperationResult<PackageConfiguration>> ReadAsync(
        PackageId packageId,
        string version,
        string versionedRoot,
        CancellationToken cancellationToken = default);

    /// <summary>Writes the configuration for one installed version.</summary>
    /// <remarks>
    /// Written atomically. A configuration file truncated by a crash mid-write is an
    /// installation that no longer starts and cannot say why — and unlike a failed
    /// download, there is nothing to retry against.
    /// </remarks>
    Task<OperationResult> WriteAsync(
        PackageConfiguration configuration,
        string versionedRoot,
        CancellationToken cancellationToken = default);
}

/// <summary>One installed version's configuration values.</summary>
public sealed record PackageConfiguration
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>
    /// The values, keyed by the placeholder name the declaration uses.
    /// </summary>
    /// <remarks>
    /// Keyed by placeholder — <c>port</c>, <c>dataDir</c> — rather than by anything this
    /// application defines, because these feed <c>renderTemplate</c> and the Core must not
    /// hold a vocabulary of what a Package can be configured with (Rule 3). A Core that
    /// knew what a port was would grow a branch for the first Package that had two.
    /// </remarks>
    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>
    /// The revision of the declaration whose defaults seeded this file.
    /// </summary>
    /// <remarks>
    /// Kept so a later read can tell that the declaration has changed since — and report
    /// it, rather than assume the file still describes what the declaration now expects.
    /// </remarks>
    public required string DeclarationRevision { get; init; }
}
