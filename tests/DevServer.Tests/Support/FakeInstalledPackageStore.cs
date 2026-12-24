using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>An in-memory installed-package store.</summary>
/// <remarks>
/// Refuses what <c>SqliteInstalledPackageStore</c> refuses,
/// and reports it with the same code. A double that promises less than the realization is
/// a double that lets a defect through every test that uses it: a workflow which recorded
/// an installation twice would pass here and report
/// <see cref="ProblemCodes.InstalledPackagesAlreadyRecorded"/> on a real machine, where the
/// second record would then be the one removal acts on — deleting the paths of a copy that
/// was never created (C26). A cancelled token throws here too, for the same reason.
/// </remarks>
internal sealed class FakeInstalledPackageStore : IInstalledPackageStore
{
    /// <summary>Names this store in a <see cref="Problem"/>, as the real one does.</summary>
    private const string Component = "InstalledPackageStore";

    /// <summary>
    /// Where an arranged record is said to live when the test does not say.
    /// </summary>
    /// <remarks>
    /// Derived at run time rather than written as a literal. A drive letter checked into
    /// the repository names a volume that need not exist on the machine running the
    /// tests, and the day an arrangement stops merely carrying the string and starts
    /// touching what it names, it would touch a location outside anything the tests own.
    /// </remarks>
    private static readonly string DefaultRootBase =
        Path.Combine(Path.GetTempPath(), "DevServer.Tests", "packages");

    private readonly List<InstallationRecord> _records = [];

    /// <summary>Adds a record directly, for arranging a starting state.</summary>
    public FakeInstalledPackageStore With(string packageId, string version, string? root = null)
    {
        if (!PackageId.TryCreate(packageId, out var id))
        {
            throw new ArgumentException($"'{packageId}' is not a valid package id", nameof(packageId));
        }

        // Thrown rather than reported: this is arrangement, and a starting state the real
        // store could never have reached is a test that proves nothing about the real one.
        if (Contains(id.Value, version))
        {
            throw new ArgumentException(
                $"'{packageId} {version}' is already recorded",
                nameof(version));
        }

        _records.Add(new InstallationRecord
        {
            PackageId = id.Value,
            Version = version,
            InstallRoot = root ?? Path.Combine(DefaultRootBase, id.Value.Value, version),
            DeclarationRevision = "1",
            InstalledAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            CreatedPaths = [],
        });

        return this;
    }

    public Task<IReadOnlyList<InstallationRecord>> GetAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<IReadOnlyList<InstallationRecord>>(cancellationToken)
            : Task.FromResult<IReadOnlyList<InstallationRecord>>(
                [.. _records.Where(r => r.PackageId == packageId)]);

    public Task<IReadOnlyList<InstallationRecord>> GetAllAsync(
        CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<IReadOnlyList<InstallationRecord>>(cancellationToken)
            : Task.FromResult<IReadOnlyList<InstallationRecord>>([.. _records]);

    /// <summary>Records a completed installation, refusing a version already recorded.</summary>
    /// <remarks>
    /// The refusal is the behaviour under test elsewhere, so it has to be here: appending
    /// a second <c>(PackageId, Version)</c> and reporting success would leave "where did
    /// this version put its files" with two answers in every test that uses this double,
    /// and none of them would fail.
    /// </remarks>
    public Task<OperationResult> AddAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<OperationResult>(cancellationToken);
        }

        if (Contains(record.PackageId, record.Version))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.InstalledPackagesAlreadyRecorded,
                component: Component,
                detail: $"{record.PackageId.Value} {record.Version}")));
        }

        _records.Add(record);
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<OperationResult>(cancellationToken);
        }

        _records.RemoveAll(r =>
            r.PackageId == packageId &&
            string.Equals(r.Version, version, StringComparison.Ordinal));

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>Whether this exact version of this Package is already recorded.</summary>
    /// <remarks>
    /// Ordinal, because the real store's key is compared byte for byte by SQLite. A
    /// culture-aware comparison would call two versions the same on one machine's culture
    /// and different on another's, and the double would then agree with the store on only
    /// one of them.
    /// </remarks>
    private bool Contains(PackageId packageId, string version) =>
        _records.Exists(r =>
            r.PackageId == packageId &&
            string.Equals(r.Version, version, StringComparison.Ordinal));
}
