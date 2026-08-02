using DevServer.App.Startup;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevServer.Tests.Startup;

/// <summary>
/// Startup stage 9a: that both histories are actually bounded, and that failing to bound
/// one is survivable (CR-12, `14` §14.2, §16.3 rule 4).
/// </summary>
/// <remarks>
/// <para>
/// The defect these tests close was not in the pruning — that was already exercised
/// against a real database by <see cref="History.DiagnosticsHistoryTests"/> — but in the
/// call. <see cref="IDiagnosticsHistory.PruneAsync"/> was reachable from nowhere in the
/// application, so the record was bounded in code and unbounded in practice, which is what
/// `14` §16.3 rule 4 calls a defect. A test of a bound nobody applies passes forever.
/// </para>
/// <para>
/// <b>What is not tested here, and why it is said rather than approximated.</b>
/// <c>App.StartAsync</c> is not under test at any point, here or anywhere in the solution:
/// it is a private member of a WPF <see cref="System.Windows.Application"/> and reaching
/// it means starting a message loop and presenting a window. So "a failed prune does not
/// prevent startup" is verified one level down, as the property startup depends on — the
/// failure arrives as a value and nothing is thrown — and the continuation itself rests on
/// the stage's four lines, which are read, not asserted. Asserting it through a
/// reconstruction of the stage would be a test agreeing with its own copy of the thing it
/// was meant to check.
/// </para>
/// <para>
/// <see cref="HistoryPruning"/> is exercised directly because it is the code stage 9a
/// runs, not a stand-in for it.
/// </para>
/// </remarks>
public sealed class HistoryPruningTests
{
    /// <summary>The instant every record in these tests is offset from.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // ---- The bound (CR-12) ----

    [Fact]
    public void The_diagnostics_bound_is_the_number_CR_12_already_fixed_for_history()
    {
        // Pinned against its twin rather than against a literal alone. `14` §16.5 raises
        // CR-12 over what retention applies to the history data, in a paragraph that names
        // Diagnostics History alongside Operation History, and §21 answers it with one
        // number. Two numbers here would be two policies, and the second is the one nobody
        // would remember to revisit.
        Assert.Equal(
            OperationHistoryRetention.DefaultMaximumEntries,
            DiagnosticsRetention.DefaultMaximumRuns);

        Assert.Equal(1000, DiagnosticsRetention.DefaultMaximumRuns);
    }

    [Fact]
    public void The_default_diagnostics_retention_bounds_the_count_and_leaves_the_age_alone()
    {
        var retention = DiagnosticsRetention.Default;

        Assert.Equal(DiagnosticsRetention.DefaultMaximumRuns, retention.MaximumRuns);

        // Null is the decision, not an omission. CR-12 rejects age for history outright,
        // and `07` makes the run a user compares against the one taken before a repair —
        // which an age rule would have deleted from a machine whose owner came back a
        // month later, while the count bound was nowhere near reached. A prune that
        // removes more than the bound requires is worse than no prune at all.
        Assert.Null(retention.MaximumAge);
    }

    // ---- Diagnostics History at startup ----

    [Fact]
    public async Task Startup_prunes_the_diagnostics_history_with_the_default_bound()
    {
        var history = new FakeDiagnosticsHistory();

        Assert.True((await history.RecordAsync(Run(1))).IsSuccess);
        Assert.True((await history.RecordAsync(Run(2))).IsSuccess);

        using var services = Compose(diagnostics: history);

        var pruned = await HistoryPruning.PruneDiagnosticsHistoryAsync(services, CancellationToken.None);

        Assert.True(pruned.IsSuccess);

        // That it ran at all is the whole point; that it ran with the answered bound is
        // what keeps the number in one place. A stage that pruned to some other retention
        // would be a second policy beside an answered one.
        Assert.NotNull(history.LastRetention);
        Assert.Equal(DiagnosticsRetention.DefaultMaximumRuns, history.LastRetention!.MaximumRuns);
        Assert.Null(history.LastRetention.MaximumAge);
    }

    [Fact]
    public async Task A_diagnostics_history_inside_the_bound_loses_nothing_to_the_startup_prune()
    {
        var history = new FakeDiagnosticsHistory();

        foreach (var minute in Enumerable.Range(1, 3))
        {
            Assert.True((await history.RecordAsync(Run(minute))).IsSuccess);
        }

        using var services = Compose(diagnostics: history);

        var pruned = await HistoryPruning.PruneDiagnosticsHistoryAsync(services, CancellationToken.None);

        // Every start prunes, so every start must be harmless when there is nothing to
        // prune. `07` has the user comparing a run from before a repair with one from
        // after it; a startup that quietly took a run off the end each time would break
        // that comparison for a machine that had never come near the bound.
        Assert.Equal(0, pruned.Value);
        Assert.Equal(3, history.Runs.Count);
    }

    [Fact]
    public async Task A_diagnostics_prune_that_fails_is_returned_as_a_value_and_never_thrown()
    {
        using var services = Compose(diagnostics: new UnprunableDiagnosticsHistory());

        var pruned = await HistoryPruning.PruneDiagnosticsHistoryAsync(services, CancellationToken.None);

        // The property stage 9a rests on. §14.2 makes the storage stage immediately above
        // fatal and this one not: an over-long history is bounded waste of disk, and
        // refusing to start over housekeeping would deny the user the application in
        // exchange for it. Startup can only continue past this if the failure arrives as a
        // value — an exception would leave the stage with nothing to report and startup
        // with nothing to continue from.
        Assert.False(pruned.IsSuccess);
        Assert.NotEmpty(pruned.Problems);
    }

    // ---- Operation History at startup — the twin, which had no test of its own ----

    [Fact]
    public async Task Startup_prunes_the_operation_history_with_the_exemptions_CR_12_names()
    {
        var history = new FakeOperationHistory();

        // One past the bound, so the count gate opens and the exemptions are gathered.
        for (var minute = 0; minute <= OperationHistoryRetention.DefaultMaximumEntries; minute++)
        {
            Assert.True((await history.RecordAsync(Entry("alpha", minute))).IsSuccess);
        }

        // Two installed versions of one Package, so the de-duplication is under test and
        // not merely present: listing one Package's restore points twice would report each
        // of them as two live points.
        var installed = new FakeInstalledPackageStore()
            .With("alpha", "1.0.0")
            .With("alpha", "1.1.0");

        var restorePoints = new FakeRestorePointService();
        var point = await restorePoints.CaptureAsync(Capture("alpha", "1.0.0"));

        Assert.True(point.IsSuccess);
        Assert.NotNull(point.Value);

        using var services = Compose(
            operations: history,
            installed: installed,
            restorePoints: restorePoints);

        var pruned = await HistoryPruning.PruneOperationHistoryAsync(services, CancellationToken.None);

        Assert.True(pruned.IsSuccess);
        Assert.NotNull(history.LastRetention);

        // Both exemptions travel in the retention rather than being looked up inside the
        // history, because IOperationHistory cannot ask what a restore point is or what is
        // installed without depending on the modules that own those answers (CR-12).
        Assert.Equal(new[] { Id("alpha") }, history.LastRetention!.InstalledPackageIds);
        Assert.Equal(new[] { point.Value.Id }, history.LastRetention.LiveRestorePointIds);
    }

    [Fact]
    public async Task An_operation_history_inside_its_bound_is_not_pruned_at_all()
    {
        var history = new FakeOperationHistory();

        Assert.True((await history.RecordAsync(Entry("alpha", 1))).IsSuccess);

        using var services = Compose(operations: history);

        var pruned = await HistoryPruning.PruneOperationHistoryAsync(services, CancellationToken.None);

        // The count is asked for first so an ordinary start does one indexed query and
        // stops. Reaching the prune would mean the start had already paid for reading
        // every installation record and listing every Package's restore points.
        Assert.Equal(0, pruned.Value);
        Assert.Null(history.LastRetention);
    }

    // ---- Arrangement ----

    /// <summary>The graph stage 9a resolves from, with doubles in place of the stores.</summary>
    /// <remarks>
    /// A real container rather than direct construction, because what the stage does first
    /// is resolve four abstractions from one: a helper that took them as parameters would
    /// stop verifying that they are the abstractions it asks for.
    /// </remarks>
    private static ServiceProvider Compose(
        IOperationHistory? operations = null,
        IDiagnosticsHistory? diagnostics = null,
        IInstalledPackageStore? installed = null,
        IRestorePointService? restorePoints = null) =>
        new ServiceCollection()
            .AddSingleton(operations ?? new FakeOperationHistory())
            .AddSingleton(diagnostics ?? new FakeDiagnosticsHistory())
            .AddSingleton(installed ?? new FakeInstalledPackageStore())
            .AddSingleton(restorePoints ?? new FakeRestorePointService())
            .BuildServiceProvider();

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static DiagnosticRunRecord Run(int minute) => new()
    {
        RunId = Guid.NewGuid(),
        StartedAt = Origin.AddMinutes(minute),
        CompletedAt = Origin.AddMinutes(minute),
        Findings = [],
        NotAssessed = [],
    };

    private static OperationHistoryEntry Entry(string packageId, int minute) => new()
    {
        OperationId = Guid.NewGuid(),
        StartedAt = Origin.AddMinutes(minute),
        CompletedAt = Origin.AddMinutes(minute),
        PackageId = Id(packageId),
        Operation = "install",
        Outcome = OperationOutcome.Succeeded,
        StepsCompleted = 1,
        StepsTotal = 1,
    };

    /// <summary>A capture request, built only so the fake has a point to hold.</summary>
    private static RestorePointRequest Capture(string packageId, string version) => new()
    {
        Operation = ProtectedOperation.Repair,
        InstallationRecord = new InstallationRecord
        {
            PackageId = Id(packageId),
            Version = version,

            // Derived at run time, never written down: an absolute path in a repository
            // file is a path that is right on exactly one machine.
            InstallRoot = Path.Combine(
                Path.GetTempPath(), "DevServer.Tests", "startup", packageId, version),
            DeclarationRevision = "1",
            InstalledAt = Origin,
            CreatedPaths = [],
        },
    };

    /// <summary>A diagnostics history whose prune reports failure, as a real one can.</summary>
    /// <remarks>
    /// Local to this file rather than added to the shared doubles: it is useful to exactly
    /// one behaviour. <see cref="FakeDiagnosticsHistory"/> can be told to fail a write but
    /// not a prune, and a prune that cannot fail leaves the one branch stage 9a exists to
    /// tolerate unverified.
    /// </remarks>
    private sealed class UnprunableDiagnosticsHistory : IDiagnosticsHistory
    {
        public Task<OperationResult> RecordAsync(
            DiagnosticRunRecord run,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());

        public Task<OperationResult<IReadOnlyList<DiagnosticRunRecord>>> QueryAsync(
            DiagnosticsHistoryQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<DiagnosticRunRecord>>.Success([]));

        public Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<int>.Success(0));

        public Task<OperationResult<int>> PruneAsync(
            DiagnosticsRetention retention,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<int>.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: "DiagnosticsHistory")));
    }
}
