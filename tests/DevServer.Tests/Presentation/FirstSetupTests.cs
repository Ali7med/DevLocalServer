using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.DependencyInjection;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Packages.Declarations;
using DevServer.Packages.DependencyInjection;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The first five minutes: what a new project brings with it is said before anything is pressed, and one question covers
/// all of it. Every package is still approved and written to the log.
/// </summary>
public sealed class FirstSetupTests
{
    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static ProjectType Type(string value) => ProjectType.TryCreate(value, out var type) ? type.Value : default;

    // ----- with the packages as they are shipped, on a computer with nothing on it ---------

    [Fact]
    public async Task What_a_new_project_needs_is_known_in_versions_and_size_before_anything_is_there()
    {
        using var directory = new TemporaryDirectory();
        await using var services = await ComputerAsync(directory, FakeApprovalService.Approving());

        var needs = await services.GetRequiredService<IProjectCreator>().NeedsAsync(Type("laravel"));
        Assert.Equal(["php", "nginx", "composer"], needs.Missing.Select(package => package.PackageId.Value));
        Assert.Equal("mariadb", needs.Database?.PackageId.Value);

        var installer = services.GetRequiredService<IPackageInstaller>();
        var preview = await installer.PreviewAsync([.. needs.Missing, needs.Database!]);
        Assert.True(preview.IsSuccess, string.Join(", ", preview.Problems));
        var items = preview.Value!;

        // PHP and not only the web server's need of it, once, with the version that would come.
        Assert.StartsWith("PHP ", items[0].Name, StringComparison.Ordinal);
        Assert.Equal(items.Count, items.Select(item => item.Request.Component).Distinct().Count());
        Assert.All(items, item => Assert.Matches(@" \d+\.\d", item.Name));
        Assert.All(items, item => Assert.NotEmpty(item.Request.Effects));
        Assert.Contains(items, item => item.DownloadBytes > 1_000_000);

        // It was only looked at.
        Assert.Empty(System.IO.Directory.GetFileSystemEntries(services.GetRequiredService<IAppPaths>().PackagesDirectory));
        Assert.False(System.IO.Directory.Exists(System.IO.Path.Combine(services.GetRequiredService<IAppPaths>().DataDirectory, "www")));

        // WordPress cannot do without a database, so there is nothing to choose.
        var wordpress = await services.GetRequiredService<IProjectCreator>().NeedsAsync(Type("wordpress"));
        Assert.Contains(wordpress.Missing, package => package.PackageId.Value is "mariadb" or "mysql");
        Assert.Null(wordpress.Database);
    }

    /// <summary>
    /// What is asked for in one question has to be exactly what each installation asks for itself, or the user is asked
    /// again for every one of them.
    /// </summary>
    [Theory]
    [InlineData("php")]
    [InlineData("nginx")]
    [InlineData("composer")]
    [InlineData("mariadb")]
    [InlineData("mysql")]
    [InlineData("node")]
    [InlineData("mailpit")]
    public async Task One_question_answers_for_the_installation_itself(string package)
    {
        using var directory = new TemporaryDirectory();
        var approval = FakeApprovalService.Approving();
        await using var services = await ComputerAsync(directory, approval);
        var installer = services.GetRequiredService<IPackageInstaller>();
        var items = (await installer.PreviewAsync([new WantedPackage(Id(package))])).Value!;

        // Nothing can be downloaded here, so it ends right after it was approved.
        var installed = await installer.InstallAsync([new WantedPackage(Id(package))]);
        Assert.False(installed.IsSuccess);

        var bundle = Assert.Single(approval.Bundles);
        Assert.Equal(items.Select(item => item.Name), bundle.Items.Select(item => item.Name));
        var (asked, shown) = (approval.LastRequest!, bundle.Items[0].Request);
        Assert.Equal((asked.OperationCode, asked.Component), (shown.OperationCode, shown.Component));
        Assert.Equal(asked.Effects, shown.Effects);
    }

    [Fact]
    public async Task Whoever_says_no_installs_nothing_and_so_does_whoever_can_only_refuse()
    {
        using var directory = new TemporaryDirectory();
        var refusing = FakeApprovalService.Refusing();
        await using var services = await ComputerAsync(directory, refusing);

        Assert.True((await services.GetRequiredService<IPackageInstaller>().InstallAsync([new WantedPackage(Id("php"))])).IsCancelled);
        Assert.Equal(0, refusing.RequestCount);

        // The AI tools have nobody to ask. They say no to every operation, and to this without a word about it.
        IApprovalService tools = new OnlyRefuses();
        Assert.Null(await tools.RequestTogetherAsync(new ApprovalBundle { PurposeCode = "Install", Items = [] }));
    }

    private sealed class OnlyRefuses : IApprovalService
    {
        public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApprovalDecision.Declined);
    }

    private static async Task<ServiceProvider> ComputerAsync(TemporaryDirectory directory, IApprovalService approval)
    {
        var paths = new TestAppPaths(directory) { InstallationContentDirectory = RepositoryFiles.Path("src", "DevServer.App", "Content") };
        paths.EnsureDirectories();
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(paths);
        services.AddLogging();
        services.AddSingleton(approval);
        services.AddSingleton<IUserPathRegistry>(new FakeUserPathRegistry());
        services.AddSingleton<IMachinePathRegistry>(new FakeMachinePathRegistry());
        services.AddSingleton<IPortProbe>(new FakePortProbe());
        services.AddSingleton<IArtifactSource>(new FakeArtifactSource());

        // A database server that is on this very computer would be another choice.
        services.AddSingleton<IOutsideServers>(new FakeOutsideServers());
        services.AddInfrastructure();
        services.AddPackageDefinitions();
        services.AddModules();
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IOperationalStore>().InitializeAsync();
        provider.GetRequiredService<PackageCatalogProvider>().Set(PackageCatalog.Load(await provider.GetRequiredService<IDeclarationSource>().ReadAllAsync()));

        return provider;
    }

    // ----- the question ---------------------------------------------------------------------

    private static ApprovalItem Item(string name, long? bytes = 0, params ApprovalEffect[] effects) => new(
        $"{name} 1.0",
        new ApprovalRequest
        {
            OperationCode = "PackageInstall", Component = name,
            Effects = effects.Length > 0 ? effects : [new ApprovalEffect { Kind = ApprovalEffectKind.Create, Target = $"{{root}}/{name}" }],
        },
        bytes);

    [Fact]
    public void Every_package_is_answered_from_the_one_question_and_written_down_and_nothing_else_is()
    {
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var log = new Kept();
        ApprovalItem[] items = [Item("runtime", 40_000_000), Item("server", 60_000_000)];

        OnAWindowsThread(dialogs, log, async service =>
        {
            using (var approved = await service.RequestTogetherAsync(new ApprovalBundle { PurposeCode = "NewProject", Subject = "Shop", Items = items }))
            {
                Assert.NotNull(approved);

                // The installer asks for its own list then, and hears that it was asked.
                using var again = await service.RequestTogetherAsync(new ApprovalBundle { PurposeCode = "Install", Items = items });
                Assert.NotNull(again);

                Assert.Equal(ApprovalDecision.Approved, await service.RequestAsync(items[0].Request with { }));
                Assert.Single(dialogs.Asked);

                // The same once more, another one, and one that does more than was said: each is asked about.
                dialogs.ConfirmResult = false;
                Assert.Equal(ApprovalDecision.Declined, await service.RequestAsync(items[0].Request));
                Assert.Equal(ApprovalDecision.Declined, await service.RequestAsync(Item("other").Request));
                Assert.Equal(ApprovalDecision.Declined, await service.RequestAsync(items[1].Request with
                {
                    Effects = [.. items[1].Request.Effects, new ApprovalEffect { Kind = ApprovalEffectKind.Delete, Target = "more" }],
                }));
                Assert.Equal(4, dialogs.Asked.Count);
            }

            // What was not used up is over with it.
            Assert.Equal(ApprovalDecision.Declined, await service.RequestAsync(items[1].Request));
            Assert.Equal(5, dialogs.Asked.Count);
        });

        Assert.Contains(log.Lines, line => line.Contains("runtime 1.0", StringComparison.Ordinal) && line.Contains("server 1.0", StringComparison.Ordinal));
        Assert.Contains(log.Lines, line => line.Contains("PackageInstall on runtime", StringComparison.Ordinal) && line.Contains("Approved", StringComparison.Ordinal));

        var question = dialogs.Asked[0];
        Assert.Contains("Shop", question.Title, StringComparison.Ordinal);
        Assert.Contains("runtime 1.0", question.Message, StringComparison.Ordinal);
        Assert.Contains(Strings.Format(nameof(Strings.Install_About), SizeText.Of(100_000_000)), question.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("{root}", question.Message, StringComparison.Ordinal);
        Assert.Contains("{root}/server", question.Details, StringComparison.Ordinal);
        Assert.Equal((Strings.Approval_Confirm_NewProject, false), (question.ConfirmLabel, question.IsDestructive));
    }

    [Theory]
    [InlineData("ProjectPrepare")]
    [InlineData("ProjectBlueprint")]
    public void Preparing_a_project_is_the_same_one_question_and_says_that_its_own_code_is_run(string purpose)
    {
        var dialogs = new FakeDialogService();

        OnAWindowsThread(dialogs, new Kept(), async service => Assert.Null(await service.RequestTogetherAsync(new ApprovalBundle
        {
            PurposeCode = purpose, Subject = "shop", Items = [Item("runtime", 5_000_000)], Notes = ["what is brought", "The folder vendor"],
        })));

        var question = Assert.Single(dialogs.Asked);
        Assert.Contains("shop", question.Title, StringComparison.Ordinal);
        Assert.Contains("The folder vendor", question.Message, StringComparison.Ordinal);
        Assert.Contains("runtime 1.0", question.Message, StringComparison.Ordinal);
        Assert.EndsWith(Strings.Get("Approval_Message_" + purpose), question.Message, StringComparison.Ordinal);
        Assert.False(question.IsDestructive);
        Assert.All([question.Title, question.Message, question.ConfirmLabel], text => Assert.DoesNotContain("Approval_", text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PackageInstall", false)]
    [InlineData("PackageUpdate", false)]
    [InlineData("PackageRepair", false)]
    [InlineData("PackageConfigure", false)]
    [InlineData("EnvironmentRepair", false)]
    [InlineData("PackageRemove", true)]
    [InlineData("ConfigurationReset", true)]
    public void The_button_says_what_it_does_and_is_red_only_for_what_takes_something_away(string code, bool isRed)
    {
        var dialogs = new FakeDialogService();

        OnAWindowsThread(dialogs, new Kept(), async service => await service.RequestAsync(new ApprovalRequest
        {
            OperationCode = code, Component = "acme",
            Effects =
            [
                new ApprovalEffect { Kind = ApprovalEffectKind.Create, Target = "a file" },
                new ApprovalEffect { Kind = ApprovalEffectKind.BreakDependency, Target = "another one" },
            ],
        }));

        var question = Assert.Single(dialogs.Asked);
        Assert.Equal(isRed, question.IsDestructive);
        Assert.NotEqual(Strings.Common_Ok, question.ConfirmLabel);
        Assert.Contains("Acme", question.Title, StringComparison.Ordinal);

        // What breaks something else is not left to whoever opens the details.
        Assert.Contains("another one", question.Message, StringComparison.Ordinal);
        Assert.Contains("a file", question.Details, StringComparison.Ordinal);

        // A text that is missing shows its key.
        Assert.All([question.Title, question.Message, question.ConfirmLabel], text => Assert.DoesNotContain("Approval_", text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0L, 0L, "")]
    [InlineData(10_000_000L, 0L, nameof(Strings.Install_About))]
    [InlineData(10_000_000L, null, nameof(Strings.Install_MoreThan))]
    [InlineData(null, null, "")]
    public void A_size_is_said_only_as_far_as_it_is_known(long? one, long? other, string expected) => Assert.Equal(
        expected.Length == 0 ? string.Empty : Strings.Format(expected, SizeText.Of(10_000_000)), InstallText.SizeOf([Item("a", one), Item("b", other)]));

    private static void OnAWindowsThread(FakeDialogService dialogs, ILogger<ApprovalService> log, Func<IApprovalService, Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var packages = new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("acme") with { Name = "Acme" }] };
            var running = Task.Run(() => test(new ApprovalService(dialogs, dispatcher, log, packages)));
            running.ContinueWith(done =>
            {
                failure = done.Exception?.InnerException;
                dispatcher.InvokeShutdown();
            }, TaskScheduler.Default);
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(failure is null, failure?.ToString());
    }

    // ----- the form -------------------------------------------------------------------------

    private readonly FakeProjectCreator _creator = new();
    private readonly Installer _installer = new();
    private readonly FakeApprovalService _approval = FakeApprovalService.Approving();

    private async Task<NewProjectViewModel> FormAsync()
    {
        _creator.Needs["acme"] = new NewProjectNeeds([new WantedPackage(Id("runtime")), new WantedPackage(Id("server"))], new WantedPackage(Id("database")));
        var form = new NewProjectViewModel(
            _creator, new FakeApplicationSettingsService(), new FakeDialogService(), new FakeFixes(), NullLogger<NewProjectViewModel>.Instance, _installer, _approval);
        await form.OpenCommand.ExecuteAsync(null);
        await form.LookingUp;
        form.Name = "Shop";

        return form;
    }

    [Fact]
    public async Task A_server_that_is_there_already_can_be_chosen_instead_of_installing_one()
    {
        var outside = new SuppliedPackage { PackageId = Id("store"), Version = "ALPHA" };
        await FormAsync();
        _creator.Needs["acme"] = _creator.Needs["acme"] with { Choices = [new DatabaseChoice(outside, "Store ALPHA", "store_driver")] };
        var form = new NewProjectViewModel(
            _creator, new FakeApplicationSettingsService(), new FakeDialogService(), new FakeFixes(), NullLogger<NewProjectViewModel>.Instance, _installer, _approval);
        await form.OpenCommand.ExecuteAsync(null);
        await form.LookingUp;
        form.Name = "Shop";

        // Nobody's server is taken without being chosen.
        Assert.Equal((true, true, null, string.Empty), (form.HasDatabaseChoice, form.WantsDatabase, form.Database, form.DatabaseNote));

        form.Database = form.Databases[0];
        Assert.False(form.WantsDatabase);
        Assert.Contains("store_driver", form.DatabaseNote, StringComparison.Ordinal);
        Assert.DoesNotContain("database 1.0", form.Installs, StringComparison.Ordinal);

        form.WantsDatabase = true;
        Assert.Null(form.Database);

        form.Database = form.Databases[0];
        await form.CreateCommand.ExecuteAsync(null);

        Assert.Equal(outside, _creator.Asked!.Database);
        Assert.DoesNotContain("database", _installer.Installed);
    }

    [Fact]
    public async Task What_comes_with_it_is_said_when_the_kind_is_chosen_and_the_database_can_be_left_out()
    {
        var form = await FormAsync();

        Assert.Contains("runtime 1.0", form.Installs, StringComparison.Ordinal);
        Assert.Contains("database 1.0", form.Installs, StringComparison.Ordinal);
        Assert.Contains(SizeText.Of(30_000_000), form.Installs, StringComparison.Ordinal);
        Assert.Equal((true, true, Strings.NewProject_InstallAndCreate, string.Empty), (form.OffersDatabase, form.WantsDatabase, form.CreateText, form.Failure));

        form.WantsDatabase = false;
        Assert.DoesNotContain("database 1.0", form.Installs, StringComparison.Ordinal);
        Assert.Contains(SizeText.Of(20_000_000), form.Installs, StringComparison.Ordinal);

        // Another kind, of which everything is here.
        form.ChooseCommand.Execute(form.Kinds[1]);
        await form.LookingUp;
        Assert.Equal((string.Empty, false, Strings.NewProject_Create), (form.Installs, form.OffersDatabase, form.CreateText));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_question_and_one_press_install_it_all_and_make_the_project(bool withDatabase)
    {
        var form = await FormAsync();
        form.WantsDatabase = withDatabase;

        await form.CreateCommand.ExecuteAsync(null);

        var question = Assert.Single(_approval.Bundles);
        Assert.Equal(("NewProject", "Shop"), (question.PurposeCode, question.Subject));
        string[] expected = withDatabase ? ["runtime", "server", "database"] : ["runtime", "server"];
        Assert.Equal(expected, question.Items.Select(item => item.Request.Component));
        Assert.Equal(expected, _installer.Installed);
        Assert.Equal("Shop", _creator.Asked?.Name);
        Assert.False(form.IsOpen);
    }

    /// <remarks>It stood over nothing in the first question of all: a folder with one page lacks only programs.</remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_question_has_a_heading_for_what_is_brought_only_when_something_is(bool lacksFolder)
    {
        var projects = new FakeProjectOperations();
        projects.With(ProjectsViewModelTests.SampleProject("shop"));
        ProjectNeed program = new(ProjectNeedKind.Package, "runtime");
        var preparation = new ProjectPreparingTests.Preparation
        {
            Said = new ProjectReadiness { IsKnown = true, Needs = lacksFolder ? [program, new(ProjectNeedKind.Folder, "vendor")] : [program] },
            Packages = [new WantedPackage(Id("runtime"))],
        };
        _approval.Answer = false;
        var page = ProjectsViewModelTests.Screen(projects, preparation: preparation, installer: _installer, approval: _approval);
        await page.LoadCommand.ExecuteAsync(null);

        await page.BuildCommand.ExecuteAsync(page.Projects[0]);

        var question = Assert.Single(_approval.Bundles);
        Assert.Single(question.Items);
        Assert.Equal(lacksFolder ? 2 : 0, question.Notes.Count);
        Assert.Equal(lacksFolder, question.Notes.Contains(Strings.Projects_Prepare_Brings));
    }

    [Fact]
    public async Task No_leaves_the_form_as_it_was_and_a_failure_says_why()
    {
        var form = await FormAsync();
        _approval.Answer = false;
        await form.CreateCommand.ExecuteAsync(null);
        Assert.Empty(_installer.Installed);
        Assert.Null(_creator.Asked);
        Assert.Equal((true, "Shop", string.Empty, false), (form.IsOpen, form.Name, form.Failure, form.IsWorking));

        _approval.Answer = true;
        _installer.Refusal = Problem.Error(ProblemCodes.RepositoryRetrievalFailed, "server");
        await form.CreateCommand.ExecuteAsync(null);
        Assert.NotEmpty(form.Failure);
        Assert.Null(_creator.Asked);
        Assert.True(form.CreateCommand.CanExecute(null));
    }

    /// <summary>Installs whatever it is asked to, and says so.</summary>
    private sealed class Installer : IPackageInstaller
    {
        public List<string> Installed { get; } = [];

        public Problem? Refusal { get; set; }

        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ApprovalItem>>.Success(
                [.. wanted.Where(package => !Installed.Contains(package.PackageId.Value)).Select(package => Item(package.PackageId.Value, 10_000_000))]));

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            if (Refusal is { } refusal)
            {
                return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Failure(refusal));
            }

            Installed.AddRange(wanted.Select(package => package.PackageId.Value));
            return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success([]));
        }
    }

    private sealed class Kept : ILogger<ApprovalService>
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines => _lines;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_lines)
            {
                _lines.Add(formatter(state, exception));
            }
        }
    }
}
