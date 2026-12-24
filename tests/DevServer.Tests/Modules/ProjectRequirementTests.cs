using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager.Workflow;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ProjectManager.Workflow;
using DevServer.Core.Results;
using DevServer.Infrastructure.Configuration;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Required-package verification before start (T-307, slice 3.7).
/// </summary>
/// <remarks>
/// <para>
/// `04`: "A Project may depend on one or more Packages. The application shall verify
/// required Packages before starting the Project." Slice 3.7 adds the part that makes it
/// useful — <b>with the missing packages named</b> — so most of what is asserted here is not
/// "did it say no" but "did it say which, and why, and against what".
/// </para>
/// <para>
/// <b>The Package Manager is a double, and that is the point.</b> A verification tested
/// against whatever happens to be installed on the machine running the suite passes or fails
/// for reasons no one can reproduce (Rule 12). The double answers one member and throws on
/// the other seven, which turns "this module may ask a question and may not run an
/// operation" into something a test can catch rather than something a reviewer has to
/// notice.
/// </para>
/// <para>
/// The bound rule itself is <see cref="PackageVersion"/>'s and is tested there. What is
/// tested here is that this module uses it — the third caller of one rule, after the
/// installed-package check and the Environment's compatibility check, and the point of
/// having one rule is that a user is never told a version is usable in one screen and not in
/// another.
/// </para>
/// </remarks>
public sealed class ProjectRequirementTests
{
    private static ProjectType SampleType()
    {
        Assert.True(ProjectType.TryCreate("sample-type", out var type));
        return type.Value;
    }

    private static PackageId Package(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageRequirement Requires(
        string packageId,
        string? minimum = null,
        string? maximum = null) =>
        new()
        {
            PackageId = Package(packageId),
            Minimum = minimum,
            Maximum = maximum,
        };

    /// <summary>The module over one already-registered Project, with the machine arranged.</summary>
    /// <remarks>
    /// The Project is registered directly into the store rather than through the contract,
    /// because registration is <c>ProjectTests</c>'s subject and repeating it here would make
    /// every case in this file depend on a workflow it is not about.
    /// </remarks>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _application;

        private Fixture(
            TemporaryDirectory application,
            IProjectOperations projects,
            FakeProjectStore store,
            FakePackageOperations packages,
            ProjectId projectId)
        {
            _application = application;
            Projects = projects;
            Store = store;
            Packages = packages;
            ProjectId = projectId;
        }

        public IProjectOperations Projects { get; }

        public FakeProjectStore Store { get; }

        /// <summary>The Package Manager behind the one module edge this build declares.</summary>
        public FakePackageOperations Packages { get; }

        public ProjectId ProjectId { get; }

        public static Fixture Create(
            IReadOnlyDictionary<PackageId, IReadOnlyList<string>>? installed = null,
            bool failReads = false)
        {
            var application = new TemporaryDirectory();
            var paths = new TestAppPaths(application);
            paths.EnsureDirectories();

            var projectId = ProjectId.New();

            var store = new FakeProjectStore { FailReads = failReads };

            store.With(new Project
            {
                Id = projectId,
                Name = "shop",
                Location = application.Path,
                Type = SampleType(),
                Origin = ProjectOrigin.Registered,
                RegisteredAt = DateTimeOffset.UnixEpoch,
            });

            var packages = new FakePackageOperations
            {
                Installed = installed ?? new Dictionary<PackageId, IReadOnlyList<string>>(),
            };

            // Not under test here (that is EnvironmentTests and the new assignment cases in
            // ProjectTests) — constructed only because the constructor now takes the second
            // edge §6.11 permits (CR-24).
            var environments = new EnvironmentManagerModule(
                new FakeEnvironmentStore(),
                packages,
                new FakeSuppliedServiceControl(),
                new FakeDeclaredDependencySource(),
                new TestClock(),
                NullLogger<EnvironmentManagerModule>.Instance);

            var module = new ProjectManagerModule(
                store,
                store,
                new JsonProjectConfigurationStore(
                    paths,
                    new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock()),
                    NullLogger<JsonProjectConfigurationStore>.Instance),
                new FileSystemProjectInspector(NullLogger<FileSystemProjectInspector>.Instance),
                new FakeProjectTypes(),
                new FakeProjectSites(),
                new FileProjectFileRemover(new FakeRecycleBin(), NullLogger<FileProjectFileRemover>.Instance),
                packages,
                environments,
                new FakeServiceOperations(),
                new FakeProjectServiceResolver(),
                new FakeDeclaredDependencySource(),
                new FakeProjectProcesses(),
                new ProjectActivity(),
                FakeApprovalService.Approving(),
                new TestClock(),
                NullLogger<ProjectManagerModule>.Instance);

            return new Fixture(application, module, store, packages, projectId);
        }

        public void Dispose() => _application.Dispose();
    }

    // ==========================================================================
    // What a Project depends on
    // ==========================================================================

    [Fact]
    public async Task A_project_that_was_never_given_requirements_requires_nothing()
    {
        // `04` says a Project *may* depend on one or more Packages, so depending on none is
        // an ordinary state rather than an unfinished registration. Reporting it as a problem
        // would put an error in front of a user who has a static site.
        using var fixture = Fixture.Create();

        var requirements = await fixture.Projects.RequirementsAsync(fixture.ProjectId);

        Assert.True(requirements.IsSuccess);
        Assert.Empty(requirements.Value!);
    }

    [Fact]
    public async Task An_unknown_project_is_reported_rather_than_answered_as_requiring_nothing()
    {
        // The distinction this whole return type exists for. "This Project requires nothing"
        // and "there is no such Project" are the same empty list to a caller, and only one of
        // them is a Project that may be started.
        using var fixture = Fixture.Create();

        var requirements = await fixture.Projects.RequirementsAsync(ProjectId.New());

        Assert.False(requirements.IsSuccess);
        Assert.Contains(requirements.Problems, problem => problem.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task The_requirements_read_back_in_the_order_they_were_given()
    {
        // Rule 12: the same question, the same answer, in the same order. A set whose rows
        // moved between two readings that changed nothing is a screen the user cannot trust
        // to be showing them the same thing twice.
        using var fixture = Fixture.Create();

        var given = new[] { Requires("zeta"), Requires("alpha"), Requires("mid") };

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = given,
        });

        var read = await fixture.Projects.RequirementsAsync(fixture.ProjectId);

        Assert.Equal(
            given.Select(requirement => requirement.PackageId.Value),
            read.Value!.Select(requirement => requirement.PackageId.Value));
    }

    [Fact]
    public async Task The_same_package_required_twice_is_refused_and_nothing_is_stored()
    {
        // Two entries are two version ranges over one Package, and `04` gives no rule for
        // choosing between them — intersecting, taking the first and taking the widest are
        // three different products. Refused when written rather than resolved by a rule this
        // application invented, so no stored Project can carry a definition that has to be
        // guessed at later.
        using var fixture = Fixture.Create();

        var refused = await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.0"), Requires("php", minimum: "8.3")],
        });

        Assert.False(refused.IsSuccess);
        Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.ProjectDuplicateRequirement);

        var stored = await fixture.Projects.RequirementsAsync(fixture.ProjectId);

        Assert.Empty(stored.Value!);
    }

    [Fact]
    public async Task A_rejected_set_leaves_the_previous_one_exactly_as_it_was()
    {
        // Whole or not at all. A Project left holding half a set is verified against
        // requirements nobody stated — worse than a refusal, because the previous set was a
        // state the user could go back to and this one is not.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.3")],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("node"), Requires("node")],
        });

        var stored = await fixture.Projects.RequirementsAsync(fixture.ProjectId);

        var kept = Assert.Single(stored.Value!);
        Assert.Equal("php", kept.PackageId.Value);
        Assert.Equal("8.3", kept.Minimum);
    }

    [Fact]
    public async Task Requirements_can_be_cleared()
    {
        // `04` says a Project *may* depend on Packages, so a Project that stops depending on
        // one has to be expressible. A store that could only ever add would make removing a
        // dependency mean re-registering the Project, which loses its configuration.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php")],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [],
        });

        Assert.Empty((await fixture.Projects.RequirementsAsync(fixture.ProjectId)).Value!);
    }

    [Fact]
    public async Task Requirements_are_never_written_for_a_project_that_is_not_registered()
    {
        // Refused before validation. Rows named after an unknown identifier would be
        // inherited by nothing and removed by nothing — the store's cascade only fires for a
        // registration that exists.
        using var fixture = Fixture.Create();

        var refused = await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = ProjectId.New(),
            Requires = [Requires("php")],
        });

        Assert.False(refused.IsSuccess);
        Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.ProjectNotFound);
    }

    // ==========================================================================
    // Verification — the answer, and what it names
    // ==========================================================================

    [Fact]
    public async Task A_project_whose_packages_are_all_installed_is_satisfied()
    {
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.3.14"],
            [Package("mariadb")] = ["11.4.2"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.3"), Requires("mariadb")],
        });

        var report = await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.True(report.IsSuccess);
        Assert.True(report.Value!.IsSatisfied);
        Assert.Empty(report.Value.Unmet);
        Assert.Equal(2, report.Value.Checked);
    }

    [Fact]
    public async Task Nothing_required_and_nothing_missing_stay_distinguishable()
    {
        // Both leave Unmet empty and both are satisfied, and they are different answers: one
        // is a Project ready to run, the other is a Project nobody has told this application
        // anything about. `Checked` is the only thing that separates them.
        using var fixture = Fixture.Create();

        var report = await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.True(report.Value!.IsSatisfied);
        Assert.Equal(0, report.Value.Checked);
        Assert.Empty(fixture.Packages.StatusQueries);
    }

    [Fact]
    public async Task A_package_that_is_not_installed_is_named_and_reported_as_not_installed()
    {
        // Slice 3.7's own wording: with the missing packages named. A verification that said
        // only "this Project cannot start" would leave the user to work out which of five
        // Packages it meant, and this application already knows.
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.3.14"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php"), Requires("mariadb")],
        });

        var report = (await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId)).Value!;

        Assert.False(report.IsSatisfied);

        var unmet = Assert.Single(report.Unmet);
        Assert.Equal("mariadb", unmet.Requirement.PackageId.Value);
        Assert.Equal(UnmetReason.NotInstalled, unmet.Reason);
        Assert.Empty(unmet.InstalledVersions);

        Assert.Contains(
            report.Problems,
            problem => problem.Code == ProblemCodes.ProjectRequirementNotInstalled);
    }

    [Fact]
    public async Task A_package_installed_outside_the_range_is_reported_apart_from_a_missing_one()
    {
        // The user's next action is what the two values encode: one means install it, the
        // other means the wrong version is present and installing again will not help. A
        // report that merged them would send the user round a loop.
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.1.2"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.3")],
        });

        var report = (await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId)).Value!;

        var unmet = Assert.Single(report.Unmet);
        Assert.Equal(UnmetReason.VersionOutOfRange, unmet.Reason);

        // What the machine actually has, carried so the user is not left to look up one half
        // of a comparison this application has already made.
        Assert.Equal(["8.1.2"], unmet.InstalledVersions);

        Assert.Contains(
            report.Problems,
            problem => problem.Code == ProblemCodes.ProjectRequirementVersionUnavailable);
    }

    [Fact]
    public async Task Any_one_installed_version_inside_the_range_satisfies_the_requirement()
    {
        // Version isolation means several versions of one Package are installed at once
        // (`03`). A check that looked only at the newest would report a Project unsatisfiable
        // while the version it asks for is sitting on the machine.
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.4.1", "8.3.14", "7.4.33"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.3", maximum: "8.3.99")],
        });

        var report = (await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId)).Value!;

        Assert.True(report.IsSatisfied);
    }

    [Fact]
    public async Task Versions_are_compared_by_their_parts_and_not_as_text()
    {
        // 8.3.9 is older than 8.3.14, and every ordering that reads a version as text gets
        // that backwards. The rule is PackageVersion's; this asserts that this module is
        // using it rather than a comparison of its own.
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.3.14"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php", minimum: "8.3.9")],
        });

        Assert.True((await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId)).Value!.IsSatisfied);
    }

    [Fact]
    public async Task Every_unmet_requirement_is_named_rather_than_only_the_first()
    {
        // A verification that stopped at the first failure would have the user install one
        // Package, run it again, and be told about the next — three rounds for an answer this
        // application could have given once.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php"), Requires("mariadb"), Requires("node")],
        });

        var report = (await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId)).Value!;

        Assert.Equal(3, report.Unmet.Count);
        Assert.Equal(3, report.Checked);
    }

    [Fact]
    public async Task Each_required_package_is_asked_about_once_and_nothing_else_is()
    {
        // Cheap to get wrong and invisible when it is: a verifier that asked twice does twice
        // the work on a machine where the answer costs a directory walk, and one that asked
        // about a Package nobody required would be reporting on something the Project never
        // named.
        using var fixture = Fixture.Create(new Dictionary<PackageId, IReadOnlyList<string>>
        {
            [Package("php")] = ["8.3.14"],
        });

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php"), Requires("mariadb")],
        });

        await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.Equal(["php", "mariadb"], fixture.Packages.StatusQueries.Select(id => id.Value));
    }

    [Fact]
    public async Task Verifying_an_unknown_project_fails_rather_than_reporting_nothing_missing()
    {
        // The failure mode this ordering prevents: a caller holding a stale identifier being
        // told the Project has everything it needs, and starting it.
        using var fixture = Fixture.Create();

        var report = await fixture.Projects.VerifyRequirementsAsync(ProjectId.New());

        Assert.False(report.IsSuccess);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task A_store_that_cannot_be_read_fails_the_verification_rather_than_passing_it()
    {
        // The worst available answer is "satisfied" over a check that did not happen: the
        // user starts a Project on the strength of a verification this application could not
        // perform. An unreadable store is not a Project with no requirements.
        using var fixture = Fixture.Create(failReads: true);

        var report = await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.False(report.IsSuccess);
        Assert.Contains(report.Problems, problem => problem.Code == ProblemCodes.ProjectReadFailed);
    }

    // ==========================================================================
    // The boundary the module edge is allowed to carry
    // ==========================================================================

    [Fact]
    public async Task An_unmet_requirement_is_a_reported_answer_and_not_a_failed_operation()
    {
        // The verification ran and produced an answer, which is what succeeded. Grading an
        // unmet requirement as a failed operation would leave a caller unable to tell "the
        // Project is missing PHP" from "this Project could not be examined" — and `14` §17.2
        // keeps those apart everywhere else in this application.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php")],
        });

        var report = await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.True(report.IsSuccess);
        Assert.False(report.Value!.IsSatisfied);
    }

    [Fact]
    public async Task Verification_installs_nothing_and_changes_nothing()
    {
        // `03` draws this line for a Package's own dependencies and `04` asks only that
        // Packages be *verified* — installing what is missing would be this application
        // acting on a Project the user only asked about (Rule 10). The double throws on every
        // member but the one question, so a verifier that reached for an operation fails here
        // instead of doing it.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php"), Requires("mariadb")],
        });

        var report = await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        Assert.True(report.IsSuccess);
        Assert.Equal(2, report.Value!.Unmet.Count);
        Assert.Empty(fixture.Packages.Repairs);
    }

    [Fact]
    public async Task Verification_does_not_change_the_projects_reported_status()
    {
        // `04`'s four states are Registered, Running, Stopped and Failed, and none of them
        // means "cannot run yet" — an Environment has Incomplete for this and a Project does
        // not. Reporting Failed for a Project whose requirements are unmet would say
        // something went wrong when nothing has happened at all.
        using var fixture = Fixture.Create();

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = fixture.ProjectId,
            Requires = [Requires("php")],
        });

        await fixture.Projects.VerifyRequirementsAsync(fixture.ProjectId);

        var status = await fixture.Projects.StatusAsync(fixture.ProjectId);

        Assert.Equal(ProjectStatus.Registered, status.Value!.Status);
    }
}
