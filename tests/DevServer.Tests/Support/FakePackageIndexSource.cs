using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory catalog index that answers from a list it was given, and can be told to
/// fail.
/// </summary>
/// <remarks>
/// <para>
/// Exists so that a module test can assert what a search or an availability report does
/// with a catalog without shipping declaration documents for it to read. What is under
/// test at that level is the module's behaviour over summaries, not whether a declaration
/// parses.
/// </para>
/// <para>
/// It hands back summaries and nothing else, exactly as the realization does. A double
/// that carried a declaration alongside them would let a module reach for one, and the
/// Rule 3 seam would be crossed in a test before it was crossed in the product.
/// </para>
/// <para>
/// Nothing here is static. Static state would let one test's <see cref="Reads"/> appear in
/// the next test's, and that leak looks exactly like the caching behaviour a reader would
/// then conclude the index has.
/// </para>
/// </remarks>
internal sealed class FakePackageIndexSource : IPackageIndexSource
{
    /// <summary>What the index reports, in the order it reports it.</summary>
    /// <remarks>
    /// Ordering is the caller's to assert. The realization orders versions newest first
    /// and leaves Packages in the catalog's own order, so a test that wants to prove a
    /// module re-orders anything has to be able to hand over a list that is not already in
    /// the order it expects back.
    /// </remarks>
    public IReadOnlyList<PackageSummary> Packages { get; init; } = [];

    /// <summary>When true, every read is reported as failed and no summaries are produced.</summary>
    /// <remarks>
    /// A switch rather than a second class, so a caller's "the catalog is unavailable"
    /// branch is exercised by the same test setup as its success branch. That branch is the
    /// one that never runs on a developer's machine.
    /// </remarks>
    public bool Fails { get; init; }

    /// <summary>The code a failed read reports.</summary>
    /// <remarks>
    /// Settable because the realization cannot itself fail — it projects data already in
    /// memory — so there is no single code this double could be said to be imitating. A
    /// caller that branches on a code names the one it branches on rather than matching
    /// whatever this file happened to pick.
    /// </remarks>
    public string FailureCode { get; init; } = ProblemCodes.PackageNotInCatalog;

    /// <summary>
    /// Problems reported alongside a successful read, as a dropped declaration would be.
    /// </summary>
    /// <remarks>
    /// The CR-10 case has its own switch because it is the one that is easy to get wrong:
    /// a caller that treats "some declarations were rejected" as a failed read denies the
    /// user every Package because of one broken file.
    /// </remarks>
    public IReadOnlyList<Problem> LoadProblems { get; init; } = [];

    /// <summary>When set, every read throws it instead of reporting a failure.</summary>
    /// <remarks>
    /// Distinct from <see cref="Fails"/> on purpose. A reported failure is a collaborator
    /// behaving as its contract allows; this is one that does not — the shape a caller meets
    /// when a realization is backed by something that can go away underneath it. `06`
    /// requires an unavailable repository to be notified rather than to end the operation,
    /// and a suite whose only failure mode is a well-formed result never tests that.
    /// </remarks>
    public Exception? Unavailable { get; init; }

    /// <summary>How many times the index was read.</summary>
    /// <remarks>
    /// Counted because "read once and held" and "read on every keystroke" produce the same
    /// answers and differ only in this number.
    /// </remarks>
    public int Reads { get; private set; }

    /// <summary>Answers as configured, and records that it was asked.</summary>
    public Task<OperationResult<IReadOnlyList<PackageSummary>>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        Reads++;

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<PackageSummary>>.Cancelled());
        }

        if (Unavailable is not null)
        {
            throw Unavailable;
        }

        if (Fails)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<PackageSummary>>.Failure(
                Problem.Error(FailureCode, detail: "The fake index was configured to fail.")));
        }

        IReadOnlyList<PackageSummary> summaries = [.. Packages];

        return Task.FromResult(LoadProblems.Count == 0
            ? OperationResult<IReadOnlyList<PackageSummary>>.Success(summaries)
            : OperationResult<IReadOnlyList<PackageSummary>>.SuccessWithProblems(
                summaries, [.. LoadProblems]));
    }

    /// <summary>Builds one summary, with its versions given newest first.</summary>
    /// <remarks>
    /// A helper rather than a fixture, so each test states the versions its own assertion
    /// depends on. The versions are taken in the order given and not re-ordered here: a
    /// double that sorted them would hide a caller that relies on the order instead of
    /// asking for the version it wants.
    /// </remarks>
    /// <param name="id">The Package identifier. Must satisfy <see cref="PackageId"/>.</param>
    /// <param name="type">What kind of thing the Package is.</param>
    /// <param name="versions">Version numbers, newest first.</param>
    public static PackageSummary Summary(
        string id,
        PackageType type = PackageType.CommandLineTool,
        params string[] versions) => new()
        {
            PackageId = PackageId.TryCreate(id, out var packageId)
                ? packageId.Value
                : throw new InvalidOperationException(
                    $"The test used an identifier its own type rejects: '{id}'."),
            Name = id,
            Type = type,
            DescriptionCode = $"package.{id}.description",
            Revision = "1",
            Versions =
            [
                .. versions.Select(version => new PackageVersionSummary
                {
                    Version = version,
                    Location = $"https://dist.example.test/{id}-{version}.zip",
                    IntegrityReference = $"{id}/{version}",
                }),
            ],
        };
}
