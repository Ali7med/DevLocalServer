using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory <see cref="IRepositoryDefinitionStore"/> that records what it was asked to
/// store and can be told to fail on either side.
/// </summary>
/// <remarks>
/// <para>
/// Exists so a caller that selects a repository can be exercised without a configuration
/// file, a temporary directory or a disk that might be full. What such a caller is judged
/// on is which repositories it consults and in what order, not how JSON reaches a file.
/// </para>
/// <para>
/// It reports the codes the realization reports rather than codes of its own. A double
/// that invented a code would let a caller which branches on one pass here and behave
/// differently on a real machine — the one failure a double must never hide.
/// </para>
/// <para>
/// Nothing here is static, and the recorded writes are per instance. Static state would
/// let one test's writes appear in the next test's <see cref="Writes"/>, and that leak
/// reads exactly like a store that accumulates rather than replaces.
/// </para>
/// </remarks>
internal sealed class FakeRepositoryDefinitionStore : IRepositoryDefinitionStore
{
    /// <summary>
    /// Where a fake local cache is said to live.
    /// </summary>
    /// <remarks>
    /// Under the system temporary directory, resolved at run time. A test that wrote a
    /// machine-specific path down passes on the machine it was written on and nowhere
    /// else.
    /// </remarks>
    private static readonly string FakeCacheDirectory =
        Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache");

    private readonly List<IReadOnlyList<RepositoryDefinition>> _writes = [];

    /// <summary>The definitions this store answers with. Cache before official by default.</summary>
    /// <remarks>
    /// Ordered as Section 12.6 orders them, because a double that answered in a convenient
    /// order would let a caller which depends on the ordering being correct pass here and
    /// fetch over the network on a machine that already had the artifact.
    /// </remarks>
    public IReadOnlyList<RepositoryDefinition> Definitions { get; set; } =
    [
        new RepositoryDefinition
        {
            Id = "local-cache",
            Kind = RepositoryKind.LocalCache,
            Enabled = true,
            Directory = FakeCacheDirectory,
        },
        new RepositoryDefinition
        {
            Id = "official",
            Kind = RepositoryKind.Official,
            Enabled = true,
        },
    ];

    /// <summary>When true, every read is reported as a corrupt file and yields nothing.</summary>
    public bool ReadFails { get; init; }

    /// <summary>When true, every write is reported as failed and nothing is recorded.</summary>
    /// <remarks>
    /// Nothing is recorded on purpose: a caller that treats a failed write as stored is
    /// the defect this switch exists to expose, and a fake that recorded the attempt
    /// anyway would make <see cref="Writes"/> agree with the mistaken caller.
    /// </remarks>
    public bool WriteFails { get; init; }

    /// <summary>How many times the definitions were read.</summary>
    /// <remarks>
    /// Counted so a caller that re-reads the file on every lookup can be told apart from
    /// one that reads it once. They behave identically until the user edits the file.
    /// </remarks>
    public int ReadCount { get; private set; }

    /// <summary>Every successfully stored set, in the order it was stored.</summary>
    public IReadOnlyList<IReadOnlyList<RepositoryDefinition>> Writes => _writes;

    /// <summary>The most recently stored set, or null when nothing was stored.</summary>
    public IReadOnlyList<RepositoryDefinition>? LastWrite => _writes.Count > 0 ? _writes[^1] : null;

    /// <summary>Answers with <see cref="Definitions"/>, or as configured.</summary>
    public Task<OperationResult<IReadOnlyList<RepositoryDefinition>>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        ReadCount++;

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<RepositoryDefinition>>.Cancelled());
        }

        if (ReadFails)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<RepositoryDefinition>>.Failure(
                Problem.Error(
                    ProblemCodes.RepositoryDefinitionsFileCorrupt,
                    component: "repositories.json",
                    detail: "The fake was configured to fail.")));
        }

        return Task.FromResult(OperationResult<IReadOnlyList<RepositoryDefinition>>.Success(Definitions));
    }

    /// <summary>Records the set and adopts it, or reports failure as configured.</summary>
    public Task<OperationResult> WriteAsync(
        IReadOnlyList<RepositoryDefinition> definitions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Cancelled());
        }

        if (WriteFails)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.RepositoryDefinitionsWriteFailed,
                component: "repositories.json",
                detail: "The fake was configured to fail.")));
        }

        // Copied rather than kept by reference, and adopted so a later read returns what
        // was written. A fake that held the caller's list would report whatever the caller
        // mutated afterwards, and one that never adopted it would make every round-trip
        // test pass against a store that stores nothing.
        var stored = definitions.ToArray();

        _writes.Add(stored);
        Definitions = stored;

        return Task.FromResult(OperationResult.Success());
    }
}
