using System.Diagnostics.CodeAnalysis;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Captures the state a modifying operation is about to change, and puts that state
/// back when the operation fails.
/// </summary>
/// <remarks>
/// <para>
/// Rule 13 and `07` require the environment to be "preserved as safely as possible" on
/// failure. Preservation with no captured prior state is a wish, not a mechanism
/// (14-SOLUTION_ARCHITECTURE.md §6.12): this is the mechanism, and C43 is the rule it
/// exists to satisfy — an operation that alters state it did not create captures that
/// state first.
/// </para>
/// <para>
/// Declared in the Core and realized in Infrastructure (§6.13, "Recovery contracts").
/// Nothing here names a file, a directory or a storage product: a Core that knew where a
/// point lives would be a Core that could only be tested against a real disk, and Rule 3
/// forbids the technology knowledge either way. Paths appear only as data that the
/// realization resolves and proves contained.
/// </para>
/// <para>
/// The realization owns exactly two dangerous powers — writing over a file and deleting
/// one — so every path it acts on must be proven to sit inside the versioned root the
/// point was captured from. A restore-point service that can be pointed outside its own
/// root is a delete-anything primitive wearing a recovery contract.
/// </para>
/// </remarks>
public interface IRestorePointService
{
    /// <summary>
    /// Captures the prior state of one installed version, before an operation changes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Capture is all or nothing. A capture that copied three of four configuration files
    /// and reported success would let the pipeline proceed believing it is protected,
    /// which is worse than not capturing at all: the operation would run, fail, and
    /// restore an environment that never existed. A failure here means the caller must
    /// refuse to run the operation (C43).
    /// </para>
    /// <para>
    /// Succeeds with problems when the point was captured but the per-Package bound could
    /// not be enforced afterwards. Housekeeping that failed is reported, never silent
    /// (§17.4 rule 1), and never turns a successful capture into a refused operation.
    /// </para>
    /// </remarks>
    Task<OperationResult<RestorePoint>> CaptureAsync(
        RestorePointRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts back what the point captured, and reports every item it could and could not
    /// put back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Returns a report rather than an <see cref="OperationResult{T}"/> because the report
    /// matters most in the case where the operation failed: CR-23 requires that a failed
    /// restore names what was and was not restored, and a value that only travels on
    /// success cannot carry that. The failure is still reported, not thrown — it is a
    /// fatal *condition*, not a defect (§17.2 class 3 is about defects; this is a
    /// described outcome, per §17.3 rule 2).
    /// </para>
    /// <para>
    /// A restore never releases its own point. CR-23 keeps a point that failed to restore
    /// so a second attempt is possible; releasing it here would destroy the only copy of
    /// the state at exactly the moment it is needed.
    /// </para>
    /// </remarks>
    Task<RestoreReport> RestoreAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default);

    /// <summary>Discards a point that is no longer needed.</summary>
    /// <remarks>
    /// Called when the protected operation succeeded. Releasing a point that is already
    /// gone succeeds: the caller releases after a successful operation, and a release
    /// that failed because there was nothing to release would report a successful
    /// operation as a failed one.
    /// </remarks>
    Task<OperationResult> ReleaseAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default);

    /// <summary>Every point held for a Package, most recently captured first.</summary>
    /// <remarks>
    /// Points survive restart (CR-23) — recovery that does not survive a crash is absent
    /// exactly when it is needed — so this is how the application finds, on a later run,
    /// what an interrupted operation left behind. A point whose stored form cannot be
    /// read is omitted rather than reported here: it cannot be restored from, and a
    /// listing that failed as a whole would hide the four points that are still good.
    /// </remarks>
    Task<IReadOnlyList<RestorePoint>> ListAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// An operation that changes state the user already had, and therefore needs a restore
/// point.
/// </summary>
/// <remarks>
/// <para>
/// Install is deliberately absent, and absent as a <em>type</em> rather than as a check
/// (CR-23). Install creates a versioned root that did not exist and its undo is deleting
/// that derived root, so there is nothing prior to capture. Expressing the exclusion as
/// an enumeration means a caller cannot ask for an install point at all — a validation
/// rule saying the same thing would be one edit away from being relaxed by someone who
/// did not know why it was there.
/// </para>
/// <para>
/// Named separately from the declared operation string that the Package Definition layer
/// produces, because that string is product content and this is a policy decision about
/// three of its values.
/// </para>
/// </remarks>
public enum ProtectedOperation
{
    /// <summary>Alters an installation to correct a finding (`07`).</summary>
    Repair = 1,

    /// <summary>Deletes the versioned root (CR-14). Restoring it means installing again.</summary>
    Remove = 2,

    // Update is deliberately absent, and its absence is a correction rather than an
    // omission (Section 21, CR-23 corrected). It was here on the premise that an update
    // replaces an installed version. It does not: all three shapes `17` §4.4 defines
    // install into a *new* versioned root and modify nothing prior — including the vendor
    // installer, which is directed at the new root. The point an update captured therefore
    // protected the previous installation, which the update never touched, while the root
    // it actually created was covered by nothing.
    //
    // What protects an update is not a mechanism but a property: the previous version is
    // still installed. Not a copy of the old state — the old state, in place.
    //
    // The numbering keeps its gap on purpose. These values are written into restore-point
    // manifests, and renumbering would make an existing manifest describe a different
    // operation than the one it was captured for.
}

/// <summary>Policy values CR-23 fixes for every restore-point realization.</summary>
public static class RestorePointPolicy
{
    /// <summary>
    /// How many points are kept for one Package before the oldest is released.
    /// </summary>
    /// <remarks>
    /// Bounded because a store that only grows eventually costs more disk than the
    /// installations it protects, and unbounded growth on a developer machine is
    /// discovered as a full disk rather than as a warning. Five is CR-23's number:
    /// enough that a failed operation followed by a few more attempts is still
    /// recoverable, small enough to stay negligible beside a single artifact.
    /// </remarks>
    public const int MaximumPerPackage = 5;
}

/// <summary>What to capture before a protected operation runs.</summary>
/// <remarks>
/// <para>
/// The three things CR-23 names are what cannot be re-derived: the installation record,
/// the rendered configuration under the versioned root, and the declared service
/// definition. Everything else in the blast radius is reproducible from the declaration
/// plus a verified artifact.
/// </para>
/// <para>
/// The extracted artifact payload is not among them, by decision rather than omission.
/// Copying an installation in order to protect an installation doubles the disk cost of
/// every update and protects nothing a re-download would not. The data directory is not
/// among them either: it is excluded from the operation itself (CR-14), which is a
/// stronger guarantee than backing it up, because too-large-to-copy and
/// too-important-to-copy-badly are the same property.
/// </para>
/// </remarks>
public sealed record RestorePointRequest
{
    /// <summary>Which of the three protected operations is about to run.</summary>
    public required ProtectedOperation Operation { get; init; }

    /// <summary>
    /// The record of the installation being changed. It supplies the Package, the version
    /// and the versioned root as well as being captured itself.
    /// </summary>
    /// <remarks>
    /// The identity is taken from here rather than repeated alongside it, so there is no
    /// arrangement in which the two disagree and the point is filed under one Package
    /// while restoring another's root. It is also why install cannot reach this contract
    /// by accident: an install has no record yet.
    /// </remarks>
    public required InstallationRecord InstallationRecord { get; init; }

    /// <summary>
    /// The rendered configuration files to capture, inside the versioned root.
    /// </summary>
    /// <remarks>
    /// Named explicitly rather than discovered by walking the root, because walking the
    /// root is how the artifact payload ends up in the point. Each entry is either
    /// relative to <see cref="InstallationRecord.InstallRoot"/> or an absolute path that
    /// resolves inside it; anything else is refused.
    /// </remarks>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>The declared service definition, when the Package declares one.</summary>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }
}

/// <summary>The declared service definition of a Package, as text.</summary>
/// <remarks>
/// Opaque here on purpose. The shape of a service definition belongs to the Package
/// Definition layer (§5.6); the Core carries it through without understanding it, the
/// same way <see cref="ResolvedStep.Kind"/> is a string. A Core that could read this
/// would be a Core that knows what a service definition is made of, and would branch on
/// it the first time two Packages differed.
/// </remarks>
public sealed record ServiceDefinitionSnapshot
{
    /// <summary>The declared service name, for reporting.</summary>
    public required string Name { get; init; }

    /// <summary>The definition exactly as the Package Definition layer serialized it.</summary>
    public required string Definition { get; init; }
}

/// <summary>The identifier of one captured point.</summary>
/// <remarks>
/// A validated wrapper rather than a bare string for the same reason as
/// <see cref="PackageId"/>, plus one that is specific to this contract: the value becomes
/// a directory name under the application's data root. A permitted set of letters, digits
/// and hyphens means nothing that traverses a path, and no <c>.</c> at all, so
/// <c>..</c> is not expressible before any containment check runs.
/// </remarks>
public readonly record struct RestorePointId
{
    private RestorePointId(string value) => Value = value;

    /// <summary>The identifier's text.</summary>
    public string Value { get; }

    /// <summary>Creates an identifier, or reports that the candidate is not one.</summary>
    public static bool TryCreate(string? candidate, [NotNullWhen(true)] out RestorePointId? id)
    {
        id = null;

        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 64)
        {
            return false;
        }

        foreach (var character in candidate)
        {
            var permitted = character is >= 'a' and <= 'z'
                or >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '-';

            if (!permitted)
            {
                return false;
            }
        }

        if (candidate[0] == '-' || candidate[^1] == '-')
        {
            return false;
        }

        id = new RestorePointId(candidate);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>A captured point, described without saying where it is kept.</summary>
/// <remarks>
/// Deliberately carries no path to its own storage. A descriptor that named its own
/// directory would let a caller hand back a fabricated one, and the realization would
/// then delete whatever it was told to. Identity plus Package is enough to find it, and
/// both are validated types.
/// </remarks>
public sealed record RestorePoint
{
    /// <summary>The point's identifier.</summary>
    public required RestorePointId Id { get; init; }

    /// <summary>The Package whose state it holds.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The installed version the point was captured from.</summary>
    public required string Version { get; init; }

    /// <summary>The operation the point was captured for.</summary>
    public required ProtectedOperation Operation { get; init; }

    /// <summary>When it was captured, from the injected clock (Rule 12).</summary>
    public required DateTimeOffset CapturedAt { get; init; }

    /// <summary>How many configuration files the point accounts for.</summary>
    /// <remarks>
    /// Counts files recorded as absent at capture as well as files copied, because the
    /// absence is part of the state being restored.
    /// </remarks>
    public required int ConfigurationFileCount { get; init; }

    /// <summary>Whether a service definition was captured with it.</summary>
    public required bool IncludesServiceDefinition { get; init; }
}

/// <summary>What a restore put back, and what it could not.</summary>
/// <remarks>
/// <para>
/// Both lists are populated in every outcome. CR-23 makes a failed restore fatal for the
/// Package precisely because the alternative — logging it and carrying on — leaves a
/// Package the application believes it repaired; the report is what makes the fatality
/// actionable rather than merely alarming.
/// </para>
/// <para>
/// A partly restored environment is reported as <see cref="OperationStatus.Failed"/>,
/// not as <see cref="OperationStatus.PartiallyCompleted"/>. Partial completion is a
/// tolerable outcome that a caller may continue from; a restore that only half worked is
/// not, and grading it as partial invites exactly the "carry on" this decision forbids.
/// How far it got is still reported — that is what the two lists are for.
/// </para>
/// </remarks>
public sealed record RestoreReport
{
    /// <summary>The point that was restored from.</summary>
    public required RestorePointId PointId { get; init; }

    /// <summary>The Package concerned.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The outcome.</summary>
    public required OperationStatus Status { get; init; }

    /// <summary>Everything put back.</summary>
    public required IReadOnlyList<RestoredItem> Restored { get; init; }

    /// <summary>Everything that could not be put back.</summary>
    public required IReadOnlyList<RestoredItem> NotRestored { get; init; }

    /// <summary>
    /// The captured service definition, returned rather than applied.
    /// </summary>
    /// <remarks>
    /// Registering a service is the Service Manager's work (§6.13), and a recovery
    /// contract that started services would be making a decision that belongs to a
    /// workflow. The obligation this contract carries is that the definition still exists
    /// to be applied; applying it is the caller's, and the caller is the only party that
    /// knows whether the service should be running at all.
    /// </remarks>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }

    /// <summary>Conditions encountered while restoring.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>True when everything the point held was put back.</summary>
    public bool IsSuccess => Status == OperationStatus.Succeeded;
}

/// <summary>One thing a restore dealt with.</summary>
public sealed record RestoredItem
{
    /// <summary>What kind of state it is.</summary>
    public required RestoredItemKind Kind { get; init; }

    /// <summary>
    /// Which one, named the way the point recorded it.
    /// </summary>
    /// <remarks>
    /// For configuration this is the path relative to the versioned root, never an
    /// absolute one. The report is read at the presentation boundary, and `11` forbids
    /// surfacing machine internals; a relative path also stays meaningful in a history
    /// row written on a machine that no longer has the same root.
    /// </remarks>
    public required string Name { get; init; }
}

/// <summary>The kinds of state a point holds.</summary>
public enum RestoredItemKind
{
    /// <summary>A rendered configuration file under the versioned root.</summary>
    Configuration = 0,

    /// <summary>The installation record for the affected version (§10.4).</summary>
    InstallationRecord = 1,
}
