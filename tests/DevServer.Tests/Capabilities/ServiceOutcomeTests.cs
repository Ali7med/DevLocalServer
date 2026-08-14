using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>
/// How one <see cref="ServiceReport"/> is read as a result — the three cases that are not
/// failures, and the two that are.
/// </summary>
/// <remarks>
/// <para>
/// Driven through <see cref="SuppliedServiceControl"/>, the realization an Environment's
/// activation holds. The reading itself is internal to the Core, and a test that reached past
/// that boundary would keep passing after the boundary stopped holding — the same reason
/// <c>OperationPipelineTests</c> gives for going through the contract instead.
/// </para>
/// <para>
/// A Project's start reads the identical report through <c>ProjectStarter</c>, which is the
/// whole reason the reading is one type: an Environment that activates cleanly and a Project
/// that will not start over the same runtime is what two readings would look like to the user.
/// </para>
/// <para>
/// The Service Manager here states its report directly rather than being driven into each
/// shape. Two of the five below — a declared service left stopped with nothing to say about it,
/// and a stop that left one running — are states a machine reaches and a double that settles
/// its own state to match the verb cannot express at all.
/// </para>
/// </remarks>
public sealed class ServiceOutcomeTests
{
    private const string Version = "1.0.0";

    private const string Component = "SuppliedServiceControl";

    private static PackageId Package()
    {
        Assert.True(PackageId.TryCreate("acme-database", out var parsed));
        return parsed.Value;
    }

    /// <summary>One observation of one installed service, as the Service Manager reports it.</summary>
    private static ServiceReport Report(
        bool declared,
        ServiceRunState state,
        params Problem[] problems) => new()
        {
            PackageId = Package(),
            Version = Version,
            Name = ServiceName.Derive(Package(), Version),
            IsDeclared = declared,
            IsRegistered = declared && state is not ServiceRunState.NotRegistered,
            State = state,
            Problems = problems,
        };

    /// <summary>The control, over a Service Manager that will report exactly that.</summary>
    private static ISuppliedServiceControl Control(ServiceReport report) =>
        new SuppliedServiceControl(
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Package()] = [FakeVersionManager.Record(Package(), Version)],
                },
            },
            new FakePackageConfigurationStore(),
            new ServiceReporting(report),
            NullLogger<SuppliedServiceControl>.Instance);

    // ---- a package with nothing to run (`03`) ----

    [Fact]
    public async Task A_package_that_declares_no_service_is_not_a_failed_start()
    {
        // An Environment supplying a language or a toolchain with nothing to run is ordinary,
        // and the Service Manager says so with IsDeclared false rather than by being absent.
        // Failing over it would report something wrong with an Environment that is correct.
        var result = await Control(Report(declared: false, ServiceRunState.NotRegistered))
            .StartAsync(Package(), Version);

        Assert.True(result.IsSuccess);

        // Not `Empty`: resolving the subject reports this double's absent configuration, and
        // the control carries what resolution observed rather than dropping it. What this test
        // is about is that nothing here is a *start* failure.
        Assert.DoesNotContain(result.Problems, problem => problem.Code == ProblemCodes.ServiceStartFailed);
    }

    [Fact]
    public async Task A_package_that_declares_no_service_is_not_a_failed_stop()
    {
        // The same Package on the way down. A deactivation that failed on every toolchain the
        // Environment supplies would report an Environment nobody can ever stop cleanly.
        var result = await Control(Report(declared: false, ServiceRunState.NotRegistered))
            .StopAsync(Package(), Version);

        Assert.True(result.IsSuccess);
    }

    // ---- both verbs ask for a state, not for an event ----

    [Fact]
    public async Task A_service_that_was_already_running_is_what_the_start_asked_for()
    {
        // Pressing Start on a Project whose database is already up is an operation the user
        // repeats, and reporting it as a fault would make the repetition look like damage.
        var result = await Control(Report(declared: true, ServiceRunState.Running))
            .StartAsync(Package(), Version);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task A_service_that_was_already_stopped_is_what_the_stop_asked_for()
    {
        var result = await Control(Report(declared: true, ServiceRunState.Stopped))
            .StopAsync(Package(), Version);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Conditions_reported_alongside_a_state_that_was_asked_for_travel_with_the_success()
    {
        // SuccessWithProblems rather than a plain success: the service is where the user asked
        // it to be, and something was still observed on the way. Dropping it would leave the
        // condition nowhere — reported by the Service Manager and read by nobody.
        var result = await Control(Report(
                declared: true,
                ServiceRunState.Stopped,
                Problem.Warning(ProblemCodes.ServiceStateUnreadable, detail: "acme-database")))
            .StopAsync(Package(), Version);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.ServiceStateUnreadable);
    }

    // ---- a verb that did not get the state it asked for ----

    [Fact]
    public async Task A_start_that_left_the_service_stopped_fails_with_what_the_service_manager_said()
    {
        // The Service Manager's own problems come first because they say *why* — a requirement
        // that is not running, here. Replacing them with a generic "start failed" would take the
        // one sentence the user could act on and hand back the one they cannot.
        var result = await Control(Report(
                declared: true,
                ServiceRunState.Stopped,
                Problem.Error(ProblemCodes.ServiceRequirementNotRunning, detail: "acme-database")))
            .StartAsync(Package(), Version);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.ServiceRequirementNotRunning);
        Assert.DoesNotContain(result.Problems, problem => problem.Code == ProblemCodes.ServiceStartFailed);
    }

    [Fact]
    public async Task A_refusal_that_explained_nothing_still_fails_with_a_code_a_caller_can_match_on()
    {
        // A report that is simply "not running", with nothing to add, is the case the fallback
        // exists for: an empty failure would reach the sweep with nothing to show the user and
        // nothing to write to the log, which is the one outcome a reported condition prevents.
        var result = await Control(Report(declared: true, ServiceRunState.Stopped))
            .StartAsync(Package(), Version);

        Assert.False(result.IsSuccess);

        // Not `Single`: what resolution observed travels alongside, so this picks out the
        // fallback rather than assuming it is the only thing the caller was told.
        var problem = Assert.Single(
            result.Problems,
            candidate => candidate.Code == ProblemCodes.ServiceStartFailed);

        Assert.Equal(ProblemCodes.ServiceStartFailed, problem.Code);
        Assert.Equal(ProblemSeverity.Error, problem.Severity);
        Assert.Equal(Component, problem.Component);

        // The version as well as the identifier: the same Package at two versions is two
        // installations, and a detail naming only the Package would not say which one refused.
        Assert.Equal($"acme-database {Version}", problem.Detail);
    }

    [Fact]
    public async Task A_stop_that_left_the_service_running_fails_and_names_the_stop_rather_than_the_start()
    {
        // The code is per-verb (`07`). Reporting a stop that would not take with the start code
        // would send a user looking for a start nobody asked for.
        var result = await Control(Report(declared: true, ServiceRunState.Running))
            .StopAsync(Package(), Version);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.ServiceStopFailed);
    }

    /// <summary>A Service Manager that reports one fixed observation, whatever is asked of it.</summary>
    /// <remarks>
    /// Local to this file rather than added to <c>Support</c>, because what it doubles is not a
    /// machine — it is the single input the reading under test takes. <see cref="RestartAsync"/>
    /// throws for the reason <see cref="FakeServiceOperations"/> gives about its own: neither
    /// verb read here is a restart, and a double that answered it would let a caller reach a
    /// path nothing asserts.
    /// </remarks>
    private sealed class ServiceReporting : IServiceOperations
    {
        private readonly ServiceReport _report;

        public ServiceReporting(ServiceReport report) => _report = report;

        public Task<ServiceReport> StatusAsync(
            ServiceSubject subject,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_report);

        public Task<IReadOnlyList<ServiceReport>> StatusAsync(
            IReadOnlyList<ServiceSubject> subjects,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ServiceReport>>([_report]);

        public Task<ServiceReport> StartAsync(
            ServiceStartRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_report);

        public Task<ServiceReport> StopAsync(
            ServiceSubject subject,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_report);

        public Task<ServiceReport> RestartAsync(
            ServiceStartRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Neither verb ServiceOutcome reads is a restart.");

        public IReadOnlyList<StartedService> StartedInThisSession() => [];
    }
}
