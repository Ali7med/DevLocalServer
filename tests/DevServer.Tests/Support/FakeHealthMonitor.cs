using DevServer.Core.Modules.HealthManager;

namespace DevServer.Tests.Support;

/// <summary>
/// A Health Monitor that reports whatever the test declared, and records what it was asked
/// to look at.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Runs"/> is the reason this double exists. `14` §13.4 rule 2 makes
/// verification the act of re-invoking the rule that produced the finding, and a repair
/// that quietly trusted its own report would still return a verified outcome against a
/// monitor nobody could interrogate. Recording the categories makes "it re-ran the right
/// rule" an assertion rather than a reading of the implementation.
/// </para>
/// <para>
/// A single-category run reports only that category's findings, exactly as
/// <c>HealthManagerModule</c> does. A double that answered every run with the whole list
/// would let a caller pass the wrong category and still be told the problem is gone.
/// </para>
/// </remarks>
internal sealed class FakeHealthMonitor : IHealthMonitor
{
    /// <summary>
    /// The instant every report is stamped with, taken from <see cref="TestClock"/>.
    /// </summary>
    /// <remarks>
    /// Taken from the shared clock rather than written again here, so a test that compares
    /// a recorded verification run against the clock the workflow was built with is
    /// comparing two readings of one decision.
    /// </remarks>
    private static readonly DateTimeOffset Instant = new TestClock().UtcNow;

    private readonly List<DiagnosticCategory?> _runs = [];

    /// <summary>
    /// Every run that was asked for, in order. Null is a run over every category.
    /// </summary>
    public IReadOnlyList<DiagnosticCategory?> Runs => _runs;

    /// <summary>
    /// What the environment currently has wrong with it. Empty is a clean environment.
    /// </summary>
    /// <remarks>
    /// Settable after construction on purpose: a repair that works is expressed by leaving
    /// this empty, and a repair that ran and changed nothing is expressed by leaving the
    /// finding in place — which is the difference `14` §13.4 rule 3 turns on.
    /// </remarks>
    public IReadOnlyList<DiagnosticFinding> Findings { get; set; } = [];

    /// <summary>Categories a whole-run report says it could not assess. Empty by default.</summary>
    public IReadOnlyList<UnassessedCategory> NotAssessed { get; set; } = [];

    public Task<DiagnosticReport> RunAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Report(null));

    public Task<DiagnosticReport> RunAsync(
        DiagnosticCategory category,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Report(category));

    private DiagnosticReport Report(DiagnosticCategory? category)
    {
        _runs.Add(category);

        return new DiagnosticReport
        {
            StartedAt = Instant,
            CompletedAt = Instant,
            Findings = category is { } one
                ? [.. Findings.Where(f => f.Category == one)]
                : [.. Findings],

            // A single-category run is verification (`14` §13.4) — it answers for the one
            // rule that raised the finding, never for categories a whole run would have
            // skipped, so NotAssessed only ever attaches to a run over everything.
            NotAssessed = category is null ? NotAssessed : [],
            Problems = [],
        };
    }
}
