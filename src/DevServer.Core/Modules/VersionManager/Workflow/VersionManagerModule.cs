using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.VersionManager.Workflow;

/// <summary>
/// Enumerates, orders, resolves and isolates installed versions.
/// </summary>
public sealed class VersionManagerModule : IVersionManager
{
    private readonly IInstalledPackageStore _store;
    private readonly IDeclaredRequirementSource _requirements;
    private readonly IUserPathRegistry _userPath;
    private readonly IOutsideServers? _outside;

    public VersionManagerModule(
        IInstalledPackageStore store,
        IDeclaredRequirementSource requirements,
        IUserPathRegistry userPath,
        IOutsideServers? outside = null)
    {
        _outside = outside;
        _store = store;
        _requirements = requirements;
        _userPath = userPath;
    }

    public async Task<IReadOnlyList<InstallationRecord>> InstalledAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        var records = await _store.GetAsync(packageId, cancellationToken).ConfigureAwait(false);

        // One that somebody else installed can be used like any other, and is only found by whoever asks for it (CR-107).
        if (records.Count == 0 && _outside is not null &&
            (await _outside.ListAsync(cancellationToken).ConfigureAwait(false)).Where(entry => entry.Record.PackageId == packageId).ToArray() is { Length: > 0 } others)
        {
            return [.. others.Select(entry => entry.Record)];
        }

        return [.. records.OrderByDescending(Order)];
    }

    public async Task<IReadOnlyList<InstallationRecord>> AllInstalledAsync(CancellationToken cancellationToken = default)
    {
        var records = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);

        return
        [
            .. records
                .OrderBy(record => record.PackageId.Value, StringComparer.Ordinal)
                .ThenByDescending(Order),
        ];
    }

    public async Task<OperationResult<InstallationRecord>> ResolveAsync(
        PackageId packageId,
        string? requestedVersion = null,
        CancellationToken cancellationToken = default)
    {
        var installed = await InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (installed.Count == 0)
        {
            return OperationResult<InstallationRecord>.Failure(
                Problem.Error(ProblemCodes.PackageNotInstalled, packageId.Value));
        }

        if (string.IsNullOrWhiteSpace(requestedVersion))
        {
            // No preference: the newest installed version. Newest by ordering, not by
            // insertion — a record added later is not necessarily a later version.
            return OperationResult<InstallationRecord>.Success(installed[0]);
        }

        var match = installed.FirstOrDefault(
            record => string.Equals(record.Version, requestedVersion, StringComparison.Ordinal));

        // An explicit request that cannot be met is reported, never approximated. A
        // Project pinned to one version and silently handed another is exactly the
        // surprise Rule 12 exists to prevent, and it would surface as a bug in the
        // developer's project rather than as a message from this application.
        return match is not null
            ? OperationResult<InstallationRecord>.Success(match)
            : OperationResult<InstallationRecord>.Failure(
                Problem.Error(ProblemCodes.RequestedVersionNotInstalled, packageId.Value, requestedVersion));
    }

    public Task<OperationResult> ForgetAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        return _store.RemoveAsync(packageId, version, cancellationToken);
    }

    public string VersionedRoot(string installRoot, PackageId packageId, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        // Identifier and version both appear, so two versions of one Package cannot share
        // a directory and two Packages cannot share one either. `03`'s isolation
        // requirement then holds by construction rather than by everyone remembering it.
        //
        // Both components are already constrained: PackageId rejects anything that could
        // traverse a path, and a version that PackageVersion cannot parse never reaches
        // an installation record.
        return Path.Combine(installRoot, packageId.Value, version);
    }

    public async Task<OperationResult<IReadOnlyList<PackageId>>> DependantsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        // Reported before anything is read, because an empty list from an unreadable
        // catalog and an empty list from a readable one mean opposite things — "nothing
        // requires it" against "this application cannot say". Returning the same shape for
        // both is how a user comes to believe a removal is safe on the strength of a
        // question nobody answered.
        if (!_requirements.CanReadDeclarations)
        {
            return OperationResult<IReadOnlyList<PackageId>>.SuccessWithProblems(
                [],
                Problem.Warning(ProblemCodes.RemovalDependantsUnknown, packageId.Value));
        }

        var installed = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);

        // Distinct, because two installed versions of one Package are one dependant. The
        // approval names what breaks, and naming it twice describes a second casualty that
        // does not exist.
        var candidates = installed
            .Select(record => record.PackageId)
            .Distinct()
            .ToArray();

        return OperationResult<IReadOnlyList<PackageId>>.Success(
            _requirements.Dependants(packageId, candidates));
    }

    public string DataRoot(string dataRoot, PackageId packageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);

        // No version component, deliberately — see IVersionManager.DataRoot. PackageId
        // already rejects anything that could traverse a path, which is the same guarantee
        // VersionedRoot relies on.
        return Path.Combine(dataRoot, packageId.Value);
    }

    public async Task<OperationResult> MakeDefaultAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var installed = await InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        var chosen = installed.FirstOrDefault(
            record => string.Equals(record.Version, version, StringComparison.Ordinal));

        if (chosen is null)
        {
            return OperationResult.Failure(
                Problem.Error(ProblemCodes.RequestedVersionNotInstalled, packageId.Value, version));
        }

        // Off first, on second. The reverse order would leave two roots of the same Package
        // on the path for the length of one call, and if the second half failed it would
        // leave them there — the user having asked for one default and been given two
        // candidates whose order decides the answer.
        foreach (var other in installed)
        {
            if (string.Equals(other.Version, version, StringComparison.Ordinal))
            {
                continue;
            }

            var removed = _userPath.Remove(other.InstallRoot);

            if (!removed.IsSuccess)
            {
                return removed;
            }
        }

        return _userPath.Register(chosen.InstallRoot);
    }

    public async Task<string?> DefaultVersionAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        var installed = await InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        // The first installed version whose root is on the path. Ordered newest first, so
        // when a hand-edited path somehow carries two, the newer is reported — and the
        // report is about what is there rather than about what this application last did.
        return installed.FirstOrDefault(record => _userPath.Contains(record.InstallRoot))?.Version;
    }

    public string SharedRoot(string sharedRoot, PackageId packageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedRoot);

        // Identifier only. Adding the version here would make two shared installations
        // possible, and "exactly one" is what the placement means (CR-30, `17` §3.1).
        return Path.Combine(sharedRoot, packageId.Value);
    }

    /// <summary>
    /// Orders a record by version, putting anything unparseable last.
    /// </summary>
    /// <remarks>
    /// Unparseable should be impossible — the declaration validator rejects it — but
    /// ordering is where a bad value would silently become "newest" and get selected by
    /// default. Last is the safe place for a value nobody can compare.
    /// </remarks>
    private static (bool Parsed, PackageVersion Version) Order(InstallationRecord record) =>
        PackageVersion.TryParse(record.Version, out var version)
            ? (true, version.Value)
            : (false, default);
}
