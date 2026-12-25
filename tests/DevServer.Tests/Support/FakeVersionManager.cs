using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The Version Manager as the Packages screen sees it: which versions are installed, and
/// what each installation actually did.
/// </summary>
/// <remarks>
/// <para>
/// The screen asks it one question — the record for a version the user chose — and asks it
/// at the moment the operation runs rather than when the list was read. That timing is the
/// behaviour worth testing, so the double records every query: a screen that cached the
/// record with the list would act on an installation that may since have been removed
/// (`14` §10.4), and the only visible difference is which of these calls happens when.
/// </para>
/// <para>
/// The two members the screen does not reach throw. A double that answered them would be
/// inventing a Version Manager no test asserts anything about, and
/// <see cref="ForgetAsync"/> in particular is a state change — a screen that reached it
/// would be forgetting an installation outside the pipeline every operation is required to
/// pass through (Rule 6), and it should fail here rather than appear to work.
/// </para>
/// </remarks>
internal sealed class FakeVersionManager : IVersionManager
{
    private const string Unreached =
        "Only IVersionManager.InstalledAsync is reached from the presentation layer.";

    private readonly List<PackageId> _queries = [];

    /// <summary>What is installed, by Package. A Package absent here has nothing installed.</summary>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<InstallationRecord>> Installed { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>();

    /// <summary>Every Package whose installations were asked for, in order.</summary>
    /// <remarks>
    /// Recorded so a test can assert <em>when</em> the record was read. Reading it once per
    /// operation is the point; reading it once per screen load would be a cached answer with
    /// a different meaning.
    /// </remarks>
    public IReadOnlyList<PackageId> Queries => _queries;

    public Task<IReadOnlyList<InstallationRecord>> InstalledAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        _queries.Add(packageId);

        return Task.FromResult(Installed.TryGetValue(packageId, out var records) ? records : []);
    }

    /// <summary>How often everything was asked for at once.</summary>
    public int AllAsked { get; private set; }

    public Task<IReadOnlyList<InstallationRecord>> AllInstalledAsync(CancellationToken cancellationToken = default)
    {
        AllAsked++;

        return Task.FromResult<IReadOnlyList<InstallationRecord>>([.. Installed.Values.SelectMany(records => records)]);
    }

    public Task<OperationResult<InstallationRecord>> ResolveAsync(
        PackageId packageId,
        string? requestedVersion = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(Unreached);

    public Task<OperationResult> ForgetAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(Unreached);

    public string VersionedRoot(string installRoot, PackageId packageId, string version) =>
        throw new NotSupportedException(Unreached);

    /// <summary>
    /// Which Packages the screen will be told require the one being removed, by Package.
    /// </summary>
    /// <remarks>
    /// Answered rather than thrown, because CR-29a made this the second member the screen
    /// reaches: the removal path reads it immediately before planning, so the approval can
    /// name what the removal breaks.
    /// </remarks>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<PackageId>> DependantsByPackage { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<PackageId>>();

    /// <summary>
    /// When true, the double reports that the declarations cannot be read at all.
    /// </summary>
    /// <remarks>
    /// The distinction the screen has to render differently: an empty list means "nothing
    /// requires it", and this means "this application cannot say".
    /// </remarks>
    public bool DependantsUnknown { get; init; }

    public Task<OperationResult<IReadOnlyList<PackageId>>> DependantsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        if (DependantsUnknown)
        {
            return Task.FromResult(
                OperationResult<IReadOnlyList<PackageId>>.SuccessWithProblems(
                    [],
                    Problem.Warning(ProblemCodes.RemovalDependantsUnknown, packageId.Value)));
        }

        return Task.FromResult(
            OperationResult<IReadOnlyList<PackageId>>.Success(
                DependantsByPackage.TryGetValue(packageId, out var dependants) ? dependants : []));
    }

    /// <summary>
    /// The per-Package data root, derived the way the module derives it (CR-29b).
    /// </summary>
    /// <remarks>
    /// Answered rather than refused, because a caller that reports a Package hosts data now
    /// asks for this before it plans. Keyed by Package and never by version, exactly as
    /// <see cref="IVersionManager.DataRoot"/> requires — a double that added a version
    /// would let a screen pass an update a directory the previous version never used, and
    /// the test would pass.
    /// </remarks>
    public string DataRoot(string dataRoot, PackageId packageId) =>
        Path.Combine(dataRoot, packageId.Value);

    public string SharedRoot(string sharedRoot, PackageId packageId) =>
        throw new NotSupportedException(Unreached);

    /// <summary>The version the screen will be told the shell currently resolves.</summary>
    public IReadOnlyDictionary<PackageId, string> DefaultVersions { get; init; } =
        new Dictionary<PackageId, string>();

    /// <summary>Every version the screen asked to make the default, in order.</summary>
    public List<(PackageId PackageId, string Version)> DefaultsSet { get; } = [];

    public Task<OperationResult> MakeDefaultAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        DefaultsSet.Add((packageId, version));

        return Task.FromResult(OperationResult.Success());
    }

    public Task<string?> DefaultVersionAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultVersions.TryGetValue(packageId, out var version) ? version : null);

    /// <summary>One installation record, rooted nowhere a test has to create.</summary>
    /// <remarks>
    /// The root is a value rather than a real directory because nothing in these tests
    /// touches the file system: the screen never opens a path, and asserting that is part of
    /// what `14` §5.3 requires of a ViewModel.
    /// </remarks>
    public static InstallationRecord Record(PackageId packageId, string version) => new()
    {
        PackageId = packageId,
        Version = version,
        InstallRoot = $"packages/{packageId.Value}/{version}",
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };
}
