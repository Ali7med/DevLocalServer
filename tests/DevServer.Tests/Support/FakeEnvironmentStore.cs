using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory Environment store that can be told to fail either half of its job.
/// </summary>
/// <remarks>
/// <para>
/// What the workflows using this double are about is <em>when</em> an Environment is read
/// and written and what happens when it cannot be — not how rows reach a database. The case
/// that matters most, a read or a write that fails, is also the hardest one to arrange for
/// real.
/// </para>
/// <para>
/// It refuses what <see cref="SqliteEnvironmentStore"/> refuses and reports the same codes,
/// taken from the realization rather than copied as literals so the two cannot drift. A
/// double that accepts what the store refuses is worse than no double at all: every
/// workflow test that supplies one Package twice, or that defines an identity twice, passes
/// — and the defect is found on a user's machine, where the Environment is
/// <see cref="EnvironmentStatus.Invalid"/> and the edit that caused it was never reported.
/// </para>
/// <para>
/// An unknown identifier is a reported absence here too, never an Environment supplying
/// nothing: a double that answered with an empty Environment would let a caller that never
/// stored one validate as <c>Incomplete</c> and be sent to install Packages for an
/// Environment that does not exist.
/// </para>
/// <para>
/// Nothing here is static. Static state would let one test's Environment leak into the
/// next, and that leak looks exactly like the persistence the real store provides — so the
/// test that was supposed to prove persistence would pass without it.
/// </para>
/// </remarks>
internal sealed class FakeEnvironmentStore : IEnvironmentStore
{
    /// <summary>Names this store in a <see cref="Problem"/>, as the real one does.</summary>
    private const string Component = "EnvironmentStore";

    /// <summary>When an arranged Environment is said to have been created.</summary>
    /// <remarks>
    /// Fixed rather than taken from the clock, so a test that asserts on the creation time
    /// asserts on a value it can name. Rule 12: an arrangement that varied per run would
    /// make the same test ask a different question each time.
    /// </remarks>
    private static readonly DateTimeOffset ArrangedCreatedAt =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly List<DevelopmentEnvironment> _environments = [];

    /// <summary>When true, every read reports a failure and returns nothing.</summary>
    /// <remarks>
    /// Reported as unreadable rather than as absent, because the two lead somewhere
    /// different: a caller that treats them alike drops a Project's Environment reference
    /// because a file was locked, and that is the defect these tests look for.
    /// </remarks>
    public bool FailReads { get; init; }

    /// <summary>When true, every write reports a failure and stores nothing.</summary>
    public bool FailWrites { get; init; }

    /// <summary>Stores an Environment directly, for arranging a starting state.</summary>
    /// <remarks>
    /// Invalid arrangements throw rather than report. This is arrangement, and a starting
    /// state the real store could never have reached is a test that proves nothing about
    /// the real one.
    /// </remarks>
    public FakeEnvironmentStore With(
        string environmentId,
        string name,
        params (string PackageId, string Version)[] supplies)
    {
        ArgumentNullException.ThrowIfNull(supplies);

        if (!EnvironmentId.TryCreate(environmentId, out var id))
        {
            throw new ArgumentException(
                $"'{environmentId}' is not a valid environment id",
                nameof(environmentId));
        }

        if (Contains(id.Value))
        {
            throw new ArgumentException($"'{environmentId}' is already defined", nameof(environmentId));
        }

        var supplied = new List<SuppliedPackage>();

        foreach (var (packageId, version) in supplies)
        {
            if (!PackageId.TryCreate(packageId, out var parsed))
            {
                throw new ArgumentException($"'{packageId}' is not a valid package id", nameof(supplies));
            }

            if (supplied.Exists(s => s.PackageId == parsed.Value))
            {
                // The real store refuses this, so an arrangement that produced it would be
                // a starting state no user could reach.
                throw new ArgumentException($"'{packageId}' is supplied twice", nameof(supplies));
            }

            supplied.Add(new SuppliedPackage { PackageId = parsed.Value, Version = version });
        }

        _environments.Add(new DevelopmentEnvironment
        {
            Id = id.Value,
            Name = name,
            Supplies = supplied,
            CreatedAt = ArrangedCreatedAt,
        });

        return this;
    }

    /// <inheritdoc />
    public Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult(OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(
                ProblemCodes.EnvironmentReadFailed,
                component: Component,
                detail: environmentId.Value)));
        }

        var found = _environments.Find(e => e.Id == environmentId);

        if (found is null)
        {
            return Task.FromResult(OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(
                ProblemCodes.EnvironmentNotFound,
                component: Component,
                detail: environmentId.Value)));
        }

        return Task.FromResult(OperationResult<DevelopmentEnvironment>.Success(found));
    }

    /// <inheritdoc />
    /// <remarks>
    /// A failed read is an empty list, as it is in the real store: the contract returns the
    /// list itself and has nowhere to report. Ordered by name and then by identity for the
    /// same reason the real store orders that way — two Environments may share a name, and
    /// an order the collection chose would differ between the double and the store.
    /// </remarks>
    public Task<IReadOnlyList<DevelopmentEnvironment>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult<IReadOnlyList<DevelopmentEnvironment>>([]);
        }

        return Task.FromResult<IReadOnlyList<DevelopmentEnvironment>>(
        [
            .. _environments
                .OrderBy(e => e.Name, StringComparer.Ordinal)
                .ThenBy(e => e.Id.Value, StringComparer.Ordinal),
        ]);
    }

    /// <inheritdoc />
    public Task<OperationResult> AddAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (FirstDuplicate(environment.Supplies) is { } duplicate)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentDuplicateSuppliedPackage,
                component: Component,
                detail: $"{environment.Id.Value} {duplicate.Value}")));
        }

        if (Contains(environment.Id))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentAlreadyDefined,
                component: Component,
                detail: environment.Id.Value)));
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentWriteFailed,
                component: Component,
                detail: environment.Id.Value)));
        }

        _environments.Add(environment);

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> ReplaceAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        var index = _environments.FindIndex(e => e.Id == environment.Id);

        if (FailWrites || index < 0)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                FailWrites ? ProblemCodes.EnvironmentWriteFailed : ProblemCodes.EnvironmentNotFound,
                component: Component,
                detail: environment.Id.Value)));
        }

        _environments[index] = environment;

        return Task.FromResult(OperationResult.Success());
    }

    /// <inheritdoc />
    /// <remarks>
    /// Removing one that is not there succeeds, as it does in the real store (Rule 12).
    /// </remarks>
    public Task<OperationResult> RemoveAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentWriteFailed,
                component: Component,
                detail: environmentId.Value)));
        }

        _environments.RemoveAll(e => e.Id == environmentId);

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>Whether an Environment is already stored under this identity.</summary>
    private bool Contains(EnvironmentId environmentId) =>
        _environments.Exists(e => e.Id == environmentId);

    /// <summary>The first Package supplied more than once, or null when each appears once.</summary>
    private static PackageId? FirstDuplicate(IReadOnlyList<SuppliedPackage> supplies)
    {
        var seen = new HashSet<PackageId>();

        foreach (var supplied in supplies)
        {
            if (!seen.Add(supplied.PackageId))
            {
                return supplied.PackageId;
            }
        }

        return null;
    }
}
