using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes one Project's own configuration (`05`, CR-5).
/// </summary>
/// <remarks>
/// <para>
/// <b>JSON, one file per Project.</b> CR-5 settles the store and settles it in those words:
/// the storage lists of `10` are split by editability rather than by subject — operational
/// data never in JSON, human-editable configuration never in SQLite — and Project
/// Configuration is the thing a developer opens and edits. The registration row stays in
/// SQLite (<see cref="IProjectStore"/>); these are the values.
/// </para>
/// <para>
/// <b>Beside the application's own configuration, never inside the user's project
/// directory.</b> CR-5 says "one file per Project" and does not say where, and only one
/// reading survives the rest of `04`: a file written into the source tree would mean that
/// registering or importing a Project modified it, which `04` forbids in terms, and that
/// removing a Project either left litter behind or deleted a file inside a directory `04`
/// says removal must not touch. So the file lives under the application's configuration
/// directory, named for the Project's identifier. This is a reading of an unstated
/// location, and it is recorded here rather than assumed silently (Rule 10).
/// </para>
/// <para>
/// <b>Isolation is a property of the layout, not of caller discipline</b> (`14` §11.3). One
/// file per Project means no Project's configuration is reachable as a side effect of
/// loading another's — there is no shared document to read the wrong section of, and a
/// write that names the wrong Project produces a file the other Project never opens. A
/// single document holding every Project's settings would satisfy the same interface and
/// would make isolation a matter of everyone indexing correctly, forever.
/// </para>
/// <para>
/// <b>The values are opaque to this application.</b> `05` requires every Project to
/// maintain its own configuration and defines <b>no key</b> that a Project's configuration
/// contains — not one. So nothing here names a setting, exactly as
/// <see cref="PackageConfiguration"/> refuses to know what a port is: a Core that held a
/// vocabulary of what a Project can be configured with would grow a branch for the first
/// Project type that had two of something (Rule 3, Rule 10).
/// </para>
/// </remarks>
public interface IProjectConfigurationStore
{
    /// <summary>
    /// The configuration for one Project — empty when it has never been configured.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An absent file is an <b>empty configuration, reported as success</b>, and this is the
    /// one place where a Project deliberately behaves unlike a Package.
    /// <see cref="IPackageConfigurationStore"/> treats absence as damage because installation
    /// seeds that file from declared defaults, so a missing one means something removed it.
    /// Nothing seeds a Project's: `05` gives Project Configuration no defaults and no keys,
    /// so a Project that has never been configured genuinely has nothing, and reporting that
    /// as a fault would make every freshly registered Project look broken.
    /// </para>
    /// <para>
    /// A file that exists and cannot be read is a different answer and is reported as a
    /// failure. Answering it with an empty configuration would silently discard whatever the
    /// user had set, and the next write would make the loss permanent.
    /// </para>
    /// </remarks>
    Task<OperationResult<ProjectConfiguration>> ReadAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Writes one Project's configuration, replacing what was there.</summary>
    /// <remarks>
    /// <para>
    /// Written whole, and written atomically. `05` requires that invalid configuration
    /// cannot be applied and `14` §11.5 rule 3 requires that a configuration set is accepted
    /// whole or rejected whole — a half-applied set is exactly the partially configured
    /// state Rule 13 exists to prevent. The atomicity is the JSON store's replace-by-move;
    /// the whole-or-nothing is that this contract takes a complete set rather than one key.
    /// </para>
    /// <para>
    /// It writes the named Project's file and no other. That is what "changes to one Project
    /// shall not affect another" (`05`) means once it is a storage layout rather than a
    /// promise.
    /// </para>
    /// </remarks>
    Task<OperationResult> WriteAsync(
        ProjectConfiguration configuration,
        CancellationToken cancellationToken = default);

    /// <summary>Removes one Project's configuration file.</summary>
    /// <remarks>
    /// Called when a Project is removed. The file belongs to this application, not to the
    /// user — it sits in the application's configuration directory and was never part of the
    /// project's source tree — so deleting it is not the deletion `04` protects against, and
    /// leaving it behind would mean a Project registered later under a reused identifier
    /// inherited settings nobody gave it. Removing one that is not there succeeds, for the
    /// reason <see cref="IProjectStore.RemoveAsync"/> gives.
    /// </remarks>
    Task<OperationResult> RemoveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);
}

/// <summary>One Project's configuration values.</summary>
public sealed record ProjectConfiguration
{
    /// <summary>The Project these values belong to.</summary>
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// The values, as opaque key/value text.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `05` names no key a Project's configuration holds, so this application names none
    /// either. Typed properties here would be this build deciding what a Project is
    /// configured with — a decision `05` reserves and one that would be wrong for at least
    /// one of `04`'s four Project types.
    /// </para>
    /// <para>
    /// Text values rather than a variant type, for <see cref="PackageConfiguration"/>'s
    /// reason: what these mean is decided by whatever consumes them, and a Core that parsed
    /// them would be a Core that had to know what they were.
    /// </para>
    /// </remarks>
    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>What the user decided about the commands that run with it (CR-78).</summary>
    public IReadOnlyList<ConfiguredProcess> Processes { get; init; } = [];

    /// <summary>
    /// Where its own program answers on this computer, or null for a Project that a web server answers for
    /// (CR-79). Given once and kept, so that its address goes on leading to it.
    /// </summary>
    public int? AppPort { get; init; }

    /// <summary>
    /// Whether that program was last seen on <c>::1</c> only. Told "localhost", some choose the one and some
    /// the other, and a web server that asks at the wrong one waits before it asks at the right one.
    /// </summary>
    public bool AppIsOnIpv6 { get; init; }

    /// <summary>
    /// Whether the Project is still being made, or never was finished because DevServer ended first (CR-88).
    /// Kept here, because what is left then looks like any other Project and does not start.
    /// </summary>
    public bool IsUnfinished { get; init; }

    /// <summary>
    /// Whether what is unfinished is only its preparing. Its files are the user's then: it is prepared again, and
    /// never made again.
    /// </summary>
    public bool IsPreparing { get; init; }

    /// <summary>
    /// A database that was made for it and did not get its tables yet, or null. Without this it would be taken for
    /// a complete one the next time.
    /// </summary>
    public string? UnfilledDatabase { get; init; }

    /// <summary>
    /// Folders that were not there although the work that gives them was done, because this Project keeps them
    /// elsewhere. They are not missed again.
    /// </summary>
    public IReadOnlyList<string> NotMissed { get; init; } = [];
}
