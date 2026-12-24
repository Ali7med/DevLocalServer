using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory Package configuration store that records every write and can be told to
/// fail either half of the job.
/// </summary>
/// <remarks>
/// <para>
/// What the workflows using this double are about is <em>when</em> configuration is read
/// and written and what happens when it cannot be — not how bytes reach a disk. Arranging a
/// real versioned root for each of those tests would make them depend on a file system, and
/// the case that matters most, a write that fails, is the hardest one to arrange for real.
/// </para>
/// <para>
/// It refuses what <see cref="JsonPackageConfigurationStore"/> refuses and reports the same
/// codes, taken from the realization rather than copied as literals so the two cannot
/// drift. In particular an absent configuration is a reported problem here too: a double
/// that answered with an empty configuration would let a workflow which never wrote one
/// pass every test and then, on a real machine, be told its installation is damaged (`07`).
/// </para>
/// <para>
/// Nothing here is static. Static state would let one test's configuration leak into the
/// next, and that leak looks exactly like the persistence the real store provides — so the
/// test that was supposed to prove persistence would pass without it.
/// </para>
/// </remarks>
internal sealed class FakePackageConfigurationStore : IPackageConfigurationStore
{
    private readonly Dictionary<string, PackageConfiguration> _stored = new(StringComparer.Ordinal);
    private readonly List<PackageConfiguration> _writes = [];

    /// <summary>When true, every read reports a failure and returns nothing.</summary>
    /// <remarks>
    /// Reported as unreadable rather than missing, because the two lead somewhere
    /// different: a caller that treats them alike is the defect these tests look for.
    /// </remarks>
    public bool FailReads { get; init; }

    /// <summary>When true, every write reports a failure and stores nothing.</summary>
    public bool FailWrites { get; init; }

    /// <summary>Every configuration this store was asked to write, in order.</summary>
    /// <remarks>
    /// Including the ones <see cref="FailWrites"/> refused. A caller's behaviour after a
    /// failed write is only testable if the attempt itself is visible.
    /// </remarks>
    public IReadOnlyList<PackageConfiguration> Writes => _writes;

    /// <summary>Stores a configuration directly, for arranging a starting state.</summary>
    public FakePackageConfigurationStore With(PackageConfiguration configuration, string versionedRoot)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionedRoot);

        _stored[Key(configuration.PackageId, configuration.Version, versionedRoot)] = configuration;
        return this;
    }

    /// <inheritdoc />
    public Task<OperationResult<PackageConfiguration>> ReadAsync(
        PackageId packageId,
        string version,
        string versionedRoot,
        CancellationToken cancellationToken = default)
    {
        // Both halves of the real one answer a cancelled token with a result.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<PackageConfiguration>.Cancelled());
        }

        if (FailReads)
        {
            return Task.FromResult(OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationUnreadable,
                component: packageId.Value,
                detail: version)));
        }

        if (!_stored.TryGetValue(Key(packageId, version, versionedRoot), out var configuration))
        {
            return Task.FromResult(OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationMissing,
                component: packageId.Value,
                detail: version)));
        }

        return Task.FromResult(OperationResult<PackageConfiguration>.Success(configuration));
    }

    /// <inheritdoc />
    public Task<OperationResult> WriteAsync(
        PackageConfiguration configuration,
        string versionedRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        _writes.Add(configuration);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Cancelled());
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationWriteFailed,
                component: configuration.PackageId.Value,
                detail: configuration.Version)));
        }

        _stored[Key(configuration.PackageId, configuration.Version, versionedRoot)] = configuration;

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>
    /// The key a stored configuration is found under: the installation and the root it
    /// belongs to.
    /// </summary>
    /// <remarks>
    /// The root is part of the key because the real file lives inside it (CR-5). A double
    /// keyed by identity alone would return one root's values for another's, which is the
    /// isolation `03` requires and the thing a test using this double is most likely to be
    /// checking. The root is folded to one case because the file system it names is
    /// case-insensitive; the version is not, because the real store compares it byte for
    /// byte and a double that disagreed would accept a key the realization rejects.
    /// </remarks>
    private static string Key(PackageId packageId, string version, string versionedRoot)
    {
        var root = versionedRoot
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();

        return $"{packageId.Value}|{version}|{root}";
    }
}
