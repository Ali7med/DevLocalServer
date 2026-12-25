using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.ServiceManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// The Service Manager (T-308): what it starts, what it stops, what it reports, and the two
/// things it knows that the machine does not — who asked, and that nobody asked it to stop.
/// </summary>
/// <remarks>
/// Every case here is about a registered Windows service, which is CR-3's answer. The double
/// stands in for the Service Control Manager because the real one holds machine-wide state
/// that outlives the test process: a suite that registered real services would leave one per
/// run pointing at directories the test had deleted, which is the defect CR-3(a) exists to
/// prevent, produced by the tests written to check for it.
/// </remarks>
public sealed class ServiceManagerTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }

    private static InstallationRecord Record(string id = "sample", string version = "1.0") => new()
    {
        PackageId = Id(id),
        Version = version,
        InstallRoot = @"C:\sample\1.0",
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static ServiceSubject Subject(InstallationRecord? record = null) =>
        new() { Installation = record ?? Record() };

    private static (IServiceOperations Services, FakeServiceRegistry Registry) Build(
        FakeDeclaredServiceSource? declared = null,
        FakeServiceRegistry? registry = null,
        FakePortProbe? ports = null,
        FakeDeclaredRequirementSource? requirements = null,
        FakeProjectSites? sites = null,
        IPackageActivity? activity = null)
    {
        registry ??= new FakeServiceRegistry();

        var module = new ServiceManagerModule(
            declared ?? new FakeDeclaredServiceSource().Declaring(Id("sample")),
            // Nothing requires anything unless a case says so, which is the ordinary shape
            // of the catalog: most Packages depend on nothing.
            requirements ?? new FakeDeclaredRequirementSource(),
            registry,
            ports ?? new FakePortProbe(),
            sites ?? new FakeProjectSites(),
            new TestClock(),
            NullLogger<ServiceManagerModule>.Instance,
            activity);

        return (module, registry);
    }

    // ---- what it reports ----

    [Fact]
    public async Task A_package_that_declares_no_service_is_reported_and_not_omitted()
    {
        // An answer, not a fault. Most of the shipped catalog is command line tools, and a
        // caller that received no row for them could not tell "nothing to control" from
        // "this failed to answer".
        var (services, _) = Build(declared: new FakeDeclaredServiceSource());

        var report = await services.StatusAsync(Subject());

        Assert.False(report.IsDeclared);
        Assert.False(report.IsRegistered);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceNotDeclared);
    }

    [Fact]
    public async Task A_declared_service_with_no_entry_on_the_machine_is_reported_as_not_registered()
    {
        // Reached after an installation whose elevation prompt was declined, and after an
        // entry someone removed by hand. Distinct from a failed start, because the answer is
        // different: there is nothing to start, and there is something to register.
        var (services, _) = Build();

        var report = await services.StatusAsync(Subject());

        Assert.True(report.IsDeclared);
        Assert.False(report.IsRegistered);
        Assert.Equal(ServiceRunState.NotRegistered, report.State);
    }

    [Fact]
    public async Task A_machine_that_cannot_be_questioned_is_not_reported_as_having_nothing()
    {
        // The distinction ServiceRegistryEntry.Unreadable exists for. A query that failed has
        // not established that nothing is there, and reporting absence from a failure is how a
        // second registration comes to be attempted over an entry that already exists.
        var registry = new FakeServiceRegistry();
        registry.SeedUnreadable(ServiceName.Derive(Id("sample"), "1.0"));

        var (services, _) = Build(registry: registry);

        var report = await services.StatusAsync(Subject());

        Assert.Equal(ServiceRunState.Unknown, report.State);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceStateUnreadable);
    }

    [Fact]
    public async Task The_start_type_reported_is_the_machine_s_and_never_the_declaration_s()
    {
        // CR-4 revision 2: the start type belongs to the user. A declaration proposing
        // `manual` and a machine holding `automatic` is an ordinary state — somebody changed
        // it — and reporting the declaration would tell them the opposite of what they did.
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Stopped, ServiceStartType.Automatic);

        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"), startType: ServiceStartType.Manual);
        var (services, _) = Build(declared, registry);

        var report = await services.StatusAsync(Subject());

        Assert.Equal(ServiceStartType.Automatic, report.StartType);
    }

    [Fact]
    public async Task Several_subjects_are_answered_in_the_order_they_were_asked_about()
    {
        // One report per subject including the ones with nothing to report, so a screen
        // listing what is installed gets as many rows back as it asked about.
        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"));
        var (services, _) = Build(declared);

        var reports = await services.StatusAsync(
        [
            Subject(Record("sample")),
            Subject(Record("other")),
        ]);

        Assert.Equal(2, reports.Count);
        Assert.True(reports[0].IsDeclared);
        Assert.False(reports[1].IsDeclared);
    }

    // ---- CR-40 consequence 1: two services have to be started, not one ----
    //
    // Both web servers hand a dynamic request to a runtime listening on a local port, and
    // that runtime is now a service of its own. So a server can be running perfectly while
    // everything it hands on fails, and the tool's own error is the only thing the developer
    // sees. These are about the sentence this application adds to that, and about the four
    // ways it must not be said when it is not true.

    /// <summary>Two installed Packages where the second declares a requirement on the first.</summary>
    private static FakeDeclaredRequirementSource Requiring(string required, string dependant) =>
        new()
        {
            DeclaredDependants = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id(required)] = [Id(dependant)],
            },
        };

    [Fact]
    public async Task A_running_service_whose_requirement_is_not_running_says_so()
    {
        // The case a user meets first. The server started, the runtime it hands dynamic
        // requests to did not, and 502 is the tool's answer rather than this application's —
        // a user shown only that has been told nothing.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"));

        var reports = await services.StatusAsync(
        [
            Subject(Record("runtime")),
            Subject(Record("server")),
        ]);

        // On the dependant, which is the row that says "Running" and is therefore the row
        // that misleads. Nothing is said about the requirement itself: it is stopped, which
        // is an ordinary state and not a fault.
        Assert.False(reports[0].RequirementNotRunning);
        Assert.True(reports[1].RequirementNotRunning);

        Assert.Contains(
            reports[1].Problems,
            problem => problem.Code == ProblemCodes.ServiceRequirementNotRunning);

        Assert.DoesNotContain(
            reports[0].Problems,
            problem => problem.Code == ProblemCodes.ServiceRequirementNotRunning);
    }

    [Fact]
    public async Task Nothing_is_said_where_no_project_that_is_served_needs_it()
    {
        // A web server in front of a program of the Project's own, with a runtime installed that nobody
        // uses: the user was told every few seconds that something was missing (CR-88).
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);
        var sites = new FakeProjectSites { Needs = false };
        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"), sites: sites);
        ServiceSubject[] both = [Subject(Record("runtime")), Subject(Record("server"))];

        Assert.All(await services.StatusAsync(both), report => Assert.False(report.RequirementNotRunning));

        sites.Needs = true;
        Assert.True((await services.StatusAsync(both))[1].RequirementNotRunning);
    }

    [Fact]
    public async Task Nothing_is_said_once_the_requirement_is_running()
    {
        // The correction has to withdraw itself, and it has to do it on the same refresh
        // that started the other service — otherwise the user starts it and the screen goes
        // on telling them they have not.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Running);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"));

        var reports = await services.StatusAsync(
        [
            Subject(Record("runtime")),
            Subject(Record("server")),
        ]);

        Assert.All(reports, report => Assert.False(report.RequirementNotRunning));
    }

    [Fact]
    public async Task A_stopped_service_is_not_told_what_it_would_need_if_it_ran()
    {
        // There is no lie to correct. Both are stopped, which is what most machines look
        // like most of the time, and a warning here would appear on every row of a screen
        // where nothing is wrong — which is how a warning stops being read.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Stopped);

        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"));

        var reports = await services.StatusAsync(
        [
            Subject(Record("runtime")),
            Subject(Record("server")),
        ]);

        Assert.All(reports, report => Assert.False(report.RequirementNotRunning));
    }

    [Fact]
    public async Task One_installed_version_of_the_requirement_running_is_enough()
    {
        // A web server points at an address, not at a version. Two versions of a runtime
        // may be installed and only one can hold the port, so demanding that every
        // installed version be running would warn about a machine that is working.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("runtime"), "2.0"), ServiceRunState.Running);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"));

        var reports = await services.StatusAsync(
        [
            Subject(Record("runtime")),
            Subject(Record("runtime", "2.0")),
            Subject(Record("server")),
        ]);

        Assert.False(reports[2].RequirementNotRunning);
    }

    [Fact]
    public async Task A_requirement_that_declares_no_service_is_not_something_to_start()
    {
        // Most requirements in the catalog are on tools that cannot be started at all. A
        // rule that read "required and not running" without asking whether the requirement
        // has anything to run would mark every server that depends on a compiler.
        var declared = new FakeDeclaredServiceSource().Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var (services, _) = Build(declared, registry, requirements: Requiring("tool", "server"));

        var reports = await services.StatusAsync(
        [
            Subject(Record("tool")),
            Subject(Record("server")),
        ]);

        Assert.False(reports[1].RequirementNotRunning);
    }

    [Fact]
    public async Task Nothing_is_claimed_when_the_declarations_cannot_be_read()
    {
        // The relationship is declared, so an unreadable catalog means this application
        // cannot say — and a notice raised on a guess sends a user to start something that
        // was never needed.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var requirements = new FakeDeclaredRequirementSource
        {
            CanReadDeclarations = false,
            DeclaredDependants = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id("runtime")] = [Id("server")],
            },
        };

        var (services, _) = Build(declared, registry, requirements: requirements);

        var reports = await services.StatusAsync(
        [
            Subject(Record("runtime")),
            Subject(Record("server")),
        ]);

        Assert.All(reports, report => Assert.False(report.RequirementNotRunning));
    }

    [Fact]
    public async Task One_subject_on_its_own_cannot_answer_what_it_requires()
    {
        // Stated as a test because it is a property callers have to know: the fact is about
        // two installations, so a screen that controls one service and then refreshes only
        // that row would silently withdraw a warning that is still true. Both screens
        // re-read the list for exactly this reason.
        var declared = new FakeDeclaredServiceSource()
            .Declaring(Id("runtime"))
            .Declaring(Id("server"));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("runtime"), "1.0"), ServiceRunState.Stopped);
        registry.Seed(ServiceName.Derive(Id("server"), "1.0"), ServiceRunState.Running);

        var (services, _) = Build(declared, registry, requirements: Requiring("runtime", "server"));

        var report = await services.StatusAsync(Subject(Record("server")));

        Assert.True(report.IsRunning);
        Assert.False(report.RequirementNotRunning);
    }

    // ---- starting, and who asked ----

    [Fact]
    public async Task Starting_records_who_asked()
    {
        // CR-16 and CR-4. The fact is established at the start rather than reconstructed at
        // the end, and it is what makes "stop only what this started" a property of this
        // module rather than a convention its callers observe.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var (services, _) = Build(registry: registry);

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.True(report.IsRunning);
        Assert.Equal(ServiceRequesterKind.Person, report.StartedBy?.Kind);

        var started = Assert.Single(services.StartedInThisSession());
        Assert.Equal(name.Value, started.Name.Value);
    }

    [Fact]
    public async Task A_project_that_starts_a_service_is_recorded_as_the_one_that_asked()
    {
        // The other half of CR-16's answer. A developer who finds a server running wants to
        // know whether they started it or a Project did, and the two are different sentences.
        Assert.True(ProjectId.TryCreate("11111111111111111111111111111111", out var projectId));

        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Stopped);

        var (services, _) = Build(registry: registry);

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.ForProject(projectId!.Value),
        });

        Assert.Equal(ServiceRequesterKind.Project, report.StartedBy?.Kind);
        Assert.Equal(projectId.Value.Value, report.StartedBy?.Reference);
    }

    [Fact]
    public async Task Nothing_is_started_when_no_entry_is_registered()
    {
        // Refused before the Service Control Manager is asked, because the answer it would
        // give — an access error — says nothing about the state the user has to act on.
        var (services, registry) = Build();

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.Empty(registry.Starts);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceNotRegistered);
        Assert.Empty(services.StartedInThisSession());
    }

    [Fact]
    public async Task A_disabled_service_is_reported_as_disabled_rather_than_started()
    {
        // Somebody disabled it, and the start type belongs to the user (CR-4 revision 2). This
        // application says what it found; it does not change it back and it does not press a
        // start Windows will refuse.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped, ServiceStartType.Disabled);

        var (services, _) = Build(registry: registry);

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.Empty(registry.Starts);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceDisabled);
    }

    [Fact]
    public async Task A_start_waits_for_the_readiness_the_declaration_names()
    {
        // A started process is not a ready service. The declaration names a port; nothing is
        // listening on it, so the start is reported as unproven rather than as running-and-fine
        // — which is what would have a Project proceed against a database still opening files.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"), readinessPort: 3307);
        var (services, _) = Build(declared, registry, new FakePortProbe());

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceNotReady);

        // And it is *not* reported as a failed start: the service is running, and only the
        // evidence that it is serving is missing.
        Assert.DoesNotContain(report.Problems, problem => problem.Code == ProblemCodes.ServiceStartFailed);
    }

    [Fact]
    public async Task A_start_whose_port_answers_reports_nothing_about_readiness()
    {
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var ports = new FakePortProbe { InUse = [3307], FreeAtFirst = 1 };

        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"), readinessPort: 3307);
        var (services, _) = Build(declared, registry, ports);

        var report = await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.True(report.IsRunning);
        Assert.Empty(report.Problems);
    }

    /// <summary>The window and the program AI tools start can be asked for two projects on one web server at once.</summary>
    [Fact]
    public async Task A_service_that_another_process_started_meanwhile_does_not_stand_in_its_own_way()
    {
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var ports = new FakePortProbe { InUse = [3307], Listener = "sample", OnAsked = () => registry.Seed(name, ServiceRunState.Running) };
        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"), readinessPort: 3307);
        var (services, _) = Build(declared, registry, ports);

        var report = await services.StartAsync(StartSample());

        Assert.True(report.IsRunning);
        Assert.Empty(report.Problems);
    }

    [Fact]
    public async Task A_port_another_program_holds_refuses_the_start()
    {
        // The readiness check would find the other program answering and call this service ready:
        // two versions of one runtime on one port would then serve a Project with the wrong one.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var ports = new FakePortProbe { InUse = [3307], Listener = "somebody" };
        var declared = new FakeDeclaredServiceSource().Declaring(Id("sample"), readinessPort: 3307);
        var (services, _) = Build(declared, registry, ports);

        var report = await services.StartAsync(StartSample());

        Assert.False(report.IsRunning);
        Assert.Empty(registry.Starts);
        var problem = Assert.Single(report.Problems);
        Assert.Equal((ProblemCodes.ServicePortInUse, "3307: somebody"), (problem.Code, problem.Detail));
    }

    // ---- sites (CR-53) ----

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task A_running_web_server_is_restarted_only_when_its_sites_changed(bool changed, int stops)
    {
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Running);

        var sites = new FakeProjectSites { Prepared = OperationResult<bool>.Success(changed) };
        var (services, _) = Build(registry: registry, sites: sites);

        var report = await services.StartAsync(StartSample());

        Assert.True(report.IsRunning);
        Assert.Equal(stops, registry.Stops.Count);
    }

    [Fact]
    public async Task Sites_that_cannot_be_written_stop_the_start()
    {
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Stopped);

        var sites = new FakeProjectSites
        {
            Prepared = OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten)),
        };

        var (services, _) = Build(registry: registry, sites: sites);

        var report = await services.StartAsync(StartSample());

        Assert.Empty(registry.Starts);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.SitesNotWritten);
    }

    [Fact]
    public async Task A_project_that_is_not_served_is_reported_by_the_start_that_succeeded()
    {
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Stopped);

        var sites = new FakeProjectSites
        {
            Prepared = OperationResult<bool>.SuccessWithProblems(true, Problem.Warning(ProblemCodes.SiteFolderUnusable, "shop")),
        };

        var (services, _) = Build(registry: registry, sites: sites);

        var report = await services.StartAsync(StartSample());

        Assert.True(report.IsRunning);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.SiteFolderUnusable);
    }

    private static ServiceStartRequest StartSample() =>
        new() { Subject = Subject(), RequestedBy = ServiceRequester.Person };

    // ---- crash detection ----

    [Fact]
    public async Task A_service_that_stops_on_its_own_after_being_started_is_reported_as_terminated()
    {
        // CR-34 consequence 4. The Service Control Manager knows the service is stopped and
        // does not know anybody expected otherwise; this module holds the other half of that
        // sentence, and holding it is the only reason the report can be made at all.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var (services, _) = Build(registry: registry);

        await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        registry.Crash(name);

        var report = await services.StatusAsync(Subject());

        Assert.True(report.TerminatedUnexpectedly);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceTerminatedUnexpectedly);
    }

    [Fact]
    public async Task A_service_a_repair_has_stopped_did_not_end_by_itself_and_is_not_started_meanwhile()
    {
        // Its entry stays while its files are replaced, so the entry does not say it any more.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);
        var activity = new PackageActivity();
        var (services, _) = Build(registry: registry, activity: activity);
        var start = new ServiceStartRequest { Subject = Subject(), RequestedBy = ServiceRequester.Person };
        await services.StartAsync(start);

        using (activity.Hold(name))
        {
            await registry.StopAsync(name);

            Assert.False((await services.StatusAsync(Subject())).TerminatedUnexpectedly);

            var refused = await services.StartAsync(start);
            Assert.False(refused.IsRunning);
            Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.ServiceBeingRepaired);
            Assert.Single(registry.Starts);
        }

        Assert.True((await services.StartAsync(start)).IsRunning);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_service_that_somebody_else_asked_to_stop_did_not_end_by_itself(bool installedAgain)
    {
        // A repair or a removal, and the program AI tools start, which has a registry of its own. This one
        // remembers having started it, and hears of the stop from nobody.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);
        var (services, _) = Build(registry: registry);
        await services.StartAsync(StartSample());

        await registry.StopAsync(name);

        if (installedAgain)
        {
            await registry.DeregisterAsync(name);
            await registry.RegisterAsync(new ServiceRegistration
            {
                Name = name, DisplayName = "Sample", StartType = ServiceStartType.Manual, Account = ServiceAccount.LocalSystem,
                Executable = "sample.exe", Arguments = [], WorkingDirectory = @"C:\sample",
            });
        }

        Assert.False((await services.StatusAsync(Subject())).TerminatedUnexpectedly);

        // And one that is started after that can still end by itself.
        await services.StartAsync(StartSample());
        registry.Crash(name);
        Assert.True((await services.StatusAsync(Subject())).TerminatedUnexpectedly);
    }

    [Fact]
    public async Task A_service_this_session_never_started_is_not_reported_as_having_died()
    {
        // The claim requires both halves. A stopped service nobody started is an ordinary
        // state — it may never have run, or Windows may have stopped it at shutdown — and
        // reporting it as a crash would fill the screen with alarms about nothing.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var (services, _) = Build(registry: registry);

        var report = await services.StatusAsync(Subject());

        Assert.False(report.TerminatedUnexpectedly);
        Assert.DoesNotContain(report.Problems, problem => problem.Code == ProblemCodes.ServiceTerminatedUnexpectedly);
    }

    [Fact]
    public async Task Stopping_a_service_forgets_that_this_session_started_it()
    {
        // The record's whole job is to distinguish "we stopped it" from "it stopped". Keeping
        // it after a stop the user asked for would report the next observation as a crash.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);

        var (services, _) = Build(registry: registry);

        await services.StartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        await services.StopAsync(Subject());

        Assert.Empty(services.StartedInThisSession());
        Assert.False((await services.StatusAsync(Subject())).TerminatedUnexpectedly);
    }

    [Fact]
    public async Task A_web_server_that_is_started_again_for_its_sites_has_not_crashed()
    {
        // Whoever looks in the moment between the two finds a service this session started, that is not
        // running. The user was told of a crash each time a Project was made (CR-88).
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Stopped);
        var sites = new FakeProjectSites();
        var (services, _) = Build(registry: registry, sites: sites);
        await services.StartAsync(StartSample());

        var seen = new List<ServiceReport>();
        registry.WhileStopping = () => seen.Add(services.StatusAsync(Subject()).GetAwaiter().GetResult());
        sites.Prepared = OperationResult<bool>.Success(true);
        await services.StartAsync(StartSample());
        await services.StopAsync(Subject());

        Assert.Equal(2, seen.Count);
        Assert.All(seen, report => Assert.Equal((false, false), (report.IsRunning, report.TerminatedUnexpectedly)));

        // One that ends by itself afterwards has.
        await services.StartAsync(StartSample());
        registry.Crash(name);
        Assert.True((await services.StatusAsync(Subject())).TerminatedUnexpectedly);
    }

    // ---- stopping and restarting ----

    [Fact]
    public async Task Stop_answers_when_the_port_is_free_again()
    {
        var registry = new FakeServiceRegistry();
        registry.Seed(ServiceName.Derive(Id("sample"), "1.0"), ServiceRunState.Running);
        var ports = new FakePortProbe { InUse = [3307], FreeAfter = 2 };
        var (services, _) = Build(new FakeDeclaredServiceSource().Declaring(Id("sample"), readinessPort: 3307), registry, ports);

        var report = await services.StopAsync(Subject());

        Assert.Equal(ServiceRunState.Stopped, report.State);
        Assert.Equal([3307, 3307, 3307], ports.Asked);
    }

    [Fact]
    public async Task A_restart_whose_stop_failed_does_not_go_on_to_start_anything()
    {
        // The one ordering a caller writing the two halves itself would eventually get wrong:
        // starting something that never stopped. Reported as the stop it was.
        var name = ServiceName.Derive(Id("sample"), "1.0");
        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Running);
        registry.StopFailure = Problem.Error(ProblemCodes.ServiceStopFailed, name.Value);

        var (services, _) = Build(registry: registry);

        var report = await services.RestartAsync(new ServiceStartRequest
        {
            Subject = Subject(),
            RequestedBy = ServiceRequester.Person,
        });

        Assert.Empty(registry.Starts);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceStopFailed);
    }

    [Fact]
    public async Task Stopping_something_that_is_not_registered_asks_the_machine_for_nothing()
    {
        var (services, registry) = Build();

        var report = await services.StopAsync(Subject());

        Assert.Empty(registry.Stops);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ServiceNotRegistered);
    }

    // ---- the leaf property ----

    [Fact]
    public void The_module_reaches_no_other_module()
    {
        // §6.11 gives this module an empty edge set and ModuleEdgeTests enforces it over the
        // whole assembly. This states the same thing where the reason is readable: every
        // constructor parameter is an outward capability or a Package Definition projection,
        // and a module among them would be the first edge out of a leaf.
        var parameters = typeof(ServiceManagerModule)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(parameter => parameter.ParameterType.Namespace)
            .ToArray();

        Assert.DoesNotContain(parameters, ns => ns?.StartsWith("DevServer.Core.Modules.", StringComparison.Ordinal) == true);
    }
}
